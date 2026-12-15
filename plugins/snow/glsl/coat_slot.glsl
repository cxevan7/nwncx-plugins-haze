// cx.shader slot "coat": snow gathered on a creature's clothes, hat and weapon. <coat> (0..1, cx.creature set_coat)
// lowers the slope snow holds on, from the flattest tops at a dusting to most upper faces near 1, in clumps that join
// as it deepens; a thin coat lets the cloth show through. The edge
// is broken by noise over the part's own texture coordinates (vUV), so it is painted on the cloth and rides every turn,
// stride and swing; world minus the part's origin ignored rotation and skinning, and the pattern swam over the body.

/// Noise cycles per UV unit: a part's texture spans roughly a metre of cloth, so this is the old 9 per metre.
const float CX_COAT_UV_FREQ = 10.0;

/// A hash of a lattice point, 0..1.
float CxCoatHash(vec3 p)
{
    p = fract(p * 0.3183099 + vec3(0.11, 0.17, 0.13));
    p *= 17.0;
    return fract(p.x * p.y * p.z * (p.x + p.y + p.z));
}

/// Value noise, 0..1, trilinear over the lattice.
float CxCoatNoise(vec3 p)
{
    vec3 i = floor(p), f = p - i;
    f = f * f * (3.0 - 2.0 * f);
    float a = mix(CxCoatHash(i), CxCoatHash(i + vec3(1.0, 0.0, 0.0)), f.x);
    float b = mix(CxCoatHash(i + vec3(0.0, 1.0, 0.0)), CxCoatHash(i + vec3(1.0, 1.0, 0.0)), f.x);
    float c = mix(CxCoatHash(i + vec3(0.0, 0.0, 1.0)), CxCoatHash(i + vec3(1.0, 0.0, 1.0)), f.x);
    float e = mix(CxCoatHash(i + vec3(0.0, 1.0, 1.0)), CxCoatHash(i + vec3(1.0, 1.0, 1.0)), f.x);
    return mix(mix(a, b, f.y), mix(c, e, f.y), f.z);
}

void CxPlugCoat(CxDraw d, float coat, vec3 world, vec3 Ng, vec3 V, inout vec3 N, inout vec3 albedo, inout float rough,
                inout float spec, inout float metal, inout vec3 specColor, inout float envLevel)
{
    vec3 local = vec3(vUV * CX_COAT_UV_FREQ, 0.0);
    float n = 0.65 * CxCoatNoise(local) + 0.35 * CxCoatNoise(local * 3.4);
    float up = mix(Ng.z, N.z, 0.5) + (n - 0.5) * 0.35;
    // the slope snow holds on: shoulders, hat brims and forearms first; the sides only once buried
    float holds = mix(0.95, 0.05, coat * coat);
    float cover = smoothstep(holds - 0.08, holds + 0.08, up);
    cover *= smoothstep(0.05, 0.25, Ng.z);   // never on a face looking down or sideways
    // it sits in clumps, joining up as it deepens
    float clump = CxCoatNoise(local * 0.45 + vec3(7.1, 3.3, 1.9));
    cover *= smoothstep(0.75 - 0.6 * coat, 0.9 - 0.5 * coat, clump);
    // a thin coat is a dusting the cloth shows through
    cover *= mix(0.45, 0.95, coat) * smoothstep(0.0, 0.06, coat);
    if (cover <= 0.0) return;
    // a few grains catch the light where the view meets them
    float grain = step(0.985, CxCoatHash(floor(local * 15.5)));
    float facing = clamp(dot(N, V), 0.0, 1.0);
    vec3 snow = vec3(0.84, 0.87, 0.92) + grain * facing * 0.35;
    albedo = mix(albedo, snow, cover);
    rough = mix(rough, 0.72 - 0.25 * grain, cover);
    spec = mix(spec, 0.045, cover);
    metal = mix(metal, 0.0, cover);
    specColor = mix(specColor, vec3(1.0), cover);
    envLevel = mix(envLevel, 0.0, cover);
    N = normalize(mix(N, Ng, 0.5 * cover));   // snow fills the cloth's folds
}
