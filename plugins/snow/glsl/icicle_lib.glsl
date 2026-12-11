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
