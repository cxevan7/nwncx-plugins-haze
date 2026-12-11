// Icicles: hung from the edges of what blocks the sky well above the ground -- eaves, bridges, ledges -- grown with the
// lying snow over minutes and drawn as clear, refracting ice through cx.pass v3 at after.transparent.
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using CX.PluginSdk;

namespace CX.Plugins.Snow;

/// <summary>One icicle as the site image holds it: <see cref="Icicles.Texels"/> RGBA32F texels.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct IcicleSite
{
    /// <summary>Where it hangs from, and its length as a share of the longest.</summary>
    public Vector3 Root;
    public float Length;
    /// <summary>Unit, toward the open sky; its own random seed; its thickness as a share of the usual.</summary>
    public Vector2 Out;
    public float Seed, Radius;
    /// <summary>How near water it hangs (0..1: clear and lumpy), how milky its ice is, the ground under it, and the
    /// half-width (m) of the glaze skin at its root (0 = none).</summary>
    public float Wet, Milky, GroundZ, Glaze;
}

/// <summary>A run of edge texels in one line: covered texels whose neighbour toward (Dx, Dy) is open sky.</summary>
internal struct EdgeRun
{
    public int X, Y, Dx, Dy, Length;
    /// <summary>Long and even enough to be an eave, a deck or a ledge; otherwise a ragged edge (a canopy).</summary>
    public bool Straight;
}

internal static unsafe class Icicles
{
    /// <summary>The site map's texels per metre: the ground map's, so an edge sits within 12 cm of the blocker's.</summary>
    internal const float TexelsPerM = Layer.GroundTexelsPerM;
    /// <summary>Least clearance (m) under a blocker for icicles to hang from it.</summary>
    internal const float MinClearM = 1.2f;
    /// <summary>A face (m) that runs down through an edge texel from this far under its top to this far over the ground
    /// beside it makes the edge a solid rim (a cliff, a rock, a pillar), not an overhang with air under it.</summary>
    internal const float WallGapM = 0.3f;
    /// <summary>Spacing (m) of the samples a steep face is marked by, under half a texel so a face leaves no gap.</summary>
    internal const float WallStepM = 0.1f;
    /// <summary>A face steeper than this (its normal's up share under it, 60 degrees) counts as a face a rim stands on.</summary>
    internal const float WallUpMax = 0.5f;
    /// <summary>Seconds after a build in which the growth takes the target outright.</summary>
    internal const float FreshSec = 60f;
    /// <summary>Most clearance (m): past it the "blocker" is a tower top nobody sees icicles on.</summary>
    internal const float MaxClearM = 25f;
    /// <summary>What may stand over open ground (m) and still leave it open: the drawn ground and its humps.</summary>
    internal const float OpenM = 0.6f;
    /// <summary>The most an edge's height may step between neighbours (m) and stay one run.</summary>
    internal const float StepM = 0.3f;
    /// <summary>A run at least this long (m) and this even (m of second difference) is straight.</summary>
    internal const float MinStraightM = 2f, MaxBumpM = 0.12f;
    /// <summary>Share of ragged runs that get any icicle, and their length share.</summary>
    internal const float RaggedKeep = 0.2f, RaggedLength = 0.3f;
    /// <summary>How far under the blocker's top the icicles hang from: its lip.</summary>
    internal const float LipM = 0.05f;
    /// <summary>Most icicles an area holds; the site image's columns (of <see cref="Texels"/> texels each).</summary>
    internal const int MaxIcicles = 16384, Columns = 32, Texels = 3;
    /// <summary>Vertices one icicle draws: 6 sides by 12 segments of quads, an 8-face drip bead (or ground mound), and
    /// two quads of glaze at its root.</summary>
    internal const int Vertices = 6 * 12 * 6 + 8 * 3 + 2 * 6;
    /// <summary>Draw bucket side (m), and the range (m) around the focus icicles draw out to.</summary>
    internal const float BucketM = 10f, RangeM = 70f;
    /// <summary>Seconds to grow from none to full under full snow, and to melt from full to none.</summary>
    internal const float GrowSec = 900f, MeltSec = 300f;
    /// <summary>Lying depth (m) that counts as full snow for the growth target.</summary>
    internal const float FullDepthM = 0.1f;
    /// <summary>Below this growth nothing draws.</summary>
    internal const float MinGrow = 0.02f;
    /// <summary>Water within this (m) boosts an icicle site fully; past the far distance not at all. Spray and damp air
    /// off open water feed the ice.</summary>
    internal const float WaterNearM = 3f, WaterFarM = 15f;
    /// <summary>How much longer a fully boosted icicle grows per unit of the water knob, and the longest share it reaches.</summary>
    internal const float WaterLonger = 0.5f, MaxShare = 1.5f;

    /// <summary>Distance (m) from each texel of CX's water surface map to the nearest water texel.</summary>
    internal sealed class WaterNear
    {
        public float[] Dist = [];
        public int Side;
        public float Ox, Oy, Tpm;

        /// <summary>The distance at a world point; infinity off the map.</summary>
        public float At(Vector2 p)
        {
            int x = (int)MathF.Floor((p.X - Ox) * Tpm), y = (int)MathF.Floor((p.Y - Oy) * Tpm);
            return (uint)x < (uint)Side && (uint)y < (uint)Side ? Dist[y * Side + x] : float.PositiveInfinity;
        }
    }

    private static readonly string[] Uniforms = ["uIcicleDraw", "uIcicleLook"];
    private const int UDraw = 0, ULook = 1;

    internal sealed class IcicleState
    {
        public CxPassService* Ps;
        public CxWeatherService* Wx;
        public CxSnowService* Sn;
        /// <summary>cx.water, whose surface map says where water lies; null on a CX without it.</summary>
        public CxWaterService* Wa;
        public int On = -1, Density = -1, MaxLen = -1, WaterBoost = -1, Pass = -1;
        /// <summary>The sites, sorted by bucket; their texels; and each bucket's first site (one past the last at the end).</summary>
        public IcicleSite[] Sites = [];
        public int Count, BucketsW, BucketsH;
        public int[] BucketStart = [];
        public float OriginX, OriginY;
        public long Gen;
        public uint Scene;
        /// <summary>What the sites were built from (ground and water serials, density, water boost), and what waits to settle.</summary>
        public BuildKey Built, Pending;
        public long PendingAt;
        public bool Fresh;
        /// <summary>Until when a fresh build keeps taking the snow's target outright: the server's depth lands a few
        /// seconds after the area does.</summary>
        public long FreshUntil;
        /// <summary>What each sorted site was hung from, for /icicles: the edge texel's top and the ground beside it, the
        /// steep face's span through the texel (+inf..-inf = none) and whether its run is an eave.</summary>
        public Vector4[] Probe = [];
        public bool[] ProbeStraight = [];
        /// <summary>How grown they are, 0..1, and how fast they drip (1 while melting).</summary>
        public float Grow, Melt;
        public long LastTicks, T0;
        /// <summary>The last build's books, for /snow.</summary>
        public int Straight, Ragged, Edges, ByWater;
        /// <summary>Why the last build found no ground, for /snow.</summary>
        public string Why = "";
    }

    /// <summary>The inputs a build depends on: a change in any rebuilds once it holds still.</summary>
    internal record struct BuildKey(long Ground, long Water, float Density, float Boost);

    private static readonly IcicleState _s = new();

    /// <summary>What a raster in progress writes into: the walkers' callbacks read it.</summary>
    private sealed class BuildState
    {
        public float[] Top = [], NegLow = [], High = [], WallLo = [], WallHi = [];
        public byte[] Unused = [];
        public int W, H;
        public float Ox, Oy, Cell;
    }

    private static readonly BuildState _b = new();

    /// <summary>Init only: the knobs, and the pass when this CX offers cx.pass v3; false when it does not.</summary>
    internal static bool Init(int self, CxPassService* ps, CxWeatherService* wx, CxSnowService* sn, CxWaterService* wa)
    {
        _s.Ps = ps; _s.Wx = wx; _s.Sn = sn; _s.Wa = wa;
        _s.Built = _s.Pending = new BuildKey(-1, -1, -1f, -1f);
        _s.On = Cx.Toggle("icicles", "Icicles", true,
            "Clear icicles hang from eaves, bridges and ledges while snow lies, growing over minutes and melting away after it.",
            CxAbi.TierAdvanced);
        _s.Density = Cx.Slider("icicledensity", "Icicles per metre of eave", 1f, 12f, 0.5f, 5f,
            "How many icicles hang along a metre of a long, straight edge; ragged edges such as tree canopies get only a few.",
            CxAbi.TierAdvanced);
        _s.MaxLen = Cx.Slider("iciclelength", "Longest icicle (cm)", 10f, 150f, 5f, 60f,
            "How long the longest icicles grow once snow has lain for a while.", CxAbi.TierAdvanced);
        _s.WaterBoost = Cx.Slider("iciclewater", "More icicles near water", 0f, 3f, 0.25f, 1f,
            "Near a river, lake or sea icicles hang thicker and grow longer: 1 doubles them within a few metres of the water, "
            + "fading out by 15 m. 0 treats water like any other ground.", CxAbi.TierAdvanced);
        if (ps->Version < 3) { Cx.Log("this CX's cx.pass is older than v3 -- no icicles"); return false; }
        _s.Pass = Declare(self, ps);
        if (_s.Pass < 0) Cx.Log($"cx.pass refused the icicles ({_s.Pass}) -- no icicles");
        _s.T0 = Stopwatch.GetTimestamp();
        return _s.Pass >= 0;
    }

    private static int Declare(int self, CxPassService* ps)
    {
        byte* name = Plugin.Utf8("icicles"), point = Plugin.Utf8(CxPassAbi.AfterTransparent);
        byte* vs = Plugin.Utf8(Glsl.Stage("icicle_vs.glsl")), fs = Plugin.Utf8(Glsl.Stage("icicle_fs.glsl")), sampler = Plugin.Utf8("uIcicleSites");
        byte** names = (byte**)NativeMemory.Alloc((nuint)(Uniforms.Length * sizeof(byte*)));
        for (int i = 0; i < Uniforms.Length; i++) names[i] = Plugin.Utf8(Uniforms[i]);
        var d = new CxPassDesc
        {
            Size = (uint)sizeof(CxPassDesc), Name = name, Point = point, Vs = vs, Fs = fs, Inputs = CxPassAbi.Lit | CxPassAbi.Scene,
            ImageSampler = sampler, Uniforms = names, UniformCount = Uniforms.Length, Record = &OnRecord, User = null,
        };
        return ps->Declare(self, &d);
    }

    private static int At(int x, int y, int w) => y * w + x;

    /// <summary>The growth target: the snow shown or the depth lying, whichever says more; none indoors.</summary>
    internal static float Target(float cover, float depthM, bool interior)
        => interior ? 0f : Math.Clamp(MathF.Max(cover, depthM / FullDepthM), 0f, 1f);

    /// <summary>Growth after <paramref name="dt"/> s toward <paramref name="target"/>: slow to grow, quicker to melt.</summary>
    internal static float Grow(float g, float target, float dt)
        => g < target ? MathF.Min(target, g + dt / GrowSec) : MathF.Max(target, g - dt / MeltSec);

    /// <summary>Is texel (x, y) an edge toward (dx, dy): a blocker over it well clear of the ground, open sky beside it?</summary>
    internal static bool IsEdge(float[] top, float[] low, float[] high, int w, int h, int x, int y, int dx, int dy,
                                float[]? wallLo = null, float[]? wallHi = null, bool[]? water = null)
    {
        int ox = x + dx, oy = y + dy;
        if ((uint)ox >= (uint)w || (uint)oy >= (uint)h) return false;
        int c = At(x, y, w), o = At(ox, oy, w);
        // a water surface's edge is a shore, not an eave: nothing hangs off it
        if (water != null && water[c]) return false;
        float tc = top[c], ho = high[o];
        if (float.IsNegativeInfinity(tc) || float.IsNegativeInfinity(ho)) return false;
        // a cliff top or a deck walked on is ground, not a blocker: something must stand clear over the lowest face
        if (!float.IsNegativeInfinity(low[c]) && tc - low[c] < MinClearM) return false;
        if (top[o] - ho > OpenM) return false;
        float clear = tc - ho;
        if (clear < MinClearM || clear > MaxClearM) return false;
        // a face running down under the edge: solid rock or a wall flush with it, with no air for a drip to fall through
        return wallLo == null || wallHi == null || !(wallLo[c] < tc - WallGapM && wallHi[c] > ho + WallGapM);
    }

    /// <summary>The height an edge texel's icicles hang from: its top, eased down by half a texel of the blocker's slope.</summary>
    internal static float EdgeZ(float[] top, int w, int h, int x, int y, int dx, int dy)
    {
        float z = top[At(x, y, w)];
        int ix = x - dx, iy = y - dy;
        if ((uint)ix < (uint)w && (uint)iy < (uint)h)
        {
            float inner = top[At(ix, iy, w)];
            if (inner > z && inner - z < 1f) z -= MathF.Min((inner - z) * 0.5f, 0.5f);
        }
        return z - LipM;
    }

    private static readonly (int Dx, int Dy)[] Sides = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    /// <summary>Every run of edge texels into <paramref name="runs"/>; returns the edge texels found.</summary>
    internal static int Scan(float[] top, float[] low, float[] high, int w, int h, List<EdgeRun> runs,
                             float[]? wallLo = null, float[]? wallHi = null, bool[]? water = null)
    {
        int edges = 0;
        foreach ((int dx, int dy) in Sides)
        {
            // a run lies across its open side: along y when the sky is to x, along x when it is to y
            bool alongY = dx != 0;
            int lines = alongY ? w : h, span = alongY ? h : w;
            for (int line = 0; line < lines; line++)
            {
                int start = -1;
                float prev = 0f;
                for (int k = 0; k <= span; k++)
                {
                    int x = alongY ? line : k, y = alongY ? k : line;
                    bool edge = k < span && IsEdge(top, low, high, w, h, x, y, dx, dy, wallLo, wallHi, water);
                    float z = edge ? EdgeZ(top, w, h, x, y, dx, dy) : 0f;
                    if (edge) edges++;
                    if (start >= 0 && (!edge || MathF.Abs(z - prev) > StepM))
                    {
                        Emit(top, w, h, alongY ? line : start, alongY ? start : line, dx, dy, k - start, runs);
                        start = -1;
                    }
                    if (edge && start < 0) start = k;
                    prev = z;
                }
            }
        }
        return edges;
    }

    private static void Emit(float[] top, int w, int h, int x, int y, int dx, int dy, int n, List<EdgeRun> runs)
    {
        int ax = dy != 0 ? 1 : 0, ay = dx != 0 ? 1 : 0;
        float bump = 0f;
        for (int i = 1; i + 1 < n; i++)
        {
            float a = EdgeZ(top, w, h, x + (i - 1) * ax, y + (i - 1) * ay, dx, dy), b = EdgeZ(top, w, h, x + i * ax, y + i * ay, dx, dy);
            float c = EdgeZ(top, w, h, x + (i + 1) * ax, y + (i + 1) * ay, dx, dy);
            bump = MathF.Max(bump, MathF.Abs(a - 2f * b + c));
        }
        bool straight = n / TexelsPerM >= MinStraightM && bump <= MaxBumpM;
        runs.Add(new EdgeRun { X = x, Y = y, Dx = dx, Dy = dy, Length = n, Straight = straight });
    }

    /// <summary>A hash of three integers, 0..1.</summary>
    internal static float Hash(int a, int b, int c)
    {
        uint x = (uint)a * 0x8da6b343u ^ (uint)b * 0xd8163841u ^ (uint)c * 0xcb1ab31fu;   // not-an-offset: hash primes
        x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16;   // not-an-offset: hash mixers
        return (x & 0xffffff) / 16777216f;   // not-an-offset: 24-bit mantissa
    }

    /// <summary>The icicles along each run into <paramref name="sites"/>: straight runs in clusters of mixed lengths at
    /// <paramref name="perM"/> a metre, a few ragged ones a single short icicle; near <paramref name="water"/> denser and
    /// longer by <paramref name="boost"/>, clear and lumpy there, milky away from it. <paramref name="ground"/> (the highest
    /// walkmesh face per texel) is what a long one may reach down to. Returns the sites written.</summary>
    internal static int Place(List<EdgeRun> runs, float[] top, int w, int h, float ox, float oy, float perM, IcicleSite[] sites,
                              WaterNear? water = null, float boost = 0f, float[]? ground = null)
    {
        // eaves first and longest first, so a full area keeps them
        runs.Sort((a, b) => a.Straight != b.Straight ? (a.Straight ? -1 : 1) : b.Length.CompareTo(a.Length));
        var m = new Maps(top, ground, w, h);
        int n = 0;
        foreach (EdgeRun r in runs)
        {
            int ax = r.Dy != 0 ? 1 : 0, ay = r.Dx != 0 ? 1 : 0;
            float len = r.Length / TexelsPerM;
            // the first edge texel's boundary with the open side, in world space
            var start = new Vector2(ox + (r.X + 0.5f + r.Dx * 0.5f) / TexelsPerM - ax * 0.5f / TexelsPerM,
                                    oy + (r.Y + 0.5f + r.Dy * 0.5f) / TexelsPerM - ay * 0.5f / TexelsPerM);
            var along = new Vector2(ax, ay);
            int key = r.X * 7919 + r.Y * 104729 + (r.Dx + 2) * 31 + r.Dy;
            if (!r.Straight)
            {
                float s0 = len * (0.3f + 0.4f * Hash(key, 2, 0));
                float wb = boost * WaterWeight(water, start + along * s0);
                if (Hash(key, 1, 0) >= RaggedKeep * (1f + wb) || n == sites.Length) continue;
                float rl = RaggedLength * (0.5f + 0.5f * Hash(key, 3, 0)) * (1f + WaterLonger * wb);
                n = Emit(m, r, start, s0, rl, boost > 0f ? WaterWeight(water, start + along * s0) : 0f, 0f, key, 0, sites, n);
                continue;
            }
            float wave = 1.2f + 2f * Hash(key, 4, 0), phase = 6.2831853f * Hash(key, 5, 0);
            // candidates at the most a full boost asks; each kept by its own water weight
            float most = perM * (1f + boost);
            int count = (int)(len * most);
            for (int k = 0; k < count && n < sites.Length; k++)
            {
                float s = (k + 0.5f + (Hash(key, k, 6) - 0.5f) * 0.7f) / most;
                if (s < 0.02f || s > len - 0.02f) continue;
                float wet = WaterWeight(water, start + along * s), wb = boost * wet;
                if (Hash(key, k, 11) * (1f + boost) > 1f + wb) continue;
                // the envelope gathers them into clusters, long in the middle, with gaps between
                float e = 0.5f + 0.5f * MathF.Sin(6.2831853f * s / wave + phase);
                if (Hash(key, k, 7) > 0.25f + 0.75f * e) continue;
                float share = (0.2f + 0.8f * e) * (0.35f + 0.65f * MathF.Pow(Hash(key, k, 8), 0.7f)) * (1f + WaterLonger * MathF.Min(wb, 1f));
                // nubs among them: a few barely started
                if (Hash(key, k, 12) < NubShare) share *= 0.15f;
                // the glaze reaches half way to the next icicle, a little more so neighbours' skins meet
                float glaze = Math.Clamp(0.65f / (perM * (1f + wb)), 0.05f, 0.4f);
                n = Emit(m, r, start, s, share, boost > 0f ? wet : 0f, glaze, key, k, sites, n);
            }
        }
        return n;
    }

    /// <summary>Share of eave icicles that are nubs, and of all that grow a twin fused beside them.</summary>
    internal const float NubShare = 0.15f, TwinShare = 0.12f;
    /// <summary>Clearance (m) under which an edge away from water is a low ledge or wall top: seep ice, milky.</summary>
    internal const float LedgeM = 3f;

    /// <summary>The maps a placement reads.</summary>
    private readonly record struct Maps(float[] Top, float[]? Ground, int W, int H);

    /// <summary>One site at <paramref name="s"/> m along <paramref name="r"/>, and now and then a twin fused beside it.</summary>
    private static int Emit(in Maps m, EdgeRun r, Vector2 start, float s, float share, float wet, float glaze, int key, int k,
                            IcicleSite[] sites, int n)
    {
        if (n == sites.Length) return n;
        var along = new Vector2(r.Dy != 0 ? 1 : 0, r.Dx != 0 ? 1 : 0);
        sites[n++] = Site(m, r, start + along * s, s, share, wet, glaze, key, k);
        if (Hash(key, k, 13) >= TwinShare || n == sites.Length || share < 0.1f) return n;
        float off = 0.035f + 0.025f * Hash(key, k, 14);
        IcicleSite twin = Site(m, r, start + along * (s + off), s, share * (0.6f + 0.3f * Hash(key, k, 15)), wet, 0f, key, k + 50000);
        sites[n++] = twin;
        return n;
    }

    private static IcicleSite Site(in Maps m, EdgeRun r, Vector2 p, float s, float share, float wet, float glaze, int key, int k)
    {
        var along = new Vector2(r.Dy != 0 ? 1 : 0, r.Dx != 0 ? 1 : 0);
        int i = Math.Clamp((int)(s * TexelsPerM), 0, r.Length - 1);
        int x = r.X + (int)along.X * i, y = r.Y + (int)along.Y * i;
        float z = EdgeZ(m.Top, m.W, m.H, x, y, r.Dx, r.Dy);
        int gx = x + r.Dx, gy = y + r.Dy;
        float floor = m.Ground != null && (uint)gx < (uint)m.W && (uint)gy < (uint)m.H ? m.Ground[At(gx, gy, m.W)] : float.NegativeInfinity;
        if (float.IsNegativeInfinity(floor)) floor = z - MaxClearM;
        // spray-fed ice by water is clear; seep ice off low ledges and walls is milky with trapped air
        float milky = (1f - wet) * (z - floor < LedgeM ? 0.85f : 0.45f) * (0.8f + 0.4f * Hash(key, k, 16));
        float radius = (0.55f + 1.05f * MathF.Pow(Hash(key, k, 10), 1.5f)) * (1f + 0.4f * milky);
        return new IcicleSite
        {
            Root = new Vector3(p, z), Length = Math.Clamp(share, 0.05f, MaxShare), Out = new Vector2(r.Dx, r.Dy), Seed = Hash(key, k, 9),
            Radius = radius, Wet = wet, Milky = Math.Clamp(milky, 0f, 1f), GroundZ = floor, Glaze = glaze,
        };
    }

    /// <summary>Each texel the water map puts within <see cref="WaterEdgeM"/> of water: a water plane's top, never a
    /// blocker. Null with no water map.</summary>
    internal static bool[]? WaterMask(WaterNear? water, int w, int h, float ox, float oy)
    {
        if (water == null) return null;
        var m = new bool[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            m[At(x, y, w)] = water.At(new Vector2(ox + (x + 0.5f) / TexelsPerM, oy + (y + 0.5f) / TexelsPerM)) <= WaterEdgeM;
        return m;
    }

    /// <summary>Within this (m) of the water map's water a drawn top is taken for the water's own surface.</summary>
    internal const float WaterEdgeM = 0.5f;

    /// <summary>How near water a point is, 1 within <see cref="WaterNearM"/> fading to 0 at <see cref="WaterFarM"/>.</summary>
    internal static float WaterWeight(WaterNear? water, Vector2 p)
    {
        if (water == null) return 0f;
        float t = Math.Clamp((water.At(p) - WaterNearM) / (WaterFarM - WaterNearM), 0f, 1f);
        return 1f - t * t * (3f - 2f * t);
    }

    /// <summary>Each texel's distance (m) to the nearest one holding water (<paramref name="key"/> not 0), by a two-pass
    /// chamfer (3-4 weights, within 6% of true); infinity everywhere when there is none.</summary>
    internal static float[] WaterDistance(byte[] key, int side, float tpm)
    {
        var d = new float[side * side];
        for (int i = 0; i < d.Length; i++) d[i] = key[i] != 0 ? 0f : float.PositiveInfinity;
        float a = 1f / tpm, b = 1.41421356f / tpm;
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            float v = d[At(x, y, side)];
            if (x > 0) v = MathF.Min(v, d[At(x - 1, y, side)] + a);
            if (y > 0)
            {
                v = MathF.Min(v, d[At(x, y - 1, side)] + a);
                if (x > 0) v = MathF.Min(v, d[At(x - 1, y - 1, side)] + b);
                if (x + 1 < side) v = MathF.Min(v, d[At(x + 1, y - 1, side)] + b);
            }
            d[At(x, y, side)] = v;
        }
        for (int y = side - 1; y >= 0; y--)
        for (int x = side - 1; x >= 0; x--)
        {
            float v = d[At(x, y, side)];
            if (x + 1 < side) v = MathF.Min(v, d[At(x + 1, y, side)] + a);
            if (y + 1 < side)
            {
                v = MathF.Min(v, d[At(x, y + 1, side)] + a);
                if (x + 1 < side) v = MathF.Min(v, d[At(x + 1, y + 1, side)] + b);
                if (x > 0) v = MathF.Min(v, d[At(x - 1, y + 1, side)] + b);
            }
            d[At(x, y, side)] = v;
        }
        return d;
    }

    /// <summary>CX's water surface map as distances to water; null on a CX without one, or no water in the area.</summary>
    private static WaterNear? Water(CxWaterService* wa)
    {
        if (wa == null || wa->Version < 2 || wa->SurfaceCover == null) return null;
        float* o = stackalloc float[3];
        int side = wa->SurfaceCover(null, null, 0, o);
        if (side <= 0) return null;
        var z = new float[side * side];
        var key = new byte[side * side];
        fixed (float* pz = z) fixed (byte* pk = key) side = wa->SurfaceCover(pz, pk, z.Length, o);
        if (side <= 0 || o[2] <= 0f) return null;
        bool any = false;
        for (int i = 0; i < key.Length; i++)
        {
            // a texel with no surface height holds no water, whatever its key
            if (float.IsNaN(z[i])) key[i] = 0;
            any |= key[i] != 0;
        }
        return any ? new WaterNear { Dist = WaterDistance(key, side, o[2]), Side = side, Ox = o[0], Oy = o[1], Tpm = o[2] } : null;
    }

    /// <summary>Sorts <paramref name="sites"/> by draw bucket and fills each bucket's first index.</summary>
    internal static void Bucket(IcicleSite[] sites, int n, float ox, float oy, int bw, int bh, int[] start)
    {
        int Of(in IcicleSite t) => At(Math.Clamp((int)((t.Root.X - ox) / BucketM), 0, bw - 1), Math.Clamp((int)((t.Root.Y - oy) / BucketM), 0, bh - 1), bw);
        Array.Sort(sites, 0, n, Comparer<IcicleSite>.Create((a, b) => Of(a).CompareTo(Of(b))));
        Array.Clear(start);
        for (int i = 0; i < n; i++) start[Of(sites[i]) + 1]++;
        for (int i = 1; i < start.Length; i++) start[i] += start[i - 1];
    }

    /// <summary>Once a frame: rebuild the sites when the walkmesh or the density changed and then held still. Cold except
    /// on the frame it builds.</summary>
    private static void Tick(IcicleState s)
    {
        long water = s.Wa == null || s.Wa->Version < 2 || s.Wa->SurfaceSerial == null ? -1 : s.Wa->SurfaceSerial();
        var key = new BuildKey(s.Sn->GroundSerial(), water, Cx.GetFloat(s.Density), Cx.GetFloat(s.WaterBoost));
        if (key == s.Built) return;
        long now = Stopwatch.GetTimestamp();
        if (key != s.Pending) { s.Pending = key; s.PendingAt = now; return; }
        if ((now - s.PendingAt) / (double)Stopwatch.Frequency < Layer.SettleSeconds) return;
        s.Built = key;
        Build(s, key.Density, key.Boost);
    }

    /// <summary>Raster the area's walkmesh (its lowest and highest face) and its drawn tiles (their top), find the edges
    /// and place the icicles.</summary>
    private static void Build(IcicleState s, float density, float boost)
    {
        long t0 = Stopwatch.GetTimestamp();
        CxSnowService* sn = s.Sn;
        s.Scene = sn->GroundScene();
        s.Count = s.Straight = s.Ragged = s.Edges = s.ByWater = 0;
        s.Fresh = true;
        s.Gen++;
        if (Layer.AreaCells(sn, out int cx0, out int cy0, out int cx1, out int cy1, out s.Why) == null) return;
        float cell = sn->GroundCell();
        int w = (int)((cx1 - cx0 + 1) * cell * TexelsPerM), h = (int)((cy1 - cy0 + 1) * cell * TexelsPerM);
        BuildState b = _b;
        b.W = w; b.H = h; b.Ox = cx0 * cell; b.Oy = cy0 * cell; b.Cell = cell;
        b.Top = new float[w * h]; b.NegLow = new float[w * h]; b.High = new float[w * h]; b.Unused = new byte[w * h];
        b.WallLo = new float[w * h]; b.WallHi = new float[w * h];
        Array.Fill(b.WallLo, float.PositiveInfinity);
        Array.Fill(b.WallHi, float.NegativeInfinity);
        Array.Fill(b.Top, float.NegativeInfinity);
        Array.Fill(b.NegLow, float.NegativeInfinity);
        Array.Fill(b.High, float.NegativeInfinity);
        sn->WalkFaces(null, &OnWalkFace);
        sn->TileTris(null, &OnTileTri);
        var low = b.NegLow;
        for (int i = 0; i < low.Length; i++) low[i] = -low[i];
        var runs = new List<EdgeRun>();
        WaterNear? near = Water(s.Wa);
        s.Edges = Scan(b.Top, low, b.High, w, h, runs, b.WallLo, b.WallHi, WaterMask(near, w, h, b.Ox, b.Oy));
        s.Straight = s.Ragged = 0;
        foreach (EdgeRun r in runs) { if (r.Straight) s.Straight++; else s.Ragged++; }
        var sites = new IcicleSite[MaxIcicles];
        WaterNear? water = boost > 0f ? near : null;
        int count = Place(runs, b.Top, w, h, b.Ox, b.Oy, density, sites, water, boost, b.High);
        s.ByWater = 0;
        for (int i = 0; i < count; i++) if (WaterWeight(water, new Vector2(sites[i].Root.X, sites[i].Root.Y)) > 0f) s.ByWater++;
        s.BucketsW = Math.Max(1, (int)MathF.Ceiling(w / TexelsPerM / BucketM));
        s.BucketsH = Math.Max(1, (int)MathF.Ceiling(h / TexelsPerM / BucketM));
        s.BucketStart = new int[s.BucketsW * s.BucketsH + 1];
        s.OriginX = b.Ox; s.OriginY = b.Oy;
        Bucket(sites, count, b.Ox, b.Oy, s.BucketsW, s.BucketsH, s.BucketStart);
        s.Probe = new Vector4[count];
        s.ProbeStraight = new bool[count];
        for (int i = 0; i < count; i++)
        {
            IcicleSite t = sites[i];
            // the edge texel sits half a texel in from the root, against its open side
            int tx = (int)MathF.Floor((t.Root.X - t.Out.X * 0.5f / TexelsPerM - b.Ox) * TexelsPerM);
            int ty = (int)MathF.Floor((t.Root.Y - t.Out.Y * 0.5f / TexelsPerM - b.Oy) * TexelsPerM);
            int ox = tx + (int)t.Out.X, oy = ty + (int)t.Out.Y;
            bool inC = (uint)tx < (uint)w && (uint)ty < (uint)h, inO = (uint)ox < (uint)w && (uint)oy < (uint)h;
            s.Probe[i] = new Vector4(inC ? b.Top[At(tx, ty, w)] : float.NaN, inO ? b.High[At(ox, oy, w)] : float.NaN,
                                     inC ? b.WallLo[At(tx, ty, w)] : float.NaN, inC ? b.WallHi[At(tx, ty, w)] : float.NaN);
            s.ProbeStraight[i] = t.Glaze > 0f;
        }
        // the image holds whole rows of Columns sites
        int rows = Math.Max(1, (count + Columns - 1) / Columns);
        s.Sites = new IcicleSite[rows * Columns];
        Array.Copy(sites, s.Sites, count);
        s.Count = count;
        b.Top = b.NegLow = b.High = b.WallLo = b.WallHi = []; b.Unused = [];
        Cx.Log($"icicles: {count} along {s.Straight} straight and {s.Ragged} ragged edge run(s) ({s.Edges} edge texels, {s.ByWater} near water) over a {w}x{h} map "
             + $"in {(Stopwatch.GetTimestamp() - t0) * 1000 / Stopwatch.Frequency} ms");
    }

    /// <summary>One walkmesh face, clipped to its own cell: its highest and (negated) lowest height per texel.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnWalkFace(void* user, CxSnowTri* t)
    {
        BuildState b = _b;
        Span<Vector3> tri = stackalloc Vector3[3];
        tri[0] = new Vector3(t->Ax, t->Ay, t->Az); tri[1] = new Vector3(t->Bx, t->By, t->Bz); tri[2] = new Vector3(t->Cx, t->Cy, t->Cz);
        var cell = new Vector4(t->CellX * b.Cell, t->CellY * b.Cell, (t->CellX + 1) * b.Cell, (t->CellY + 1) * b.Cell);
        Layer.Raster(b.High, b.Unused, b.W, b.H, b.Ox, b.Oy, TexelsPerM, tri, false, cell);
        for (int i = 0; i < 3; i++) tri[i].Z = -tri[i].Z;
        Layer.Raster(b.NegLow, b.Unused, b.W, b.H, b.Ox, b.Oy, TexelsPerM, tri, false, cell);
    }

    /// <summary>One drawn tile triangle that is not a wall: the top of what stands over each texel.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnTileTri(void* user, CxSnowTri* t)
    {
        BuildState b = _b;
        Span<Vector3> tri = stackalloc Vector3[3];
        tri[0] = new Vector3(t->Ax, t->Ay, t->Az); tri[1] = new Vector3(t->Bx, t->By, t->Bz); tri[2] = new Vector3(t->Cx, t->Cy, t->Cz);
        Vector3 nrm = Vector3.Cross(tri[1] - tri[0], tri[2] - tri[0]);
        float len = nrm.Length();
        if (len < 1e-8f) return;
        // a cliff's 60-80 degree face is a face its rim stands on, though the top raster still takes it
        if (MathF.Abs(nrm.Z) < WallUpMax * len) MarkWall(b.WallLo, b.WallHi, b.W, b.H, b.Ox, b.Oy, tri[0], tri[1], tri[2]);
        if (MathF.Abs(nrm.Z) < 0.2f * len) return;
        var all = new Vector4(b.Ox, b.Oy, b.Ox + b.W / TexelsPerM, b.Oy + b.H / TexelsPerM);
        Layer.Raster(b.Top, b.Unused, b.W, b.H, b.Ox, b.Oy, TexelsPerM, tri, false, all);
    }

    /// <summary>Mark steep face a-b-c into each texel it passes through, as the lowest and highest height it reaches
    /// there: samples a <see cref="WallStepM"/> apart over the triangle.</summary>
    internal static void MarkWall(float[] lo, float[] hi, int w, int h, float ox, float oy, Vector3 a, Vector3 b, Vector3 c)
    {
        int n = Math.Clamp((int)MathF.Ceiling(MathF.Max(Vector3.Distance(a, b), MathF.Max(Vector3.Distance(b, c), Vector3.Distance(c, a))) / WallStepM), 1, 4096);
        for (int i = 0; i <= n; i++)
        for (int j = 0; i + j <= n; j++)
        {
            float u = i / (float)n, v = j / (float)n;
            Vector3 p = a + (b - a) * u + (c - a) * v;
            int tx = (int)MathF.Floor((p.X - ox) * TexelsPerM), ty = (int)MathF.Floor((p.Y - oy) * TexelsPerM);
            if ((uint)tx >= (uint)w || (uint)ty >= (uint)h) continue;
            int at = At(tx, ty, w);
            lo[at] = MathF.Min(lo[at], p.Z);
            hi[at] = MathF.Max(hi[at], p.Z);
        }
    }

    /// <summary>cx.pass record at after.transparent: grow or melt, then draw the buckets in range of the focus, a row of
    /// buckets a draw. Render thread; allocates only on the frame the sites are rebuilt.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnRecord(void* user, CxPassRec* rec)
    {
        IcicleState s = _s;
        long now = Stopwatch.GetTimestamp();
        float dt = s.LastTicks == 0 ? 0f : Math.Clamp((now - s.LastTicks) / (float)Stopwatch.Frequency, 0f, 0.25f);
        s.LastTicks = now;
        if (!Cx.GetBool(s.On)) return;
        Tick(s);
        CxWeatherState w;
        s.Wx->State(&w);
        bool interior = (w.Flags & CxWeatherAbi.Interior) != 0;
        float target = Target(w.Snow, s.Sn->Depth(), interior);
        // an area entered with snow lying has its icicles already
        if (s.Fresh) { s.Fresh = false; s.FreshUntil = now + (long)(FreshSec * Stopwatch.Frequency); s.Grow = 0f; }
        if (now < s.FreshUntil) s.Grow = MathF.Max(s.Grow, target);
        float before = s.Grow;
        s.Grow = Grow(s.Grow, target, dt);
        s.Melt = Math.Clamp(s.Melt + (s.Grow < before ? dt : -dt) * 0.1f, 0f, 1f);
        if (interior || s.Grow < MinGrow || s.Count == 0 || s.Scene != s.Sn->GroundScene()) return;
        CxPassService* ps = s.Ps;
        fixed (IcicleSite* t = s.Sites) ps->Image(s.Pass, Columns * Texels, s.Sites.Length / Columns, CxPassAbi.Rgba32F, t, s.Gen);
        float maxLen = Cx.GetFloat(s.MaxLen) / 100f;
        float time = (float)((now - s.T0) / (double)Stopwatch.Frequency % 3600.0);
        ps->Set(rec, ULook, s.Melt, Columns, time, 0f);
        Vector2 focus;
        s.Sn->Focus((float*)&focus);
        int r = (int)MathF.Ceiling(RangeM / BucketM);
        int fx = (int)MathF.Floor((focus.X - s.OriginX) / BucketM), fy = (int)MathF.Floor((focus.Y - s.OriginY) / BucketM);
        int x0 = Math.Max(fx - r, 0), x1 = Math.Min(fx + r, s.BucketsW - 1);
        int y0 = Math.Max(fy - r, 0), y1 = Math.Min(fy + r, s.BucketsH - 1);
        if (x0 > x1 || y0 > y1) return;
        for (int y = y0; y <= y1; y++)
        {
            int first = s.BucketStart[At(x0, y, s.BucketsW)], end = s.BucketStart[At(x1, y, s.BucketsW) + 1];
            if (end <= first) continue;
            ps->Set(rec, UDraw, first, s.Grow, maxLen, RangeM);
            if (ps->Draw(rec, (end - first) * Vertices) < 0) return;
        }
    }

    /// <summary>/icicles: the icicles nearest the focus and what each hangs from.</summary>
    internal static string Nearest(int most)
    {
        IcicleState s = _s;
        if (s.Count == 0) return Stats();
        Vector2 f;
        s.Sn->Focus((float*)&f);
        var order = new List<(float D, int I)>(s.Count);
        for (int i = 0; i < s.Count; i++) order.Add((Vector2.Distance(f, new Vector2(s.Sites[i].Root.X, s.Sites[i].Root.Y)), i));
        order.Sort((a, b) => a.D.CompareTo(b.D));
        var sb = new StringBuilder($"icicles near ({f.X:F1}, {f.Y:F1}), grown {s.Grow * 100f:F0}%:");
        for (int k = 0; k < Math.Min(most, order.Count); k++)
        {
            (float d, int i) = order[k];
            IcicleSite t = s.Sites[i];
            Vector4 p = i < s.Probe.Length ? s.Probe[i] : new Vector4(float.NaN);
            string face = float.IsPositiveInfinity(p.Z) ? "no face" : $"face {p.Z:F2}..{p.W:F2}";
            sb.Append($" | {d:F1} m at ({t.Root.X:F2}, {t.Root.Y:F2}, {t.Root.Z:F2}) out ({t.Out.X:F0},{t.Out.Y:F0}), {(s.ProbeStraight[i] ? "eave" : "ragged")}, "
                      + $"top {p.X:F2} over ground {p.Y:F2}, {face}, wet {t.Wet:F2}, milky {t.Milky:F2}");
        }
        return sb.ToString();
    }

    /// <summary>/snow's icicle line.</summary>
    internal static string Stats()
    {
        IcicleState s = _s;
        if (s.Pass < 0) return "icicles: not on this CX (cx.pass before v3)";
        if (!Cx.GetBool(s.On)) return "icicles off";
        if (s.Built == default) return "icicles: not built yet (waiting for the walkmesh to hold still)";
        if (s.Count == 0 && s.Straight + s.Ragged == 0 && s.Why.Length > 0) return $"icicles: none -- {s.Why}";
        var sb = new StringBuilder($"icicles: {s.Count} along {s.Straight} straight and {s.Ragged} ragged edge run(s), grown {s.Grow * 100f:F0}%");
        if (s.Melt > 0.01f) sb.Append($", dripping {s.Melt * 100f:F0}%");
        return sb.ToString();
    }
}
