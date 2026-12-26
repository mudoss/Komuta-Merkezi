#pragma once
#include <windows.h>
#include <GL/gl.h>
#include "osd.h"
// OpenGL: uyumluluk (compatibility) bağlamlarında sabit işlev hattıyla çizer.
// Core profile bağlamlarında OSD çizilmez (FPS sınırlayıcı yine çalışır).
#ifndef GL_BGRA
#define GL_BGRA 0x80E1
#endif
typedef void (WINAPI *PFNUSEPROGRAM)(GLuint); typedef void (WINAPI *PFNBINDVAO)(GLuint);
typedef void (WINAPI *PFNACTIVETEX)(GLenum); typedef void (WINAPI *PFNBINDBUF)(GLenum, GLuint);

static void DrawOsdGL(HDC dc) {
    static HGLRC ctx; static GLuint tex; static int version; static bool core, probed;
    HGLRC cur = wglGetCurrentContext();
    if (!cur) return;
    if (cur != ctx) { ctx = cur; tex = 0; version = 0; probed = false; }
    if (!probed) {
        probed = true; glGetError();
        const char* v = (const char*)glGetString(GL_VERSION);
        GLint mask = 0;
        if (v && v[0] >= '3') glGetIntegerv(0x9126 /*CONTEXT_PROFILE_MASK*/, &mask);
        if (glGetError() != GL_NO_ERROR) mask = 0;
        core = (mask & 1) != 0;
    }
    if (core) return;
    HWND wnd = WindowFromDC(dc); RECT rc;
    if (!wnd || !GetClientRect(wnd, &rc)) return;
    const OsdScene* scene = OsdCurrent(rc.right, rc.bottom);
    if (!scene) return;
    auto useProgram = (PFNUSEPROGRAM)wglGetProcAddress("glUseProgram");
    auto bindVao = (PFNBINDVAO)wglGetProcAddress("glBindVertexArray");
    auto activeTex = (PFNACTIVETEX)wglGetProcAddress("glActiveTexture");
    auto bindBuf = (PFNBINDBUF)wglGetProcAddress("glBindBuffer");
    GLint prog = 0, vao = 0, unit = 0x84C0, pbo = 0;
    if (useProgram) glGetIntegerv(0x8B8D, &prog);
    if (bindVao) glGetIntegerv(0x85B5, &vao);
    if (activeTex) { glGetIntegerv(0x84E0, &unit); activeTex(0x84C0); }
    if (bindBuf) { glGetIntegerv(0x88EF, &pbo); bindBuf(0x88EC, 0); }
    if (useProgram) useProgram(0);
    if (bindVao) bindVao(0);
    glPushAttrib(GL_ALL_ATTRIB_BITS); glPushClientAttrib(GL_CLIENT_ALL_ATTRIB_BITS);
    if (!tex) glGenTextures(1, &tex);
    glBindTexture(GL_TEXTURE_2D, tex);
    glPixelStorei(GL_UNPACK_ALIGNMENT, 1); glPixelStorei(GL_UNPACK_ROW_LENGTH, 0);
    glPixelStorei(GL_UNPACK_SKIP_ROWS, 0); glPixelStorei(GL_UNPACK_SKIP_PIXELS, 0);
    if (version != scene->atlasVersion) {             // yalnızca yeni harf geldiğinde
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_NEAREST);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_NEAREST);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, 0x812F); glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, 0x812F);
        glTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, GK_ATLAS, GK_ATLAS, 0, GL_BGRA, GL_UNSIGNED_BYTE, scene->atlas);
        version = scene->atlasVersion;
    }
    int sw = rc.right, sh = rc.bottom;
    glViewport(0, 0, sw, sh); glDisable(GL_SCISSOR_TEST);
    glMatrixMode(GL_PROJECTION); glPushMatrix(); glLoadIdentity(); glOrtho(0, sw, sh, 0, -1, 1);
    glMatrixMode(GL_MODELVIEW); glPushMatrix(); glLoadIdentity();
    glMatrixMode(GL_TEXTURE); glPushMatrix(); glLoadIdentity();
    glDisable(GL_DEPTH_TEST); glDisable(GL_CULL_FACE); glDisable(GL_LIGHTING); glDisable(GL_FOG);
    glDisable(GL_ALPHA_TEST); glDisable(GL_STENCIL_TEST);
    glColorMask(1, 1, 1, 1); glEnable(GL_TEXTURE_2D);
    glTexEnvi(GL_TEXTURE_ENV, GL_TEXTURE_ENV_MODE, GL_MODULATE);
    glEnable(GL_BLEND); glBlendFunc(GL_ONE, GL_ONE_MINUS_SRC_ALPHA);
    glShadeModel(GL_SMOOTH); glPolygonMode(GL_FRONT_AND_BACK, GL_FILL);
    glBegin(GL_TRIANGLES);
    for (const OsdVertex& v : scene->verts) {
        glColor4ub((GLubyte)(v.color >> 16), (GLubyte)(v.color >> 8), (GLubyte)v.color, (GLubyte)(v.color >> 24));
        glTexCoord2f(v.u, v.v); glVertex2f(v.x, v.y);
    }
    glEnd();
    glMatrixMode(GL_TEXTURE); glPopMatrix();
    glMatrixMode(GL_MODELVIEW); glPopMatrix();
    glMatrixMode(GL_PROJECTION); glPopMatrix();
    glPopClientAttrib(); glPopAttrib();
    if (bindBuf) bindBuf(0x88EC, pbo);
    if (activeTex) activeTex(unit);
    if (bindVao) bindVao(vao);
    if (useProgram) useProgram(prog);
}
