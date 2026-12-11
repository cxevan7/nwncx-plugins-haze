// cx.shader slot "coat": snow gathered on a creature's clothes, hat and weapon. <coat> (0..1, cx.creature set_coat)
// lowers the slope snow holds on, from the flattest tops at a dusting to everything but the undersides near 1. The edge
// is broken by noise in the part's own frame (world minus its origin), so it rides the body rather than swimming.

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
    vec3 local = world - d.model[3].xyz;
    float n = 0.65 * CxCoatNoise(local * 9.0) + 0.35 * CxCoatNoise(local * 31.0);
    float up = mix(Ng.z, N.z, 0.5) + (n - 0.5) * 0.45;
    // the slope snow holds on: only the flattest tops at a dusting, nearly every upper face when buried
    float holds = mix(0.92, -0.05, coat);
    float cover = smoothstep(holds - 0.10, holds + 0.10, up);
    cover *= smoothstep(-0.02, 0.12, Ng.z);   // never on a face looking down
    cover *= smoothstep(0.0, 0.06, coat);
    if (cover <= 0.0) return;
    // a few grains catch the light where the view meets them
    float grain = step(0.985, CxCoatHash(floor(local * 140.0)));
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
