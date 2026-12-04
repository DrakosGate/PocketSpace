#version 450
precision highp float; // defaults; colour maths opts into mediump below
precision highp int;
// Separable 9-tap gaussian using 5 bilinear taps. a.xy = direction * texel size * radius.
layout(location = 0) in vec2 vUv;
layout(location = 0) out vec4 outColor;
layout(set = 0, binding = 0) uniform mediump sampler2D uSrc; // colour maths in mediump, coordinates highp

layout(push_constant) uniform Params
{
    vec4 a;
} pc;

void main()
{
    vec2 o = pc.a.xy;
    mediump vec3 c = texture(uSrc, vUv).rgb * 0.2270270270;
    c += (texture(uSrc, vUv + o * 1.3846153846).rgb + texture(uSrc, vUv - o * 1.3846153846).rgb) * 0.3162162162;
    c += (texture(uSrc, vUv + o * 3.2307692308).rgb + texture(uSrc, vUv - o * 3.2307692308).rgb) * 0.0702702703;
    outColor = vec4(c, 1.0);
}
