// The icicles' fragment stage (cx.pass at after.transparent): clear ice that refracts the scene behind it, brightens at
// its rim, catches the sun and the sky, frosts white at the root and drips a clear bead at the tip.
#version 460 core
#define CX_FS 1
#define CX_LIGHT_LITE 1   // CX-188: cx_lightfrag's slimmed walk -- one shadow tap per light
#define CX_SKY_VIEW 1
in vec3 vWorld;
in vec3 vNrm;
in float vDepth;
in float vAlong;           // 0 root .. 1 tip; 2 bead, 3 mound, 4 glaze
in vec2 vClipN;
in float vThick;
in vec2 vUV;
flat in vec3 vKind;        // seed, how near water, how milky
#include "cx_featdecl.glsl"
#include "cx_keyfogdecl.glsl"
uniform int uViz;          // /alloy viz: 3 = sun visibility, as the lit stage's own
uniform float uShade;      // past this, no shadow or per-fragment cluster taps
uniform int uLit;          // 0 = no cluster build this pass: ambient + sun only
uniform int uOit;          // the weather library's OIT gate: this pass never composites, so it reads 0
#include "cx_pass.glsl"
#include "cx_skyview.glsl"
uniform samplerCube uProbe;
#include "cx_ssr.glsl"
layout(location = 0) out vec4 frag;
#include "cx_localshadow.glsl"
#include "cx_lightfrag.glsl"
#include "cx_sunshadow.glsl"
#include "cx_wx_lib.glsl"
#include "cx_keyfog.glsl"
#include "cx_vanenv_f.glsl"
#include "cx_target.glsl"
#include "cx_hook_f.glsl"
#include "cx_overlays.glsl"
uniform sampler2D uFbColor;  // cx.pass v3: the scene as it stood before this pass
uniform sampler2D uFbDepth;  // ...and its depth, reversed
uniform vec4 uIcicleDraw;    // w = draw range (m)
#include "icicle_lib.glsl"

void main()
{
    vec3 N = normalize(vNrm);
    vec3 V = normalize(uEyePos - vWorld);
    float ndv = dot(N, V);
    // the far wall: the near one already refracts what lies behind both
    if (ndv <= 0.0) discard;
    float kh = CxKeyhole(1.0, vWorld, vDepth);
    if (kh < 0.0) discard;
    float seed = vKind.x, wet = vKind.y;
    bool body = vAlong <= 1.0, bead = vAlong > 1.5 && vAlong < 2.5, mound = vAlong > 2.5 && vAlong < 3.5, glaze = vAlong > 3.5;
    float ndl = max(dot(N, uAreaDir), 0.0);
    bool near = vDepth <= uShade;
    float sh = near ? CxSunShadow(vWorld, N, 1.0, ndl) : 1.0;
    if (uViz == 3) { frag = vec4(vec3(sh), 1.0); return; }
    float skyView = CxSkyView(vWorld, N);
    vec3 points = (uLit != 0 && near) ? CxClusteredDiffuse(vWorld, N, vDepth) : vec3(0.0);
    float fres = CX_ICI_F0 + (1.0 - CX_ICI_F0) * pow(1.0 - ndv, 5.0);
    // refraction: the scene behind, pulled across the screen by the slant of the surface (a convex lens turns it
    // over), never from something standing in front of the ice; lumpy spray ice bends it hardest
    vec2 px = 1.0 / vec2(textureSize(uFbColor, 0));
    vec2 uv0 = gl_FragCoord.xy * px;
    float pull = (bead ? 2.2 : 1.4) * (1.0 + wet) * max(vThick, 0.004);
    vec2 uv = clamp(uv0 - 0.5 * vClipN * pull / max(vDepth, 0.05), px, 1.0 - px);
    if (texture(uFbDepth, uv).r > gl_FragCoord.z) uv = uv0;
    vec3 tint = CX_ICI_TINT * exp(-CX_ICI_ABSORB * vThick);
    vec3 through = texture(uFbColor, uv).rgb * tint * (1.0 - fres);
    // inside the ice: frost streaks running down it and trapped bubbles, faded where they would alias
    float detail = 1.0 - smoothstep(12.0, 30.0, vDepth);
    float streak = smoothstep(0.62, 0.92, CxIciNoise(vec2(vUV.x * 7.0 + seed * 13.0, vUV.y * 2.5))) * detail;
    vec2 bc = vec2(vUV.x * 14.0, vUV.y * 40.0);
    float bubble = CxIciHash(dot(floor(bc), vec2(1.0, 57.0)) + seed * 101.0) > 0.88
                 ? (1.0 - smoothstep(0.12, 0.32, length(fract(bc) - 0.5))) * detail : 0.0;
    vec3 ambient = uAreaAmbient * skyView;
    vec3 diffuse = CxLitFloor(ambient + uAreaDiffuse * sh * (0.7 * ndl + 0.3) + points);
    vec3 scatter = (ambient + uAreaDiffuse * sh * (0.5 * ndl + 0.15) + points) * (0.06 + 0.25 * streak + 0.5 * bubble) * tint;
    // the sky or the probe in the surface, and a rim brightened past the plain Fresnel
    vec3 R = reflect(-V, N);
    vec3 env = uProbeMips > 0.0 ? CxProbeFetch(uProbe, vWorld, R, 0.0) * uProbeGain : uFogSkyColor * skyView;
    vec3 rim = pow(1.0 - ndv, 3.0) * (ambient + uFogSkyColor * 0.3 * skyView) * (0.35 + 0.35 * wet);
    // the sun's glint: a tight, energy-kept Blinn lobe off a smooth surface
    vec3 H = normalize(uAreaDir + V);
    float fh = CX_ICI_F0 + (1.0 - CX_ICI_F0) * pow(1.0 - max(dot(H, V), 0.0), 5.0);
    vec3 spec = uAreaDiffuse * sh * ndl * fh * pow(max(dot(N, H), 0.0), 500.0) * (508.0 / 25.13) * 1.5;
    vec3 ice = through + scatter + env * fres + rim + spec;
    // milky seep ice: white with trapped air, milkier toward the root and along the streaks; the mound milkier still
    float milky = glaze || bead ? 0.0 : clamp(vKind.z * (mound ? 1.2 : 0.9) + 0.15 * vKind.z * (1.0 - min(vAlong, 1.0)) + 0.15 * streak, 0.0, 1.0);
    vec3 white = CX_ICI_FROST * diffuse + spec * 0.3 + env * fres;
    vec3 col = mix(ice, white, milky * 0.9);
    // rime at the root, white and nearly opaque
    float frost = body ? 1.0 - smoothstep(0.0, 0.16 + 0.12 * seed, vAlong) : 0.0;
    col = mix(col, CX_ICI_FROST * diffuse + spec * 0.3, frost * 0.85);
    // slightly translucent: a little of the plain scene shows through, more at the clear tip, the bead and the glaze;
    // milky ice is nearly opaque but thins at its edges
    float alpha = bead ? 0.8 : glaze ? 0.6 : mix(0.9, 0.8, smoothstep(0.7, 1.0, vAlong));
    alpha = mix(alpha, 0.97, max(milky, frost));
    alpha *= mix(1.0, 0.7, milky * (1.0 - ndv) * (1.0 - ndv));
    alpha *= 1.0 - smoothstep(0.8 * uIcicleDraw.w, uIcicleDraw.w, vDepth);
    col = CxFog(col * kh, vWorld, vDepth);
    frag = vec4(CxDisplayOverlays(col), alpha);
}
