#version 450
#extension GL_GOOGLE_include_directive : require
precision highp float; // defaults; colour maths opts into mediump below
precision highp int;
// CRT composite: barrel curvature, sharp-bilinear canvas sampling with mild chromatic aberration,
// scanlines, aperture-grille mask, additive bloom, vignette, rounded dark corners and shockwave warp.
layout(location = 0) in vec2 vUv;
layout(location = 0) out vec4 outColor;
// Precision: coordinates stay highp (360-texel canvas lookups need it); colour maths is mediump (fp16 on mobile GPUs,
// ample for 8-bit output) and the samplers return mediump.
layout(set = 0, binding = 0) uniform mediump sampler2D uCanvas;
layout(set = 0, binding = 1) uniform mediump sampler2D uBloom;

layout(push_constant) uniform Params
{
    vec4 sizes;  // xy output (viewport) size in px, zw canvas size
    vec4 a;      // x bloom strength, y scanline intensity, z mask intensity, w curvature
    vec4 b;      // x vignette, y corner radius, z chromatic aberration (canvas px), w brightness
    vec4 c;      // x sharpness (output px per canvas px), y mask scale (px per triad stripe), zw screen shake (canvas UV)
} pc;

#include "shockwave.glsl"

vec2 barrel(vec2 uv, float k)
{
    vec2 p = uv * 2.0 - 1.0;
    p *= 1.0 + k * dot(p, p) * vec2(1.0, 1.15);
    return p * 0.5 + 0.5;
}

// Sharp bilinear: nearest-looking pixels with an antialiased edge one output pixel wide
mediump vec3 canvasAt(vec2 uv)
{
    vec2 size = pc.sizes.zw;
    vec2 px = uv * size - 0.5;
    vec2 base = floor(px);
    vec2 f = clamp((px - base - 0.5) * pc.c.x + 0.5, 0.0, 1.0);
    return texture(uCanvas, (base + 0.5 + f) / size).rgb;
}

void main()
{
    vec2 uv = barrel(vUv, pc.a.w);

    // Rounded-rectangle tube edge (also hides anything curved past the edge)
    vec2 q = abs(uv * 2.0 - 1.0);
    float r = pc.b.y;
    float dist = length(max(q - (1.0 - r), 0.0)) - r;
    float aa = 2.0 / min(pc.sizes.x, pc.sizes.y);
    mediump float tube = 1.0 - smoothstep(-aa, aa, dist);
    if (tube <= 0.0)
    {
        outColor = vec4(0.0, 0.0, 0.0, 1.0);
        return;
    }

    // Screen shake: the picture moves inside the fixed tube (curvature, mask, vignette and corners stay put);
    // what slides in from outside the canvas is black
    vec2 tubeUv = uv;
    uv -= pc.c.zw;
    vec2 edge = step(vec2(0.0), uv) * step(uv, vec2(1.0));
    mediump float inside = edge.x * edge.y;

    // Chromatic aberration grows toward the edges
    vec2 ca = (tubeUv - 0.5) * 2.0 * (pc.b.z / pc.sizes.zw);
    // Shockwave warp in canvas UV (after curvature); a faint red/blue split on the ring edges.
    // The bloom texture was already warped by the bright-pass, so it's sampled unwarped below.
    Warp warp = shockwave(uv);
    float split = uShock.header.z;
    mediump vec3 col;
    col.r = canvasAt(uv + ca + warp.offset * (1.0 + split)).r;
    col.g = canvasAt(uv + warp.offset).g;
    col.b = canvasAt(uv - ca + warp.offset * (1.0 - split)).b;

    // Inside rings only: a faint black lift so the bent scanlines show over empty space, plus the tinted rim
    col += warp.lift + warp.rim;

    // Scanlines: bright at each canvas row's centre, darker between rows (bent by the warp when enabled)
    vec2 screenWarp = warp.offset * uShock.header.w;
    float row = fract((uv.y + screenWarp.y) * pc.sizes.w);
    mediump float beam = 0.5 + 0.5 * cos(6.2831853 * (row - 0.5));
    col *= mix(1.0 - pc.a.y, 1.0, beam);

    // Aperture grille: vertical RGB stripes in output pixels
    int stripe = int(floor(max(gl_FragCoord.x + screenWarp.x * pc.sizes.x, 0.0) / max(pc.c.y, 1.0))) % 3;
    mediump vec3 mask = vec3(1.0 - pc.a.z);
    mask[stripe] = 1.0;
    col *= mask;

    col *= pc.b.w;
    col += texture(uBloom, uv).rgb * pc.a.x;
    col *= inside;

    // Vignette
    mediump vec2 v = tubeUv * (1.0 - tubeUv);
    col *= mix(1.0, clamp(pow(v.x * v.y * 16.0, 0.35), 0.0, 1.0), pc.b.x);

    outColor = vec4(col * tube, 1.0);
}
