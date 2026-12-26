#pragma once
// Paylaşımlı bellekten köşe listesi üretir. Windows'a bağlı değildir; tüm grafik API'leri aynı listeyi çizer.
#include <math.h>
#include <string.h>
#include <vector>
#include <algorithm>
#include "../common/osd_shared.h"
#ifdef _MSC_VER
#include <intrin.h>
#elif !defined(_ReadWriteBarrier)
#define _ReadWriteBarrier() __asm__ __volatile__("" ::: "memory")
#endif

struct OsdVertex { float x, y, u, v; uint32_t color; };     // x,y piksel; u,v 0..1
#define GK_VERTS_MAX ((GK_QUADS_MAX + (GK_GRAPH_SAMPLES - 1) * 3) * 6)

struct OsdScene {
    std::vector<OsdVertex> verts;      // üçgen listesi
    const uint8_t* atlas = nullptr;    // GK_ATLAS x GK_ATLAS
    int atlasVersion = 0;
};

class OsdBuilder {
    std::vector<GkQuad> quads_, tq_;
    std::vector<uint8_t> atlas_, ta_;
    struct Head { int atlasVersion, width, height, anchor, mx, my, n, gx, gy, gw, gh; uint32_t gcolor; int lw, lh; } h_ = {};
    long srcSeq_ = -1;
    float graphMax_ = 20.0f;
    OsdScene scene_;

    // Uygulama yazarken okursak eski kopya kalır: OSD yanıp sönmez, yarım güncelleme görünmez.
    void Fetch(const GkOsd* o) {
        const long s = o->seq;
        if ((s & 1) || s == srcSeq_) return;
        _ReadWriteBarrier();
        Head h = { o->atlasVersion, o->width, o->height, o->anchor, o->marginX, o->marginY, o->quadCount,
                   o->graphX, o->graphY, o->graphW, o->graphH, o->graphColor, o->labelW, o->labelH };
        if (h.n < 0 || h.n > GK_QUADS_MAX) h.n = 0;
        tq_.assign(o->quads, o->quads + h.n);
        const bool newAtlas = h.width > 0 && h.atlasVersion != scene_.atlasVersion;
        if (newAtlas) ta_.assign(o->atlas, o->atlas + (size_t)GK_ATLAS * GK_ATLAS * 4);
        _ReadWriteBarrier();
        if (o->seq != s) return;
        h_ = h; quads_.swap(tq_); srcSeq_ = s;
        if (newAtlas) { atlas_.swap(ta_); scene_.atlas = atlas_.data(); scene_.atlasVersion = h.atlasVersion; }
    }

    void Vertex(float x, float y, float u, float v, uint32_t c) { scene_.verts.push_back({ x, y, u / GK_ATLAS, v / GK_ATLAS, c }); }
    void Quad(float x, float y, const GkQuad& q) {
        const float r = x + q.w, b = y + q.h, u = q.u, v = q.v, u2 = u + q.w, v2 = v + q.h;
        // Beyaz bölge (arka plan) tek noktadan örneklenir.
        const bool solid = q.u == 0 && q.v == 0;
        const float a = solid ? 2 : u, c = solid ? 2 : v, d = solid ? 2 : u2, e = solid ? 2 : v2;
        Vertex(x, y, a, c, q.color); Vertex(r, y, d, c, q.color); Vertex(x, b, a, e, q.color);
        Vertex(x, b, a, e, q.color); Vertex(r, y, d, c, q.color); Vertex(r, b, d, e, q.color);
    }
    static uint32_t Premul(uint32_t argb, float k) {
        const float a = (argb >> 24) * k / 255.0f;
        return ((uint32_t)((argb >> 24) * k + .5f) << 24) | ((uint32_t)(((argb >> 16) & 255) * a + .5f) << 16)
             | ((uint32_t)(((argb >> 8) & 255) * a + .5f) << 8) | (uint32_t)((argb & 255) * a + .5f);
    }
    // 1,4 px çizgi: dolu orta şerit ve iki yanda 1 px yumuşatma.
    void Segment(float ax, float ay, float bx, float by, uint32_t full) {
        const float dx = bx - ax, dy = by - ay, len = sqrtf(dx * dx + dy * dy);
        if (len <= 0) return;
        const float nx = -dy / len, ny = dx / len;
        const float off[4] = { -1.2f, -0.2f, 0.2f, 1.2f };
        const uint32_t col[4] = { 0, full, full, 0 };
        for (int s = 0; s < 3; s++) {
            const float o0 = off[s], o1 = off[s + 1]; const uint32_t c0 = col[s], c1 = col[s + 1];
            Vertex(ax + nx * o0, ay + ny * o0, 2, 2, c0); Vertex(bx + nx * o0, by + ny * o0, 2, 2, c0); Vertex(ax + nx * o1, ay + ny * o1, 2, 2, c1);
            Vertex(ax + nx * o1, ay + ny * o1, 2, 2, c1); Vertex(bx + nx * o0, by + ny * o0, 2, 2, c0); Vertex(bx + nx * o1, by + ny * o1, 2, 2, c1);
        }
    }

public:
    // ring: kare süresi halkası (yoksa nullptr). sw,sh: arka tampon boyutu. OSD yoksa nullptr.
    const OsdScene* Build(const GkOsd* o, const float* ring, int ringSize, long head, int sw, int sh) {
        if (!o) return nullptr;
        Fetch(o);
        if (h_.width <= 0 || h_.height <= 0 || !scene_.atlas) return nullptr;
        const float ox = (float)((h_.anchor & 1) ? sw - h_.width - h_.mx : h_.mx);
        const float oy = (float)((h_.anchor & 2) ? sh - h_.height - h_.my : h_.my);
        scene_.verts.clear();
        scene_.verts.reserve(GK_VERTS_MAX);
        for (const GkQuad& q : quads_) if (!(q.flags & GK_QUAD_FOLLOW)) Quad(ox + q.x, oy + q.y, q);

        int n = head < GK_GRAPH_SAMPLES ? (int)head : GK_GRAPH_SAMPLES;
        if (ring && h_.gw > 4 && h_.gh > 4 && n >= 2) {
            float data[GK_GRAPH_SAMPLES];
            for (int i = 0; i < n; i++) data[i] = ring[(unsigned long)(head - n + i) % ringSize];
            // RTSS gibi sabit ölçek: 0-50 ms.
            const float max = 50.0f;
            const uint32_t color = Premul(h_.gcolor, 1);
            float px = 0, py = 0;
            for (int i = 0; i < n; i++) {
                float v = data[i] / max; v = v < 0 ? 0 : v > 1 ? 1 : v;
                const float x = 2 + (h_.gw - 4) * (float)i / (n - 1), y = h_.gh - 2 - (h_.gh - 4) * v;
                if (i) Segment(ox + h_.gx + px, oy + h_.gy + py, ox + h_.gx + x, oy + h_.gy + y, color);
                px = x; py = y;
            }
            float lx = (float)(h_.gx + h_.gw - h_.lw - 2);
            if (lx < h_.gx + 2) lx = (float)(h_.gx + 2);
            float ly = (float)(h_.gy + 2);
            const float bx = ox + floorf(lx + .5f), by = oy + floorf(ly + .5f);
            for (const GkQuad& q : quads_) if (q.flags & GK_QUAD_FOLLOW) Quad(bx + q.x, by + q.y, q);
        }
        return scene_.verts.empty() ? nullptr : &scene_;
    }
};
