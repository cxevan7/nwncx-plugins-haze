// The icicles' vertex stage (cx.pass at after.transparent): each icicle a tapered, slightly bent cone hung from its site,
// rippled and collared with frost at the root, with a drip bead at the tip, all built from the vertex index.
#version 460 core
uniform mat4 uVP;
uniform vec4 uIcicleDraw;   // x = this draw's first site, y = growth 0..1, z = the longest icicle (m), w = draw range (m)
uniform vec4 uIcicleLook;   // x = drip rate 0..1, y = sites a row of the site image, z = seconds
uniform sampler2D uIcicleSites;
out vec3 vWorld;
out vec3 vNrm;
out float vDepth;
out float vAlong;           // 0 at the root, 1 at the tip, 2 on the bead
out vec2 vClipN;            // the normal in clip xy: the refraction's pull across the screen
out float vThick;           // metres of ice across here
flat out float vSeed;
#include "icicle_lib.glsl"

const int ICI_SIDES = 6, ICI_SEGS = 6, ICI_BODY = ICI_SIDES * ICI_SEGS * 6, ICI_VERTS = ICI_BODY + 24;
const ivec2 kIciQuad[6] = ivec2[6](ivec2(0, 0), ivec2(1, 0), ivec2(1, 1), ivec2(0, 0), ivec2(1, 1), ivec2(0, 1));
const vec3 kIciOct[6] = vec3[6](vec3(1.0, 0.0, 0.0), vec3(-1.0, 0.0, 0.0), vec3(0.0, 1.0, 0.0), vec3(0.0, -1.0, 0.0),
                                vec3(0.0, 0.0, 1.0), vec3(0.0, 0.0, -1.0));
const ivec3 kIciOctFace[8] = ivec3[8](ivec3(0, 2, 4), ivec3(2, 1, 4), ivec3(1, 3, 4), ivec3(3, 0, 4),
                                      ivec3(2, 0, 5), ivec3(1, 2, 5), ivec3(3, 1, 5), ivec3(0, 3, 5));

void CxIciNone()
{
    gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
    vWorld = vec3(0.0); vNrm = vec3(0.0, 0.0, 1.0); vDepth = 1.0; vAlong = 0.0; vClipN = vec2(0.0); vThick = 0.0; vSeed = 0.0;
}

/// The radius at t (0 root, 1 tip): a taper to a point, a frost collar at the root, ripples where meltwater refroze.
float CxIciRadius(float t, float r0, float len, float seed)
{
    float r = r0 * pow(max(1.0 - t, 0.0), 0.85);
    r *= 1.0 + 0.07 * sin(t * len * 38.0 + seed * 31.0);
    return r * (1.0 + 0.5 * (1.0 - smoothstep(0.0, 0.1, t)));
}

void main()
{
    int icicle = gl_VertexIndex / ICI_VERTS, v = gl_VertexIndex - icicle * ICI_VERTS;
    int site = int(uIcicleDraw.x + 0.5) + icicle, cols = max(int(uIcicleLook.y + 0.5), 1);
    ivec2 at = ivec2((site % cols) * 2, site / cols);
    vec4 a = texelFetch(uIcicleSites, at, 0), b = texelFetch(uIcicleSites, at + ivec2(1, 0), 0);
    vec3 root = a.xyz;
    float seed = b.z;
    // the longer ones mature later: each starts at its own share of the growth
    float start = 0.35 * CxIciHash(seed * 91.7);
    float grown = clamp((uIcicleDraw.y - start) / (1.0 - start), 0.0, 1.0);
    float len = uIcicleDraw.z * a.w * pow(grown, 0.8);
    vec4 rc = uVP * vec4(root, 1.0);
    if (len < 0.01 || b.w <= 0.0 || rc.w > uIcicleDraw.w) { CxIciNone(); return; }
    float r0 = clamp(len * 0.085, 0.006, 0.05) * b.w;
    // a slight bend, mostly away from the wall, each its own way
    float ang = seed * 43.98;
    vec2 bendDir = normalize(b.xy * 0.6 + vec2(cos(ang), sin(ang)) * 0.4 + 1e-4);
    float bend = len * (0.04 + 0.1 * CxIciHash(seed * 13.7));
    vec3 P, N, T;
    float t, thick;
    if (v < ICI_BODY)
    {
        int q = v / 6;
        ivec2 c = kIciQuad[v - q * 6];
        int side = q % ICI_SIDES + c.x, ring = q / ICI_SIDES + c.y;
        t = float(ring) / float(ICI_SEGS);
        // more rings toward the tip, where the taper turns
        t = 1.0 - pow(1.0 - t, 1.25);
        vec3 dc = vec3(bendDir * bend * 2.0 * t, -len);
        T = normalize(dc);
        vec3 b1 = normalize(cross(T, vec3(0.0, 1.0, 0.0))), b2 = cross(T, b1);
        float phi = float(side) * (6.2831853 / float(ICI_SIDES)) + seed * 6.2831853;
        vec3 radial = cos(phi) * b1 + sin(phi) * b2;
        float r = CxIciRadius(t, r0, len, seed);
        float dr = (CxIciRadius(min(t + 0.02, 1.0), r0, len, seed) - CxIciRadius(max(t - 0.02, 0.0), r0, len, seed)) / 0.04;
        P = root + vec3(bendDir * bend * t * t, -len * t) + radial * r;
        // the taper tilts the normal down the icicle
        N = normalize(radial - T * dr / length(dc));
        thick = 2.0 * r;
    }
    else
    {
        // the drip bead: a drop swelling at the tip and falling, quicker while it melts
        int f = (v - ICI_BODY) / 3;
        vec3 o = kIciOct[kIciOctFace[f][(v - ICI_BODY) - f * 3]];
        T = normalize(vec3(bendDir * bend * 2.0, -len));
        vec3 b1 = normalize(cross(T, vec3(0.0, 1.0, 0.0))), b2 = cross(T, b1);
        float period = mix(18.0, 5.0, uIcicleLook.x) * (0.7 + 0.6 * CxIciHash(seed * 7.3));
        float swell = mix(0.75, 0.4 + 0.8 * fract(uIcicleLook.z / period + seed), uIcicleLook.x);
        float rb = clamp(r0 * 0.4, 0.003, 0.01) * swell;
        vec3 tip = root + vec3(bendDir * bend, -len);
        P = tip + T * rb * 0.6 + (b1 * o.x + b2 * o.y) * rb + T * o.z * rb * 1.3;
        N = normalize(b1 * o.x + b2 * o.y + T * o.z);
        t = 2.0;
        thick = 2.0 * rb;
    }
    vWorld = P;
    vNrm = N;
    gl_Position = uVP * vec4(P, 1.0);
    vDepth = gl_Position.w;
    vAlong = t;
    vClipN = (uVP * vec4(N, 0.0)).xy;
    vThick = thick;
    vSeed = seed;
}
