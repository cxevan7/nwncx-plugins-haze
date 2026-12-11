// The icicles' shared bits, spliced into both stages by the plugin.

/// A hash of one float, 0..1.
float CxIciHash(float n) { return fract(sin(n * 12.9898 + 4.1414) * 43758.5453); }

/// Ice's tint per metre of ice the light crossed: a faint blue-white.
const vec3 CX_ICI_ABSORB = vec3(3.0, 1.2, 0.6);
const vec3 CX_ICI_TINT = vec3(0.93, 0.97, 1.0);
/// The frost at the root: rime, white with a cold cast.
const vec3 CX_ICI_FROST = vec3(0.90, 0.94, 1.0);
/// Ice's reflectance head on (index 1.31).
const float CX_ICI_F0 = 0.018;
/// How far under the blocker's top an icicle hangs (Icicles.LipM): the glaze's lip reaches back up to it.
const float CX_ICI_LIP_M = 0.05;

/// Value noise, 0..1.
float CxIciNoise(vec2 p)
{
    vec2 i = floor(p), f = p - i;
    f = f * f * (3.0 - 2.0 * f);
    float a = CxIciHash(dot(i, vec2(1.0, 57.0))), b = CxIciHash(dot(i + vec2(1.0, 0.0), vec2(1.0, 57.0)));
    float c = CxIciHash(dot(i + vec2(0.0, 1.0), vec2(1.0, 57.0))), d = CxIciHash(dot(i + vec2(1.0, 1.0), vec2(1.0, 57.0)));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}
