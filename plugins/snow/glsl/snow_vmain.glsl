// The snow layer's vertex main, composed after the weather and snow libraries.
/// Half-width of the box a ring averages the carve over, as a share of its cell: a print's wall is sharper than
/// the grid, and sampled bare it came out as a saw.
const float CX_SNOWL_CARVE_BLUR = 0.35;
const ivec2 cxSnowCorner[6] = ivec2[6](ivec2(0, 0), ivec2(1, 0), ivec2(1, 1), ivec2(0, 0), ivec2(1, 1), ivec2(0, 1));

/// The surface at <c>p</c> as the next coarser ring draws it (carved when <c>carve</c>): a border vertex takes this,
/// so the two rings meet edge to edge with no crack.
float CxSnowCoarse(vec2 p, vec2 along, float open, bool carve)
{
    float step = uSnowRing.y;
    float t = dot(p, along) / step;
    float t0 = floor(t);
    vec2 base = p - along * (t - t0) * step;
    float blur = step * CX_SNOWL_CARVE_BLUR;
    float a = CxSnowSurface(base, open, carve, blur).x, b = CxSnowSurface(base + along * step, open, carve, blur).x;
    return mix(a, b, t - t0);
}

/// Metres the shelter is averaged over around a vertex (at least a cell): one cover texel under a canopy is speckled,
/// and read bare the layer flipped between full and sunk vertex to vertex, standing up in spikes.
const float CX_SNOWL_OPEN_SPAN = 1.2;

/// The share of the sky over <c>p</c> at height <c>z</c>, averaged over a 3x3 tent <c>r</c> metres wide. Reads the
/// soft snow field the ground's own snow reads, not the rain test: its hard compares and noise stood the edge in spikes.
float CxSnowOpenSoft(vec2 p, float z, float r)
{
    const vec3 up = vec3(0.0, 0.0, 1.0);
    float h = 0.5 * r, sum = 0.0;
    for (int j = -1; j <= 1; j++)
    for (int i = -1; i <= 1; i++)
        sum += float((2 - abs(i)) * (2 - abs(j))) * CxSnowOpen(vec3(p + vec2(i, j) * h, z), up, 1.0, uCoverEsmP.z > 0.5);
    return sum / 16.0;
}

void main()
{
    int quad = gl_VertexIndex / 6;
    int n = int(uSnowGrid.w + 0.5);
    ivec2 q = ivec2(quad % n, quad / n);
    ivec2 c = q + cxSnowCorner[gl_VertexIndex % 6];
    float cell = uSnowGrid.z;
    vec2 q0 = uSnowGrid.xy + vec2(q) * cell, q1 = q0 + cell;
    vec2 p = uSnowGrid.xy + vec2(c) * cell;
    // a ring leaves the next finer one's window to it
    if (uSnowHole.z > uSnowHole.x && all(greaterThanEqual(q0, uSnowHole.xy - 1e-3)) && all(lessThanEqual(q1, uSnowHole.zw + 1e-3)))
    {
        gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
        vWorld = vec3(0.0); vNrm = vec3(0.0, 0.0, 1.0); vDepth = 1.0; vPacked = 0.0; vSnow = 0.0; vBase = 0.0; vCarve = 0.0;
        return;
    }
    bool inner = uSnowRing.x > 0.5;
    vec2 g = CxSnowGroundAt(p);
    // the share of the sky over this point: under a roof or an awning nothing settles
    float span = max(cell, CX_SNOWL_OPEN_SPAN);
    float open = g.y > 0.0 ? CxSnowOpenSoft(p, g.x, span) : 0.0;
    vec4 s = CxSnowSurface(p, open, inner, cell * CX_SNOWL_CARVE_BLUR);
    float z = s.x;
    if (inner && s.y >= uSnowDepthP.w)
    {
        bool nextCarves = uSnowRing.z > 0.5;
        if (c.x == 0 || c.x == n) z = CxSnowCoarse(p, vec2(0.0, 1.0), open, nextCarves);
        else if (c.y == 0 || c.y == n) z = CxSnowCoarse(p, vec2(1.0, 0.0), open, nextCarves);
    }
    // the slope of the uncarved surface, a cell either side: the fragment adds the prints' own, which the grid saws
    float e = max(cell, 0.05);
    // each side's own shelter, so a drift thinning under a canopy lights as the slope it is
    float hx = CxSnowSurface(p + vec2(e, 0.0), CxSnowOpenSoft(p + vec2(e, 0.0), g.x, span), false, 0.0).x
             - CxSnowSurface(p - vec2(e, 0.0), CxSnowOpenSoft(p - vec2(e, 0.0), g.x, span), false, 0.0).x;
    float hy = CxSnowSurface(p + vec2(0.0, e), CxSnowOpenSoft(p + vec2(0.0, e), g.x, span), false, 0.0).x
             - CxSnowSurface(p - vec2(0.0, e), CxSnowOpenSoft(p - vec2(0.0, e), g.x, span), false, 0.0).x;
    vNrm = normalize(vec3(-hx, -hy, 2.0 * e));
    vWorld = vec3(p, z);
    gl_Position = uVP * vec4(vWorld, 1.0);
    vDepth = gl_Position.w;
    vPacked = s.z;
    vSnow = s.y;
    float base = CxSnowBase(g, open);
    vBase = base * smoothstep(0.0, uSnowDepthP.w, base);
    vCarve = inner ? 1.0 : 0.0;
}
