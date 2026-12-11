// The icicles' vertex stage (cx.pass at after.transparent): each icicle a bent cone whose radius is a taper times seeded
// bulbs -- lumpy, with an onion drop, a neck and a spike near the tip by water; ropey and wide-rooted as seep ice away
// from it -- with a drip bead at the tip (or an ice mound where a long one meets the ground) and a strip of glaze at its
// root, all built from the vertex index.
#version 460 core
uniform mat4 uVP;
uniform vec4 uIcicleDraw;   // x = this draw's first site, y = growth 0..1, z = the longest icicle (m), w = draw range (m)
uniform vec4 uIcicleLook;   // x = drip rate 0..1, y = sites a row of the site image, z = seconds
uniform sampler2D uIcicleSites;
out vec3 vWorld;
out vec3 vNrm;
out float vDepth;
out float vAlong;           // 0 at the root, 1 at the tip; 2 on the bead, 3 on a mound, 4 on the glaze
out vec2 vClipN;            // the normal in clip xy: the refraction's pull across the screen
out float vThick;           // metres of ice across here
out vec2 vUV;               // around (turns) and down (m): where the streaks and bubbles sit
flat out vec3 vKind;        // x = seed, y = how near water (clear, lumpy), z = how milky
#include "icicle_lib.glsl"

const int ICI_SIDES = 6, ICI_SEGS = 12, ICI_BODY = ICI_SIDES * ICI_SEGS * 6, ICI_BEAD = ICI_BODY + 24, ICI_VERTS = ICI_BEAD + 12;
const ivec2 kIciQuad[6] = ivec2[6](ivec2(0, 0), ivec2(1, 0), ivec2(1, 1), ivec2(0, 0), ivec2(1, 1), ivec2(0, 1));
const vec3 kIciOct[6] = vec3[6](vec3(1.0, 0.0, 0.0), vec3(-1.0, 0.0, 0.0), vec3(0.0, 1.0, 0.0), vec3(0.0, -1.0, 0.0),
                                vec3(0.0, 0.0, 1.0), vec3(0.0, 0.0, -1.0));
const ivec3 kIciOctFace[8] = ivec3[8](ivec3(0, 2, 4), ivec3(2, 1, 4), ivec3(1, 3, 4), ivec3(3, 0, 4),
                                      ivec3(2, 0, 5), ivec3(1, 2, 5), ivec3(3, 1, 5), ivec3(0, 3, 5));

void CxIciNone()
{
    gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
    vWorld = vec3(0.0); vNrm = vec3(0.0, 0.0, 1.0); vDepth = 1.0; vAlong = 0.0; vClipN = vec2(0.0); vThick = 0.0;
    vUV = vec2(0.0); vKind = vec3(0.0);
}

/// The radius at t (0 root, 1 tip) and turn phi: a taper times a few seeded bulbs, an onion drop with a neck and a
/// spike near the tip by water, ropes down a milky one, a frost collar at the root.
float CxIciRadius(float t, float phi, float r0, float len, float seed, float wet, float milky)
{
    float r = r0 * pow(max(1.0 - t, 0.0), 0.85);
    float bump = 0.0;
    for (int i = 0; i < 4; i++)
    {
        float fi = float(i);
        float c = 0.1 + 0.65 * CxIciHash(seed * 17.3 + fi * 5.1);
        float a = (0.25 + 0.5 * CxIciHash(seed * 3.7 + fi * 1.9)) * mix(0.3, 1.0, wet) * (1.0 - 0.6 * milky);
        float w = 0.035 + 0.04 * CxIciHash(seed * 9.1 + fi * 2.3);
        float d = (t - c) / w;
        bump += a * exp(-d * d);
    }
    r *= 1.0 + bump;
    // the drop that froze as it fell: a bulb, a narrow neck, then the short spike the taper leaves
    float ob = (t - 0.8) / 0.06, nk = (t - 0.9) / 0.03;
    r += wet * r0 * 0.38 * exp(-ob * ob);
    r *= 1.0 - wet * 0.5 * exp(-nk * nk);
    r *= 1.0 + 0.06 * sin(t * len * 38.0 + seed * 31.0);
    r *= 1.0 + 0.14 * milky * sin(3.0 * phi + seed * 20.0);
    return r * (1.0 + (0.5 + 0.6 * milky) * (1.0 - smoothstep(0.0, 0.1, t)));
}

void main()
{
    int icicle = gl_VertexIndex / ICI_VERTS, v = gl_VertexIndex - icicle * ICI_VERTS;
    int site = int(uIcicleDraw.x + 0.5) + icicle, cols = max(int(uIcicleLook.y + 0.5), 1);
    ivec2 at = ivec2((site % cols) * 3, site / cols);
    vec4 a = texelFetch(uIcicleSites, at, 0), b = texelFetch(uIcicleSites, at + ivec2(1, 0), 0);
    vec4 k = texelFetch(uIcicleSites, at + ivec2(2, 0), 0);
    vec3 root = a.xyz;
    float seed = b.z, wet = k.x, milky = k.y;
    // the longer ones mature later: each starts at its own share of the growth
    float start = 0.35 * CxIciHash(seed * 91.7);
    float grown = clamp((uIcicleDraw.y - start) / (1.0 - start), 0.0, 1.0);
    float len = uIcicleDraw.z * a.w * pow(grown, 0.8);
    vec4 rc = uVP * vec4(root, 1.0);
    if (len < 0.01 || b.w <= 0.0 || rc.w > uIcicleDraw.w) { CxIciNone(); return; }
    // a long milky one that nearly reaches the ground freezes into it, standing on a mound
    float drop = root.z - k.z;
    bool grounded = milky > 0.5 && drop - len < 0.25 * len && drop > 0.2;
    if (grounded) len = drop;
    // a free one stops short of the ground under it: a low ledge's are short
    else if (drop > 0.0) len = min(len, max(drop - 0.08, 0.0));
    if (len < 0.01) { CxIciNone(); return; }
    float r0 = clamp(len * 0.085, 0.006, 0.05) * b.w;
    // a slight bend, mostly away from the wall, each its own way
    float ang = seed * 43.98;
    vec2 bendDir = normalize(b.xy * 0.6 + vec2(cos(ang), sin(ang)) * 0.4 + 1e-4);
    float bend = grounded ? 0.0 : len * (0.04 + 0.1 * CxIciHash(seed * 13.7));
    vec3 P, N, T;
    float t, thick;
    vec2 uv;
    if (v < ICI_BODY)
    {
        int q = v / 6;
        ivec2 c = kIciQuad[v - q * 6];
        int side = q % ICI_SIDES + c.x, ring = q / ICI_SIDES + c.y;
        t = float(ring) / float(ICI_SEGS);
        vec3 dc = vec3(bendDir * bend * 2.0 * t, -len);
        T = normalize(dc);
        vec3 b1 = normalize(cross(T, vec3(0.0, 1.0, 0.0))), b2 = cross(T, b1);
        float phi = float(side) * (6.2831853 / float(ICI_SIDES)) + seed * 6.2831853;
        vec3 radial = cos(phi) * b1 + sin(phi) * b2;
        float r = CxIciRadius(t, phi, r0, len, seed, wet, milky);
        float dr = (CxIciRadius(min(t + 0.02, 1.0), phi, r0, len, seed, wet, milky)
                  - CxIciRadius(max(t - 0.02, 0.0), phi, r0, len, seed, wet, milky)) / 0.04;
        P = root + vec3(bendDir * bend * t * t, -len * t) + radial * r;
        // the taper tilts the normal down the icicle
        N = normalize(radial - T * dr / length(dc));
        thick = 2.0 * r;
        uv = vec2(float(side) / float(ICI_SIDES), len * t);
    }
    else if (v < ICI_BEAD)
    {
        int f = (v - ICI_BODY) / 3;
        vec3 o = kIciOct[kIciOctFace[f][(v - ICI_BODY) - f * 3]];
        T = normalize(vec3(bendDir * bend * 2.0, -len));
        vec3 b1 = normalize(cross(T, vec3(0.0, 1.0, 0.0))), b2 = cross(T, b1);
        vec3 tip = root + vec3(bendDir * bend, -len);
        if (grounded)
        {
            // the mound: a squat, lumpy dome of seep ice where the column meets the ground
            float rm = r0 * (2.5 + milky) * (0.85 + 0.3 * CxIciHash(seed * 5.3 + float(f)));
            P = vec3(tip.xy, k.z) + vec3(o.xy * rm, max(o.z, 0.0) * r0 * 1.2);
            N = normalize(vec3(o.xy / rm, max(o.z, 0.0) / (r0 * 1.2) + 1e-3));
            t = 3.0;
            thick = r0 * 2.0;
        }
        else
        {
            // the drip bead: a drop swelling at the tip and falling, quicker while it melts
            float period = mix(18.0, 5.0, uIcicleLook.x) * (0.7 + 0.6 * CxIciHash(seed * 7.3));
            float swell = mix(0.75, 0.4 + 0.8 * fract(uIcicleLook.z / period + seed), uIcicleLook.x);
            float rb = clamp(r0 * 0.4, 0.003, 0.01) * swell;
            P = tip + T * rb * 0.6 + (b1 * o.x + b2 * o.y) * rb + T * o.z * rb * 1.3;
            N = normalize(b1 * o.x + b2 * o.y + T * o.z);
            t = 2.0;
            thick = 2.0 * rb;
        }
        uv = P.xy * 4.0;
    }
    else
    {
        // the glaze: a thin skin under the edge and a lip down its face, which the icicles grow out of
        float hw = k.w;
        if (hw <= 0.0) { CxIciNone(); return; }
        int g = v - ICI_BEAD, quad = g / 6;
        ivec2 c = kIciQuad[g - quad * 6];
        vec3 out3 = vec3(b.xy, 0.0), side3 = vec3(-b.y, b.x, 0.0);
        float across = (float(c.x) * 2.0 - 1.0) * hw;
        if (quad == 0)
        {
            P = root + side3 * across + out3 * mix(-0.12, 0.015, float(c.y)) - vec3(0.0, 0.0, 0.004);
            N = vec3(0.0, 0.0, -1.0);
        }
        else
        {
            P = root + side3 * across + out3 * 0.015 + vec3(0.0, 0.0, mix(-0.02 - 0.01 * CxIciHash(seed), CX_ICI_LIP_M + 0.01, float(c.y)));
            N = out3;
        }
        t = 4.0;
        thick = 0.006;
        uv = vec2(dot(P.xy, side3.xy), P.z) * 4.0;
    }
    vWorld = P;
    vNrm = N;
    gl_Position = uVP * vec4(P, 1.0);
    vDepth = gl_Position.w;
    vAlong = t;
    vClipN = (uVP * vec4(N, 0.0)).xy;
    vThick = thick;
    vUV = uv;
    vKind = vec3(seed, wet, milky);
}
