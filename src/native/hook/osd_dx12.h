#pragma once
// ---------------- DirectX 12 (doğrudan, D3D11On12 yok) ----------------
#include <d3d12.h>
#include <dxgi1_4.h>
#include "osd.h"

// Oyunda birden fazla DIRECT kuyruk olabilir. Yanlış kuyrukla arka tampona çizmek oyunu çökertir;
// bu yüzden görülen kuyruklar toplanır ve takas zincirinin kendi kuyruğu aranır.
#define GK_QUEUES 16
static ID3D12CommandQueue* g_queues[GK_QUEUES];
static SRWLOCK g_queueLock = SRWLOCK_INIT;
typedef void(STDMETHODCALLTYPE* ExecuteFn)(ID3D12CommandQueue*, UINT, ID3D12CommandList* const*);
static ExecuteFn oExecute;
static void STDMETHODCALLTYPE hExecute(ID3D12CommandQueue* q, UINT n, ID3D12CommandList* const* lists) {
    bool known = false;
    AcquireSRWLockShared(&g_queueLock);
    for (ID3D12CommandQueue* k : g_queues) if (k == q) { known = true; break; }
    ReleaseSRWLockShared(&g_queueLock);
    if (!known && q->GetDesc().Type == D3D12_COMMAND_LIST_TYPE_DIRECT) {
        AcquireSRWLockExclusive(&g_queueLock);
        for (ID3D12CommandQueue*& k : g_queues) {
            if (k == q) break;
            if (!k) { q->AddRef(); k = q; break; }
        }
        ReleaseSRWLockExclusive(&g_queueLock);
    }
    oExecute(q, n, lists);
}

// Takas zinciri nesnesi, oluşturulurken verilen kuyruğun işaretçisini saklar: onu belleğinde ara.
static ID3D12CommandQueue* QueueInside(IDXGISwapChain* sc, ID3D12CommandQueue* const* list, int count) {
    for (SIZE_T off = 0; off < 0x1000; off += sizeof(void*)) {
        void* value = nullptr; SIZE_T got = 0;    // okunamayan sayfada hata yerine false döner
        if (!ReadProcessMemory(GetCurrentProcess(), (const char*)sc + off, &value, sizeof(value), &got) || got != sizeof(value)) break;
        for (int i = 0; i < count; i++) if (value == list[i]) return list[i];
    }
    return nullptr;
}

// Bu takas zincirinin kuyruğu. Emin olunamıyorsa nullptr: OSD çizilmez, oyun etkilenmez.
static ID3D12CommandQueue* QueueFor(ID3D12Device* d, IDXGISwapChain* sc) {
    static IDXGISwapChain* last; static ID3D12CommandQueue* chosen; static int presents;
    if (sc != last) { last = sc; chosen = nullptr; presents = 0; }
    ID3D12CommandQueue* mine[GK_QUEUES]; int n = 0;
    AcquireSRWLockExclusive(&g_queueLock);
    for (ID3D12CommandQueue*& k : g_queues) {
        if (!k) continue;
        ID3D12Device* qd = nullptr;
        if (SUCCEEDED(k->GetDevice(__uuidof(ID3D12Device), (void**)&qd))) {
            if (qd == d) mine[n++] = k; else Drop(k);          // eski aygıtın kuyruğunu bırak
            qd->Release();
        }
    }
    ReleaseSRWLockExclusive(&g_queueLock);
    for (int i = 0; i < n; i++) if (mine[i] == chosen) return chosen;
    chosen = QueueInside(sc, mine, n);
    // İşaretçi bulunamazsa: birkaç kare sonunda hâlâ tek bir DIRECT kuyruk varsa o kullanılır.
    if (!chosen && n == 1 && ++presents > 60) return mine[0];
    return chosen;
}

static D3D12_RESOURCE_BARRIER Transition(ID3D12Resource* r, D3D12_RESOURCE_STATES a, D3D12_RESOURCE_STATES b) {
    D3D12_RESOURCE_BARRIER x = {};
    x.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    x.Transition.pResource = r; x.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
    x.Transition.StateBefore = a; x.Transition.StateAfter = b;
    return x;
}

static struct Dx12 {
    static const int Slots = 8;
    ID3D12Device* dev; ID3D12CommandQueue* queue;
    ID3D12RootSignature* root; ID3D12PipelineState* pso; DXGI_FORMAT format;
    ID3D12DescriptorHeap* srvHeap; ID3D12DescriptorHeap* rtvHeap;
    ID3D12CommandAllocator* alloc[Slots]; ID3D12GraphicsCommandList* list;
    ID3D12Resource* vb[Slots]; void* vbMap[Slots]; UINT64 used[Slots]; int slot;
    ID3D12Resource* atlas; ID3D12Resource* upload; int version;
    ID3D12Fence* fence; UINT64 value; HANDLE event;

    bool Wait(UINT64 v, DWORD ms) {
        if (!fence || fence->GetCompletedValue() >= v) return true;
        if (FAILED(fence->SetEventOnCompletion(v, event))) return false;
        WaitForSingleObject(event, ms);
        return fence->GetCompletedValue() >= v;
    }
    void Free() {
        Wait(value, 500);
        for (int i = 0; i < Slots; i++) { Drop(vb[i]); Drop(alloc[i]); vbMap[i] = nullptr; used[i] = 0; }
        Drop(list); Drop(upload); Drop(atlas); Drop(rtvHeap); Drop(srvHeap); Drop(pso); Drop(root); Drop(fence);
        Drop(queue); Drop(dev);
        if (event) { CloseHandle(event); event = nullptr; }
        format = DXGI_FORMAT_UNKNOWN; version = 0; value = 0; slot = 0;
    }
    ID3D12Resource* Buffer(UINT64 size) {
        D3D12_HEAP_PROPERTIES hp = {}; hp.Type = D3D12_HEAP_TYPE_UPLOAD;
        D3D12_RESOURCE_DESC d = {};
        d.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER; d.Width = size;
        d.Height = 1; d.DepthOrArraySize = d.MipLevels = 1; d.SampleDesc.Count = 1; d.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
        ID3D12Resource* r = nullptr;
        dev->CreateCommittedResource(&hp, D3D12_HEAP_FLAG_NONE, &d, D3D12_RESOURCE_STATE_GENERIC_READ, nullptr, __uuidof(ID3D12Resource), (void**)&r);
        return r;
    }
    bool Init(ID3D12Device* d, ID3D12CommandQueue* q) {
        dev = d; dev->AddRef(); queue = q; queue->AddRef();
        event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
        if (!event || FAILED(dev->CreateFence(0, D3D12_FENCE_FLAG_NONE, __uuidof(ID3D12Fence), (void**)&fence))) return false;

        D3D12_DESCRIPTOR_RANGE range = {}; range.RangeType = D3D12_DESCRIPTOR_RANGE_TYPE_SRV; range.NumDescriptors = 1;
        D3D12_ROOT_PARAMETER param = {};
        param.ParameterType = D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE;
        param.DescriptorTable.NumDescriptorRanges = 1; param.DescriptorTable.pDescriptorRanges = &range;
        param.ShaderVisibility = D3D12_SHADER_VISIBILITY_PIXEL;
        D3D12_STATIC_SAMPLER_DESC sm = {};
        sm.Filter = D3D12_FILTER_MIN_MAG_MIP_POINT;
        sm.AddressU = sm.AddressV = sm.AddressW = D3D12_TEXTURE_ADDRESS_MODE_CLAMP;
        sm.ComparisonFunc = D3D12_COMPARISON_FUNC_ALWAYS; sm.MaxLOD = D3D12_FLOAT32_MAX;
        sm.ShaderVisibility = D3D12_SHADER_VISIBILITY_PIXEL;
        D3D12_ROOT_SIGNATURE_DESC rs = {};
        rs.NumParameters = 1; rs.pParameters = &param; rs.NumStaticSamplers = 1; rs.pStaticSamplers = &sm;
        rs.Flags = D3D12_ROOT_SIGNATURE_FLAG_ALLOW_INPUT_ASSEMBLER_INPUT_LAYOUT;
        typedef HRESULT(WINAPI* SerializeFn)(const D3D12_ROOT_SIGNATURE_DESC*, D3D_ROOT_SIGNATURE_VERSION, ID3DBlob**, ID3DBlob**);
        auto serialize = (SerializeFn)(void*)GetProcAddress(GetModuleHandleW(L"d3d12.dll"), "D3D12SerializeRootSignature");
        ID3DBlob *blob = nullptr, *err = nullptr;
        if (serialize && SUCCEEDED(serialize(&rs, D3D_ROOT_SIGNATURE_VERSION_1, &blob, &err)))
            dev->CreateRootSignature(0, blob->GetBufferPointer(), blob->GetBufferSize(), __uuidof(ID3D12RootSignature), (void**)&root);
        Drop(blob); Drop(err);
        if (!root) return false;

        D3D12_DESCRIPTOR_HEAP_DESC hd = {};
        hd.Type = D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV; hd.NumDescriptors = 1; hd.Flags = D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE;
        if (FAILED(dev->CreateDescriptorHeap(&hd, __uuidof(ID3D12DescriptorHeap), (void**)&srvHeap))) return false;
        hd.Type = D3D12_DESCRIPTOR_HEAP_TYPE_RTV; hd.Flags = D3D12_DESCRIPTOR_HEAP_FLAG_NONE;
        if (FAILED(dev->CreateDescriptorHeap(&hd, __uuidof(ID3D12DescriptorHeap), (void**)&rtvHeap))) return false;

        for (int i = 0; i < Slots; i++) {
            if (FAILED(dev->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, __uuidof(ID3D12CommandAllocator), (void**)&alloc[i]))) return false;
            vb[i] = Buffer(GK_VERTS_MAX * sizeof(OsdVertex));
            D3D12_RANGE none = { 0, 0 };
            if (!vb[i] || FAILED(vb[i]->Map(0, &none, &vbMap[i]))) return false;
        }
        if (FAILED(dev->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, alloc[0], nullptr, __uuidof(ID3D12GraphicsCommandList), (void**)&list))) return false;
        list->Close();

        D3D12_HEAP_PROPERTIES hp = {}; hp.Type = D3D12_HEAP_TYPE_DEFAULT;
        D3D12_RESOURCE_DESC td = {};
        td.Dimension = D3D12_RESOURCE_DIMENSION_TEXTURE2D; td.Width = td.Height = GK_ATLAS;
        td.DepthOrArraySize = td.MipLevels = 1; td.SampleDesc.Count = 1; td.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
        if (FAILED(dev->CreateCommittedResource(&hp, D3D12_HEAP_FLAG_NONE, &td, D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE, nullptr,
                __uuidof(ID3D12Resource), (void**)&atlas))) return false;
        dev->CreateShaderResourceView(atlas, nullptr, srvHeap->GetCPUDescriptorHandleForHeapStart());
        upload = Buffer((UINT64)GK_ATLAS * GK_ATLAS * 4);   // satır adımı 4096: 256'nın katı
        return upload != nullptr;
    }
    bool Pipeline(DXGI_FORMAT f) {
        if (format == f) return pso != nullptr;          // başarısızsa her karede yeniden deneme
        Wait(value, 500); Drop(pso); format = f;
        ID3DBlob *v = OsdShader("vs", "vs_5_0"), *p = OsdShader("ps", "ps_5_0");
        if (v && p) {
            const D3D12_INPUT_ELEMENT_DESC il[] = {
                { "POSITION", 0, DXGI_FORMAT_R32G32_FLOAT, 0, 0, D3D12_INPUT_CLASSIFICATION_PER_VERTEX_DATA, 0 },
                { "TEXCOORD", 0, DXGI_FORMAT_R32G32_FLOAT, 0, 8, D3D12_INPUT_CLASSIFICATION_PER_VERTEX_DATA, 0 },
                { "COLOR", 0, DXGI_FORMAT_B8G8R8A8_UNORM, 0, 16, D3D12_INPUT_CLASSIFICATION_PER_VERTEX_DATA, 0 } };
            D3D12_GRAPHICS_PIPELINE_STATE_DESC d = {};
            d.pRootSignature = root;
            d.VS = { v->GetBufferPointer(), v->GetBufferSize() }; d.PS = { p->GetBufferPointer(), p->GetBufferSize() };
            d.InputLayout = { il, 3 };
            auto& rt = d.BlendState.RenderTarget[0];
            rt.BlendEnable = TRUE; rt.SrcBlend = rt.SrcBlendAlpha = D3D12_BLEND_ONE;
            rt.DestBlend = rt.DestBlendAlpha = D3D12_BLEND_INV_SRC_ALPHA;
            rt.BlendOp = rt.BlendOpAlpha = D3D12_BLEND_OP_ADD; rt.LogicOp = D3D12_LOGIC_OP_NOOP;
            rt.RenderTargetWriteMask = D3D12_COLOR_WRITE_ENABLE_ALL;
            d.SampleMask = UINT_MAX;
            d.RasterizerState.FillMode = D3D12_FILL_MODE_SOLID; d.RasterizerState.CullMode = D3D12_CULL_MODE_NONE;
            d.RasterizerState.DepthClipEnable = TRUE;
            d.PrimitiveTopologyType = D3D12_PRIMITIVE_TOPOLOGY_TYPE_TRIANGLE;
            d.NumRenderTargets = 1; d.RTVFormats[0] = f; d.SampleDesc.Count = 1;
            dev->CreateGraphicsPipelineState(&d, __uuidof(ID3D12PipelineState), (void**)&pso);
        }
        Drop(v); Drop(p);
        return pso != nullptr;
    }
    void Paint(ID3D12Resource* back, const OsdScene* s, const D3D12_RESOURCE_DESC& bd) {
        slot = (slot + 1) % Slots;
        if (!Wait(used[slot], 100)) return;                  // GPU geride: bu kareyi atla
        const bool newAtlas = version != s->atlasVersion;
        if (newAtlas && !Wait(value, 100)) return;           // eski yükleme bitmeden tampona yazma
        if (FAILED(alloc[slot]->Reset()) || FAILED(list->Reset(alloc[slot], pso))) return;
        if (newAtlas) {
            void* map; D3D12_RANGE none = { 0, 0 };
            if (SUCCEEDED(upload->Map(0, &none, &map))) {
                memcpy(map, s->atlas, (size_t)GK_ATLAS * GK_ATLAS * 4);
                upload->Unmap(0, nullptr);
                auto a = Transition(atlas, D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATE_COPY_DEST);
                list->ResourceBarrier(1, &a);
                D3D12_TEXTURE_COPY_LOCATION dst = {}, src = {};
                dst.pResource = atlas; dst.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
                src.pResource = upload; src.Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT;
                src.PlacedFootprint.Footprint = { DXGI_FORMAT_B8G8R8A8_UNORM, GK_ATLAS, GK_ATLAS, 1, GK_ATLAS * 4 };
                list->CopyTextureRegion(&dst, 0, 0, 0, &src, nullptr);
                auto b = Transition(atlas, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
                list->ResourceBarrier(1, &b);
                version = s->atlasVersion;
            }
        }
        const int w = (int)bd.Width, h = (int)bd.Height;
        OsdToClip(s, (OsdVertex*)vbMap[slot], w, h);
        const D3D12_CPU_DESCRIPTOR_HANDLE rtv = rtvHeap->GetCPUDescriptorHandleForHeapStart();
        dev->CreateRenderTargetView(back, nullptr, rtv);
        auto toRt = Transition(back, D3D12_RESOURCE_STATE_PRESENT, D3D12_RESOURCE_STATE_RENDER_TARGET);
        list->ResourceBarrier(1, &toRt);
        D3D12_VIEWPORT vp = { 0, 0, (float)w, (float)h, 0, 1 };
        D3D12_RECT sc = { 0, 0, w, h };
        D3D12_VERTEX_BUFFER_VIEW vbv = { vb[slot]->GetGPUVirtualAddress(), (UINT)(s->verts.size() * sizeof(OsdVertex)), sizeof(OsdVertex) };
        list->SetGraphicsRootSignature(root);
        list->SetDescriptorHeaps(1, &srvHeap);
        list->SetGraphicsRootDescriptorTable(0, srvHeap->GetGPUDescriptorHandleForHeapStart());
        list->OMSetRenderTargets(1, &rtv, FALSE, nullptr);
        list->RSSetViewports(1, &vp);
        list->RSSetScissorRects(1, &sc);
        list->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        list->IASetVertexBuffers(0, 1, &vbv);
        list->DrawInstanced((UINT)s->verts.size(), 1, 0, 0);
        auto toPresent = Transition(back, D3D12_RESOURCE_STATE_RENDER_TARGET, D3D12_RESOURCE_STATE_PRESENT);
        list->ResourceBarrier(1, &toPresent);
        if (FAILED(list->Close())) return;
        ID3D12CommandList* lists[] = { list };
        queue->ExecuteCommandLists(1, lists);
        queue->Signal(fence, ++value);
        used[slot] = value;
    }
} g12;

static void Paint12(ID3D12Device* d, IDXGISwapChain* sc) {
    ID3D12CommandQueue* q = QueueFor(d, sc);
    if (!q) return;
    IDXGISwapChain3* sc3 = nullptr;
    if (FAILED(sc->QueryInterface(__uuidof(IDXGISwapChain3), (void**)&sc3))) return;
    ID3D12Resource* back = nullptr;
    sc3->GetBuffer(sc3->GetCurrentBackBufferIndex(), __uuidof(ID3D12Resource), (void**)&back);
    sc3->Release();
    if (!back) return;
    const D3D12_RESOURCE_DESC bd = back->GetDesc();
    const OsdScene* s = bd.SampleDesc.Count == 1 ? OsdCurrent((int)bd.Width, (int)bd.Height) : nullptr;
    if (s) {
        if (g12.dev && (g12.dev != d || g12.queue != q)) g12.Free();
        if (!g12.dev && !g12.Init(d, q)) g12.Free();
        if (g12.dev && g12.Pipeline(bd.Format)) g12.Paint(back, s, bd);
    }
    back->Release(); // referans tutulmaz: ResizeBuffers engellenmez
}
// Arka tamponlar yeniden kurulmadan önce kendi GPU işimizin bitmesini bekle.
static void OsdBeforeResize() { if (g12.dev) g12.Wait(g12.value, 500); }

// Komut kuyruğunu yakalamak için sahte bir DX12 kuyruğunun sanal tablosunu kancala.
static void* ExecuteAddress() {
    HMODULE m = LoadLibraryW(L"d3d12.dll");
    auto create = m ? (PFN_D3D12_CREATE_DEVICE)(void*)GetProcAddress(m, "D3D12CreateDevice") : nullptr;
    ID3D12Device* d = nullptr; ID3D12CommandQueue* q = nullptr; void* address = nullptr;
    if (create && SUCCEEDED(create(nullptr, D3D_FEATURE_LEVEL_11_0, __uuidof(ID3D12Device), (void**)&d))) {
        D3D12_COMMAND_QUEUE_DESC qd = {};
        if (SUCCEEDED(d->CreateCommandQueue(&qd, __uuidof(ID3D12CommandQueue), (void**)&q))) address = (*(void***)q)[10];
    }
    Drop(q); Drop(d);
    return address;
}
