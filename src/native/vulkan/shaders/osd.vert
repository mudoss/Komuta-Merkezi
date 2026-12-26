#version 450
layout(location = 0) in vec2 pos;    // kırpma uzayı
layout(location = 1) in vec2 uv;
layout(location = 2) in vec4 color;
layout(location = 0) out vec2 oUv;
layout(location = 1) out vec4 oColor;
void main() { oUv = uv; oColor = color; gl_Position = vec4(pos, 0.0, 1.0); }
