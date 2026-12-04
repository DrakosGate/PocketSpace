#version 450
#extension GL_GOOGLE_include_directive : require
// Bloom bright-pass + 2x downsample. Takes the max of the 2x2 source block so 1px lines keep
// their full intensity, then applies a soft luminance threshold. Shockwaves displace the sampling.
layout(location = 0) in vec2 vUv;
layout(location = 0) out vec4 outColor;
layout(set = 0, binding = 0) uniform sampler2D uSrc;

layout(push_constant) uniform Params
{
    vec4 a; // x threshold, y knee
} pc;

#include "shockwave.glsl"

void main()
{
    // Shockwaves move the 2x2 source block, so the glow follows the warped lines
    ivec2 size = textureSize(uSrc, 0);
    vec2 uv = (floor(gl_FragCoord.xy) * 2.0 + 1.0) / vec2(size);
    Warp warp = shockwave(uv);
    uv += warp.offset;
    ivec2 base = ivec2(floor(uv * vec2(size) - 0.5));
    ivec2 limit = size - 1;
    base = clamp(base, ivec2(0), limit);
    vec3 c = texelFetch(uSrc, min(base, limit), 0).rgb;
    c = max(c, texelFetch(uSrc, min(base + ivec2(1, 0), limit), 0).rgb);
    c = max(c, texelFetch(uSrc, min(base + ivec2(0, 1), limit), 0).rgb);
    c = max(c, texelFetch(uSrc, min(base + ivec2(1, 1), limit), 0).rgb);
    c += warp.rim; // the tinted rim glows through the same soft threshold
    float luma = max(c.r, max(c.g, c.b));
    outColor = vec4(c * smoothstep(pc.a.x, pc.a.x + pc.a.y, luma), 1.0);
}
