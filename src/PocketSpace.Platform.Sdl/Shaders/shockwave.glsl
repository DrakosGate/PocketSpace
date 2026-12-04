// Space-warp shockwaves (included by bright.frag and crt.frag so the bloom bends with the lines).
// Filled by CrtRenderer from the sim's ShockwaveBuffer. Distances are in canvas-height units so rings stay
// round on any canvas aspect; everything works in canvas UV, i.e. after the CRT curvature mapping.
// Every term has compact support inside its ring: pixels outside all rings get exactly zero (OLED black).
layout(set = 0, binding = 2) uniform Shockwaves
{
    vec4 header;    // x active wave count, y canvas aspect (width / height), z chromatic split, w scanline/mask bend (0 = off)
    vec4 waves[48]; // wave i: [3i] centre uv xy, ring radius, ring half-width
                    //         [3i+1] x displacement, y black lift, z rim intensity, w rim half-width
                    //         [3i+2] rgb rim tint
} uShock;

// Specialization constant 0: false builds the pipeline variant used on frames without active waves, so the
// composite and bright-pass carry no shockwave code at all (fewer registers, nothing to evaluate).
layout(constant_id = 0) const bool kWaves = true;

struct Warp
{
    vec2 offset; // canvas-UV offset to add when sampling the canvas
    float lift;  // base luminance inside the rings (before scanlines / mask)
    vec3 rim;    // tinted glow at the wavefronts
};

// Each wave pushes samples radially inside a ring of the given half-width with an odd, smooth lens profile
// (zero at the wavefront and both ring edges); lift follows the ring's bump, the rim a thinner bump.
Warp shockwave(vec2 uv)
{
    Warp r = Warp(vec2(0.0), 0.0, vec3(0.0));
    int count = int(uShock.header.x);
    if (!kWaves || count == 0)
        return r;
    float aspect = uShock.header.y;
    for (int i = 0; i < count; i++)
    {
        vec4 w = uShock.waves[3 * i];
        vec2 d = uv - w.xy;
        d -= round(d); // nearest wrapped copy: a ring crossing an edge also ripples on the opposite edge
        d.x *= aspect;
        float dist = length(d);
        float x = (dist - w.z) / w.w;
        if (abs(x) >= 1.0 || dist < 1e-5)
            continue;
        vec4 p = uShock.waves[3 * i + 1];
        float fall = 1.0 - x * x;
        float bump = fall * fall;
        r.offset -= d / dist * (p.x * x * bump * 3.4939); // x * bump peaks at 1 / 3.4939 where |x| = 1/sqrt(5)
        r.lift += p.y * bump;
        float y = (dist - w.z) / p.w;
        if (abs(y) < 1.0)
        {
            float rim = 1.0 - y * y;
            r.rim += uShock.waves[3 * i + 2].rgb * (p.z * rim * rim);
        }
    }
    r.offset.x /= aspect;
    return r;
}
