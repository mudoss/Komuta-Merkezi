#pragma once
#include <windows.h>
#include <d3d9.h>
#include <d3d11_1.h>
#include <d3dcompiler.h>
#include <string.h>
#include <limits.h>
#include "osd_map.h"

// Piksel koordinatını kırpma uzayına çevirir (DX10/11/12).
static void OsdToClip(const OsdScene* s, OsdVertex* dst, int sw, int sh) {
    for (size_t i = 0; i < s->verts.size(); i++) {
        OsdVertex v = s->verts[i];
        v.x = v.x * 2.0f / sw - 1.0f; v.y = 1.0f - v.y * 2.0f / sh;
        dst[i] = v;
    }
}
template<class T> static void Drop(T*& p) { if (p) { p->Release(); p = nullptr; } }

static const char* kShader =
    "Texture2D t:register(t0); SamplerState s:register(s0);"
    "struct V{float4 p:SV_Position; float2 u:TEXCOORD; float4 c:COLOR;};"
    "V vs(float2 p:POSITION, float2 u:TEXCOORD, float4 c:COLOR){V o; o.p=float4(p,0,1); o.u=u; o.c=c; return o;}"
    "float4 ps(V i):SV_Target{return t.Sample(s,i.u)*i.c;}";
static ID3DBlob* OsdShader(const char* entry, const char* target) {
    ID3DBlob *code = nullptr, *err = nullptr;
    D3DCompile(kShader, strlen(kShader), 0, 0, 0, entry, target, 0, 0, &code, &err);
    Drop(err);
    return code;
}

// ---------------- DirectX 11 ----------------
static struct Dx11 {
    ID3D11Device1* dev; ID3D11DeviceContext1* ctx; ID3DDeviceContextState* state;
    ID3D11VertexShader* vs; ID3D11PixelShader* ps; ID3D11InputLayout* layout; ID3D11BlendState* blend;
    ID3D11SamplerState* sampler; ID3D11RasterizerState* raster; ID3D11Buffer* vb;
    ID3D11Texture2D* tex; ID3D11ShaderResourceView* srv; int version;
    void Free() {
        Drop(srv); Drop(tex); Drop(vb); Drop(raster); Drop(sampler); Drop(blend); Drop(layout); Drop(ps); Drop(vs);
        Drop(state); Drop(ctx); Drop(dev); version = 0;
    }
    bool Init(ID3D11Device* d) {
        if (FAILED(d->QueryInterface(__uuidof(ID3D11Device1), (void**)&dev))) return false;
        dev->GetImmediateContext1(&ctx);
        D3D_FEATURE_LEVEL level = dev->GetFeatureLevel();
        UINT flags = (dev->GetCreationFlags() & D3D11_CREATE_DEVICE_SINGLETHREADED)
            ? D3D11_1_CREATE_DEVICE_CONTEXT_STATE_SINGLETHREADED : 0;
        if (FAILED(dev->CreateDeviceContextState(flags, &level, 1, D3D11_SDK_VERSION,
                __uuidof(ID3D11Device1), nullptr, &state))) return false;
        ID3DBlob *v = OsdShader("vs", "vs_4_0"), *p = OsdShader("ps", "ps_4_0");
        const D3D11_INPUT_ELEMENT_DESC il[] = {
            { "POSITION", 0, DXGI_FORMAT_R32G32_FLOAT, 0, 0, D3D11_INPUT_PER_VERTEX_DATA, 0 },
            { "TEXCOORD", 0, DXGI_FORMAT_R32G32_FLOAT, 0, 8, D3D11_INPUT_PER_VERTEX_DATA, 0 },
            { "COLOR", 0, DXGI_FORMAT_B8G8R8A8_UNORM, 0, 16, D3D11_INPUT_PER_VERTEX_DATA, 0 } };
        if (v && p) {
            dev->CreateVertexShader(v->GetBufferPointer(), v->GetBufferSize(), 0, &vs);
            dev->CreatePixelShader(p->GetBufferPointer(), p->GetBufferSize(), 0, &ps);
            dev->CreateInputLayout(il, 3, v->GetBufferPointer(), v->GetBufferSize(), &layout);
        }
        Drop(v); Drop(p);
        D3D11_BLEND_DESC b = {};
        auto& rt = b.RenderTarget[0];
        rt.BlendEnable = TRUE; rt.SrcBlend = rt.SrcBlendAlpha = D3D11_BLEND_ONE;
        rt.DestBlend = rt.DestBlendAlpha = D3D11_BLEND_INV_SRC_ALPHA;
        rt.BlendOp = rt.BlendOpAlpha = D3D11_BLEND_OP_ADD;
        rt.RenderTargetWriteMask = D3D11_COLOR_WRITE_ENABLE_ALL;
        dev->CreateBlendState(&b, &blend);
        D3D11_SAMPLER_DESC sd = {};
        sd.Filter = D3D11_FILTER_MIN_MAG_MIP_POINT;
        sd.AddressU = sd.AddressV = sd.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP; sd.MaxLOD = D3D11_FLOAT32_MAX;
        dev->CreateSamplerState(&sd, &sampler);
        D3D11_RASTERIZER_DESC rd = {};
        rd.FillMode = D3D11_FILL_SOLID; rd.CullMode = D3D11_CULL_NONE; rd.DepthClipEnable = TRUE;
        dev->CreateRasterizerState(&rd, &raster);
        D3D11_BUFFER_DESC bd = {};
        bd.ByteWidth = GK_VERTS_MAX * sizeof(OsdVertex); bd.Usage = D3D11_USAGE_DYNAMIC;
        bd.BindFlags = D3D11_BIND_VERTEX_BUFFER; bd.CPUAccessFlags = D3D11_CPU_ACCESS_WRITE;
        dev->CreateBuffer(&bd, 0, &vb);
        D3D11_TEXTURE2D_DESC td = {};
        td.Width = td.Height = GK_ATLAS; td.MipLevels = td.ArraySize = td.SampleDesc.Count = 1;
        td.Format = DXGI_FORMAT_B8G8R8A8_UNORM; td.BindFlags = D3D11_BIND_SHADER_RESOURCE;
        if (SUCCEEDED(dev->CreateTexture2D(&td, 0, &tex))) dev->CreateShaderResourceView(tex, 0, &srv);
        return vs && ps && layout && blend && sampler && raster && vb && srv;
    }
} g11;

static void Paint11(ID3D11Device* d, ID3D11Texture2D* back) {
    D3D11_TEXTURE2D_DESC bd; back->GetDesc(&bd);
    const OsdScene* s = OsdCurrent(bd.Width, bd.Height);
    if (!s) return;
    if (g11.dev && (ID3D11Device*)g11.dev != d) g11.Free();
    if (!g11.dev && !g11.Init(d)) { g11.Free(); return; }
    ID3D11RenderTargetView* rtv = nullptr;
    if (FAILED(g11.dev->CreateRenderTargetView(back, 0, &rtv))) return;
    ID3DDeviceContextState* old = nullptr;
    g11.ctx->SwapDeviceContextState(g11.state, &old); // oyunun tüm durumunu sakla
    if (g11.version != s->atlasVersion) {             // yalnızca yeni harf geldiğinde
        g11.ctx->UpdateSubresource(g11.tex, 0, 0, s->atlas, GK_ATLAS * 4, 0);
        g11.version = s->atlasVersion;
    }
    D3D11_MAPPED_SUBRESOURCE m;
    if (SUCCEEDED(g11.ctx->Map(g11.vb, 0, D3D11_MAP_WRITE_DISCARD, 0, &m))) {
        OsdToClip(s, (OsdVertex*)m.pData, bd.Width, bd.Height);
        g11.ctx->Unmap(g11.vb, 0);
        const UINT stride = sizeof(OsdVertex), offset = 0;
        D3D11_VIEWPORT vp = { 0, 0, (float)bd.Width, (float)bd.Height, 0, 1 };
        g11.ctx->IASetInputLayout(g11.layout);
        g11.ctx->IASetVertexBuffers(0, 1, &g11.vb, &stride, &offset);
        g11.ctx->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        g11.ctx->VSSetShader(g11.vs, 0, 0);
        g11.ctx->PSSetShader(g11.ps, 0, 0);
        g11.ctx->PSSetShaderResources(0, 1, &g11.srv);
        g11.ctx->PSSetSamplers(0, 1, &g11.sampler);
        g11.ctx->RSSetState(g11.raster);
        g11.ctx->RSSetViewports(1, &vp);
        g11.ctx->OMSetRenderTargets(1, &rtv, 0);
        g11.ctx->OMSetBlendState(g11.blend, 0, 0xffffffff);
        g11.ctx->Draw((UINT)s->verts.size(), 0);
        g11.ctx->OMSetRenderTargets(0, 0, 0); // arka tampon referansı kalmasın (ResizeBuffers)
    }
    g11.ctx->SwapDeviceContextState(old, 0);
    Drop(old);
    Drop(rtv);
}

// ---------------- DirectX 9 ----------------
static void DrawOsd9(IDirect3DSwapChain9* sc) {
    static IDirect3DTexture9* tex; static IDirect3DDevice9* owner; static int version; static bool ex;
    struct V9 { float x, y, z, rhw; DWORD c; float u, v; };
    static std::vector<V9> verts;
    IDirect3DDevice9* d = nullptr;
    if (FAILED(sc->GetDevice(&d))) return;
    IDirect3DSurface9 *back = nullptr, *oldRt = nullptr; IDirect3DStateBlock9* block = nullptr;
    D3DSURFACE_DESC bd;
    const OsdScene* s = nullptr;
    if (SUCCEEDED(sc->GetBackBuffer(0, D3DBACKBUFFER_TYPE_MONO, &back)) && SUCCEEDED(back->GetDesc(&bd)))
        s = OsdCurrent(bd.Width, bd.Height);
    if (s && owner != d) {
        Drop(tex);
        IDirect3DDevice9Ex* e = nullptr;
        ex = SUCCEEDED(d->QueryInterface(__uuidof(IDirect3DDevice9Ex), (void**)&e));
        Drop(e);
        // MANAGED / Ex üzerinde DYNAMIC: cihaz sıfırlamayı (Reset) engellemez.
        if (SUCCEEDED(d->CreateTexture(GK_ATLAS, GK_ATLAS, 1, ex ? D3DUSAGE_DYNAMIC : 0, D3DFMT_A8R8G8B8,
                ex ? D3DPOOL_DEFAULT : D3DPOOL_MANAGED, &tex, 0))) { owner = d; version = 0; }
    }
    D3DLOCKED_RECT lr;
    if (s && tex && version != s->atlasVersion && SUCCEEDED(tex->LockRect(0, &lr, 0, ex ? D3DLOCK_DISCARD : 0))) {
        for (int r = 0; r < GK_ATLAS; r++) memcpy((BYTE*)lr.pBits + (size_t)r * lr.Pitch, s->atlas + (size_t)r * GK_ATLAS * 4, GK_ATLAS * 4);
        tex->UnlockRect(0); version = s->atlasVersion;
    }
    if (s && tex && SUCCEEDED(d->CreateStateBlock(D3DSBT_ALL, &block))) {
        verts.clear();
        for (const OsdVertex& v : s->verts) verts.push_back({ v.x - .5f, v.y - .5f, 0, 1, v.color, v.u, v.v });
        D3DVIEWPORT9 oldVp; d->GetViewport(&oldVp);
        d->GetRenderTarget(0, &oldRt); d->SetRenderTarget(0, back);
        if (SUCCEEDED(d->BeginScene())) {
            d->SetVertexShader(0); d->SetPixelShader(0);
            d->SetFVF(D3DFVF_XYZRHW | D3DFVF_DIFFUSE | D3DFVF_TEX1);
            d->SetTexture(0, tex);
            const DWORD rs[][2] = { {D3DRS_ZENABLE,0}, {D3DRS_CULLMODE,D3DCULL_NONE}, {D3DRS_LIGHTING,0},
                {D3DRS_ALPHATESTENABLE,0}, {D3DRS_STENCILENABLE,0}, {D3DRS_SCISSORTESTENABLE,0},
                {D3DRS_FOGENABLE,0}, {D3DRS_SRGBWRITEENABLE,0}, {D3DRS_COLORWRITEENABLE,0xF},
                {D3DRS_SHADEMODE,D3DSHADE_GOURAUD}, {D3DRS_FILLMODE,D3DFILL_SOLID},
                {D3DRS_SEPARATEALPHABLENDENABLE,0}, {D3DRS_BLENDOP,D3DBLENDOP_ADD},
                {D3DRS_ALPHABLENDENABLE,1}, {D3DRS_SRCBLEND,D3DBLEND_ONE}, {D3DRS_DESTBLEND,D3DBLEND_INVSRCALPHA} };
            for (auto& r : rs) d->SetRenderState((D3DRENDERSTATETYPE)r[0], r[1]);
            d->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_MODULATE);
            d->SetTextureStageState(0, D3DTSS_COLORARG1, D3DTA_TEXTURE);
            d->SetTextureStageState(0, D3DTSS_COLORARG2, D3DTA_DIFFUSE);
            d->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_MODULATE);
            d->SetTextureStageState(0, D3DTSS_ALPHAARG1, D3DTA_TEXTURE);
            d->SetTextureStageState(0, D3DTSS_ALPHAARG2, D3DTA_DIFFUSE);
            d->SetTextureStageState(0, D3DTSS_TEXCOORDINDEX, 0);
            d->SetTextureStageState(0, D3DTSS_TEXTURETRANSFORMFLAGS, D3DTTFF_DISABLE);
            d->SetTextureStageState(1, D3DTSS_COLOROP, D3DTOP_DISABLE);
            d->SetTextureStageState(1, D3DTSS_ALPHAOP, D3DTOP_DISABLE);
            d->SetSamplerState(0, D3DSAMP_MINFILTER, D3DTEXF_POINT);
            d->SetSamplerState(0, D3DSAMP_MAGFILTER, D3DTEXF_POINT);
            d->SetSamplerState(0, D3DSAMP_MIPFILTER, D3DTEXF_NONE);
            d->SetSamplerState(0, D3DSAMP_SRGBTEXTURE, 0);
            d->DrawPrimitiveUP(D3DPT_TRIANGLELIST, (UINT)verts.size() / 3, verts.data(), sizeof(V9));
            d->EndScene();
        }
        if (oldRt) d->SetRenderTarget(0, oldRt);
        block->Apply(); d->SetViewport(&oldVp);
    }
    Drop(block); Drop(oldRt); Drop(back); d->Release();
}
static void DrawOsd9(IDirect3DDevice9* d) {
    IDirect3DSwapChain9* sc = nullptr;
    if (SUCCEEDED(d->GetSwapChain(0, &sc))) { DrawOsd9(sc); sc->Release(); }
}
