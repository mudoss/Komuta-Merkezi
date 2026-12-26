#pragma once
#include <d3d10.h>
#include <d3d10effect.h>
#include "osd.h"
#include "osd_dx12.h"

// ---------------- DirectX 10 ----------------
static struct Dx10 {
    ID3D10Device* dev; ID3D10VertexShader* vs; ID3D10PixelShader* ps; ID3D10InputLayout* layout; ID3D10BlendState* blend;
    ID3D10SamplerState* sampler; ID3D10RasterizerState* raster; ID3D10Buffer* vb;
    ID3D10StateBlock* saved; ID3D10Texture2D* tex; ID3D10ShaderResourceView* srv; int version;
    void Free() {
        Drop(srv); Drop(tex); Drop(saved); Drop(vb); Drop(raster); Drop(sampler); Drop(blend); Drop(layout); Drop(ps); Drop(vs); Drop(dev);
        version = 0;
    }
    bool Init(ID3D10Device* d) {
        dev = d; d->AddRef();
        ID3DBlob *v = OsdShader("vs", "vs_4_0"), *p = OsdShader("ps", "ps_4_0");
        const D3D10_INPUT_ELEMENT_DESC il[] = {
            { "POSITION", 0, DXGI_FORMAT_R32G32_FLOAT, 0, 0, D3D10_INPUT_PER_VERTEX_DATA, 0 },
            { "TEXCOORD", 0, DXGI_FORMAT_R32G32_FLOAT, 0, 8, D3D10_INPUT_PER_VERTEX_DATA, 0 },
            { "COLOR", 0, DXGI_FORMAT_B8G8R8A8_UNORM, 0, 16, D3D10_INPUT_PER_VERTEX_DATA, 0 } };
        if (v && p) {
            d->CreateVertexShader(v->GetBufferPointer(), v->GetBufferSize(), &vs);
            d->CreatePixelShader(p->GetBufferPointer(), p->GetBufferSize(), &ps);
            d->CreateInputLayout(il, 3, v->GetBufferPointer(), v->GetBufferSize(), &layout);
        }
        Drop(v); Drop(p);
        D3D10_BLEND_DESC b = {};
        b.BlendEnable[0] = TRUE; b.SrcBlend = b.SrcBlendAlpha = D3D10_BLEND_ONE;
        b.DestBlend = b.DestBlendAlpha = D3D10_BLEND_INV_SRC_ALPHA;
        b.BlendOp = b.BlendOpAlpha = D3D10_BLEND_OP_ADD;
        b.RenderTargetWriteMask[0] = D3D10_COLOR_WRITE_ENABLE_ALL;
        d->CreateBlendState(&b, &blend);
        D3D10_SAMPLER_DESC sd = {};
        sd.Filter = D3D10_FILTER_MIN_MAG_MIP_POINT;
        sd.AddressU = sd.AddressV = sd.AddressW = D3D10_TEXTURE_ADDRESS_CLAMP; sd.MaxLOD = D3D10_FLOAT32_MAX;
        d->CreateSamplerState(&sd, &sampler);
        D3D10_RASTERIZER_DESC rd = {};
        rd.FillMode = D3D10_FILL_SOLID; rd.CullMode = D3D10_CULL_NONE; rd.DepthClipEnable = TRUE;
        d->CreateRasterizerState(&rd, &raster);
        D3D10_BUFFER_DESC bd = {};
        bd.ByteWidth = GK_VERTS_MAX * sizeof(OsdVertex); bd.Usage = D3D10_USAGE_DYNAMIC;
        bd.BindFlags = D3D10_BIND_VERTEX_BUFFER; bd.CPUAccessFlags = D3D10_CPU_ACCESS_WRITE;
        d->CreateBuffer(&bd, 0, &vb);
        D3D10_TEXTURE2D_DESC td = {};
        td.Width = td.Height = GK_ATLAS; td.MipLevels = td.ArraySize = td.SampleDesc.Count = 1;
        td.Format = DXGI_FORMAT_B8G8R8A8_UNORM; td.BindFlags = D3D10_BIND_SHADER_RESOURCE;
        if (SUCCEEDED(d->CreateTexture2D(&td, 0, &tex))) d->CreateShaderResourceView(tex, 0, &srv);
        D3D10_STATE_BLOCK_MASK mask; memset(&mask, 0xff, sizeof(mask));
        D3D10CreateStateBlock(d, &mask, &saved);
        return vs && ps && layout && blend && sampler && raster && vb && srv && saved;
    }
} g10;

static void Paint10(ID3D10Device* d, IDXGISwapChain* sc) {
    ID3D10Texture2D* back = nullptr;
    if (FAILED(sc->GetBuffer(0, __uuidof(ID3D10Texture2D), (void**)&back))) return;
    D3D10_TEXTURE2D_DESC bd; back->GetDesc(&bd);
    const OsdScene* s = OsdCurrent(bd.Width, bd.Height);
    ID3D10RenderTargetView* rtv = nullptr;
    if (s && g10.dev && g10.dev != d) g10.Free();
    if (s && !g10.dev && !g10.Init(d)) { g10.Free(); s = nullptr; }
    void* data = nullptr;
    if (s && SUCCEEDED(d->CreateRenderTargetView(back, 0, &rtv))) {
        g10.saved->Capture();
        d->ClearState();
        if (g10.version != s->atlasVersion) { d->UpdateSubresource(g10.tex, 0, 0, s->atlas, GK_ATLAS * 4, 0); g10.version = s->atlasVersion; }
        if (SUCCEEDED(g10.vb->Map(D3D10_MAP_WRITE_DISCARD, 0, &data))) {
            OsdToClip(s, (OsdVertex*)data, bd.Width, bd.Height);
            g10.vb->Unmap();
            const UINT stride = sizeof(OsdVertex), offset = 0;
            D3D10_VIEWPORT vp = { 0, 0, bd.Width, bd.Height, 0, 1 };
            d->IASetInputLayout(g10.layout);
            d->IASetVertexBuffers(0, 1, &g10.vb, &stride, &offset);
            d->IASetPrimitiveTopology(D3D10_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
            d->VSSetShader(g10.vs); d->PSSetShader(g10.ps);
            d->PSSetShaderResources(0, 1, &g10.srv);
            d->PSSetSamplers(0, 1, &g10.sampler);
            d->RSSetState(g10.raster);
            d->RSSetViewports(1, &vp);
            d->OMSetRenderTargets(1, &rtv, 0);
            d->OMSetBlendState(g10.blend, 0, 0xffffffff);
            d->Draw((UINT)s->verts.size(), 0);
        }
        g10.saved->Apply();
    }
    Drop(rtv); Drop(back);
}

static void DrawOsdDxgi(IDXGISwapChain* sc) {
    ID3D11Device* d11 = nullptr; ID3D10Device* d10 = nullptr; ID3D12Device* d12 = nullptr;
    if (SUCCEEDED(sc->GetDevice(__uuidof(ID3D11Device), (void**)&d11))) {
        ID3D11Texture2D* back = nullptr;
        if (SUCCEEDED(sc->GetBuffer(0, __uuidof(ID3D11Texture2D), (void**)&back))) { Paint11(d11, back); back->Release(); }
        d11->Release();
    } else if (SUCCEEDED(sc->GetDevice(__uuidof(ID3D10Device), (void**)&d10))) {
        Paint10(d10, sc); d10->Release();
    } else if (SUCCEEDED(sc->GetDevice(__uuidof(ID3D12Device), (void**)&d12))) {
        Paint12(d12, sc); d12->Release();
    }
}

