#version 450
layout(set = 0, binding = 0) uniform sampler2D atlas;
layout(push_constant) uniform P { int srgb; } p;
layout(location = 0) in vec2 uv;
layout(location = 1) in vec4 color;
layout(location = 0) out vec4 o;
void main() {
    o = texture(atlas, uv) * color;
    // sRGB hedefe yazarken donanım yeniden kodlar; renkler solmasın diye önce doğrusala çevir.
    if (p.srgb != 0 && o.a > 0.0) {
        vec3 c = o.rgb / o.a;
        c = mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(0.04045, c));
        o.rgb = c * o.a;
    }
}
