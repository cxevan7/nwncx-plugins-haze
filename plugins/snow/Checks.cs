// /snowcheck: the layer's pure logic, as its self-check ran inside CX. Oracles: heights, shares and rects written out by hand.
using System.Diagnostics;
using System.Numerics;

namespace CX.Plugins.Snow;

internal static unsafe partial class Checks
{
    private const int Side = 40;
    /// <summary>The footprint field's texels per metre in CX (1024 over 12.8 m): the furrow check's grid.</summary>
    private const float TrackTpm = 1024f / 12.8f;

    private sealed class CheckState
    {
        public readonly List<string> Failed = [];
        public int Passed;
        public readonly Dictionary<(int, int), float> Pressed = [];
    }

    private static readonly CheckState _c = new();

    private static void Expect(bool ok, string what)
    {
        if (ok) _c.Passed++;
        else _c.Failed.Add(what);
    }

    private static int Texel(int x, int y, int w = Side) => y * w + x;

    /// <summary>Runs every check on state of its own (the live layer is untouched); the reply line.</summary>
    internal static string Run()
    {
        _c.Failed.Clear();
        _c.Passed = 0;
        RasterAndSettle();
        Rings();
        Fill();
        Furrow();
        Stages();
        Drowned();
        Coats();
        IcicleEdges();
        IcicleGrowth();
        IcicleWater();
        return _c.Failed.Count == 0 ? $"snowcheck: passed ({_c.Passed} checks)"
            : $"snowcheck: FAILED {_c.Failed.Count} of {_c.Passed + _c.Failed.Count}: {string.Join("; ", _c.Failed)}";
    }

    /// <summary>The raster takes a face's plane where it is highest and keeps to its cell; the settle fills empty texels
    /// and thins the depth toward ground snow does not lie on; the lift follows a hump and ignores a wall top.</summary>
    private static void RasterAndSettle()
    {
        const int W = Side, Hh = Side;
        var height = new float[W * Hh];
        var snow = new byte[W * Hh];
        Array.Fill(height, float.NegativeInfinity);
        var cell = new Vector4(0f, 0f, 10f, 10f);
        // a ramp from z 0 at x 0 to z 1 at x 10, snow on it
        Layer.Raster(height, snow, W, Hh, 0f, 0f, 4f, [new(0f, 0f, 0f), new(10f, 0f, 1f), new(10f, 10f, 1f)], true, cell);
        Layer.Raster(height, snow, W, Hh, 0f, 0f, 4f, [new(0f, 0f, 0f), new(10f, 10f, 1f), new(0f, 10f, 0f)], true, cell);
        int mid = 20 * W + 20;
        Expect(MathF.Abs(height[mid] - (20.5f / 4f) / 10f) < 1e-4f && snow[mid] == 1, $"a texel takes its face's plane ({height[mid]:F4})");
        // a stone slab 0.5 m above the left half, no snow
        Layer.Raster(height, snow, W, Hh, 0f, 0f, 4f, [new(0f, 0f, 0.5f), new(5f, 0f, 0.5f), new(5f, 10f, 0.5f)], false, cell);
        int under = 2 * W + 18;
        Expect(MathF.Abs(height[under] - 0.5f) < 1e-4f && snow[under] == 0, "a higher face takes the texel, and its no-snow with it");
        // a face reaching past its cell paints none of the next one
        Layer.Raster(height, snow, W, Hh, 0f, 0f, 4f, [new(0f, 0f, 9f), new(10f, 0f, 9f), new(0f, 10f, 9f)], true, new Vector4(0f, 0f, 2f, 2f));
        Expect(height[Texel(12, 3)] < 9f && height[Texel(3, 3)] == 9f, "a face is clipped to its walkmesh cell");
        var pairs = new GroundTexel[W * Hh];
        var hole = new float[W * Hh];
        var none = new byte[W * Hh];
        Array.Fill(hole, float.NegativeInfinity);
        hole[0] = 2f;
        Layer.Settle(hole, none, W, Hh, 3f, pairs);
        Expect(pairs[Texel(5, 5)].Z == 2f, "an empty texel takes a neighbour's height, never minus infinity");
        var flat = new float[W * Hh];
        var lies = new byte[W * Hh];
        Array.Fill(lies, (byte)1);
        lies[Texel(20, 20)] = 0;
        Layer.Settle(flat, lies, W, Hh, 3f, pairs);
        float at0 = pairs[Texel(20, 20)].Share, at1 = pairs[Texel(21, 20)].Share, at2 = pairs[Texel(22, 20)].Share, far = pairs[Texel(30, 20)].Share;
        Expect(at0 == 0f && at1 > 0f && at1 < at2 && at2 < 1f && far == 1f,
            $"the depth thins toward ground snow does not lie on ({at0:F2} {at1:F2} {at2:F2} {far:F2})");
        const int LW = 9;
        var walk = new float[LW * LW];
        var shown = new float[LW * LW];
        Array.Fill(walk, 1f);
        Array.Fill(shown, 0.5f);
        int hump = Texel(4, 4, LW);
        shown[hump] = 1.3f;                                // one hump a little over the walkmesh
        shown[0] = 1f + Layer.TileRiseM + 0.1f;            // a wall top, far over it
        Layer.Lift(walk, shown, LW, LW);
        float crest = walk[hump], beside = walk[Texel(5, 4, LW)], away = walk[Texel(8, 4, LW)];
        Expect(crest > 1.15f && beside > 1f && beside < crest && away == 1f && walk[0] == 1f,
            $"a hump lifts the snow and its slope fades out over texels, not in one step; a wall top lifts nothing ({crest:F3} {beside:F3} {away:F3})");
        Expect((Layer.SnowSurfaces & (1UL << 19)) != 0 && (Layer.SnowSurfaces & (1UL << 3)) != 0 && (Layer.SnowSurfaces & (1UL << 1)) != 0
               && (Layer.SnowSurfaces & (1UL << 6)) == 0 && (Layer.SnowSurfaces & (1UL << 17)) == 0 && (Layer.SnowSurfaces & (1UL << 7)) == 0,
            "snow lies on snow, grass and dirt, never on water, deep water or nonwalkable ground");
    }

    /// <summary>Each ring leaves out the finer one as whole quads of its own, inside its own side.</summary>
    private static void Rings()
    {
        var at = new Vector2(103.3f, 51.7f);
        for (int k = 1; k < Layer.Rings; k++)
        {
            (Vector4 fine, _) = Layer.Ring(at, k - 1);
            (Vector4 g, Vector4 h) = Layer.Ring(at, k);
            float c = Layer.CellOf(k);
            Expect(fine.X == h.X && fine.Y == h.Y && MathF.Abs(h.Z - h.X - Layer.CellsOf(k - 1) * Layer.CellOf(k - 1)) < 1e-4f
                   && MathF.Abs((h.X - g.X) / c - MathF.Round((h.X - g.X) / c)) < 1e-3f
                   && MathF.Abs((h.Z - h.X) / c - MathF.Round((h.Z - h.X) / c)) < 1e-3f
                   && h.X > g.X && h.Z < g.X + Layer.CellsOf(k) * c,
                $"ring {k} leaves out ring {k - 1} as whole quads of its own, inside its own side");
        }
    }

    /// <summary>The layer builds over minutes, arrives settled, melts, and follows the server's depth: at once near an
    /// arrival, over seconds after it, never past it.</summary>
    private static void Fill()
    {
        var f = new Layer.FillState();
        Layer.Accumulate(f, 60f, true, 1f, 1f / 900f, false, 1200f);
        Expect(f.Fill > 0f && f.Fill < 0.25f, $"a minute of snowfall builds a fraction of the depth, not all of it ({f.Fill:F3})");
        Layer.Accumulate(f, 0.1f, true, 1f, 1f / 900f, true, 1200f);
        Expect(f.Fill == 1f, "snow already falling at the area edge arrives at full depth");
        Layer.Accumulate(f, 1000f, false, 0f, 1f / 900f, false, 1200f);
        Expect(f.Fill == 0f, "the layer melts away once the snow stops");
        long t0 = Stopwatch.GetTimestamp();
        f.SnapTicks = t0;
        Layer.FollowServer(f, 0.1f, 12f, t0);
        Expect(MathF.Abs(f.ServerM - 0.12f) < 1e-6f, "the server's depth is there at once when the player enters");
        Layer.FollowServer(f, 0.1f, 0f, t0 + (long)(Stopwatch.Frequency * (Layer.ServerSnapSec - 10f)));
        Expect(f.ServerM == 0f, "a server depth that lands after the load still snaps: the last area's snow does not linger");
        Layer.FollowServer(f, 0.1f, 12f, t0);
        long later = t0 + (long)(Stopwatch.Frequency * (Layer.ServerSnapSec + 1f));
        Layer.FollowServer(f, 1f, 13f, later);
        Expect(f.ServerM > 0.12f && f.ServerM < 0.13f, "a centimetre more snow builds over seconds, not in a frame");
        Layer.FollowServer(f, 100f, 13f, later);
        Expect(MathF.Abs(f.ServerM - 0.13f) < 1e-6f, "the drawn depth settles on the server's and does not overshoot it");
        Expect(Layer.Depth(f, true, 13f, 1f, 15f, 1f) == f.ServerM && Layer.Depth(f, false, 13f, 1f, 15f, 1f) == 0f
               && MathF.Abs(Layer.Depth(new Layer.FillState { Fill = 1f }, true, -1f, 0.5f, 20f, 1f) - 0.1f) < 1e-6f,
            "the server's depth stands in for the local one; off, there is no layer; the local depth follows the cover shown");
        Expect(Layer.GrassBuried(Layer.MinLayerM) == 0f && Layer.GrassBuried(Layer.GrassBuryM) == 1f, "a layer buries the grass from the thinnest drawn to 10 cm");
    }

    private static void Record(int gx, int gy, float d)
    {
        (int, int) k = (gx, gy);
        _c.Pressed[k] = MathF.Max(_c.Pressed.GetValueOrDefault(k), d);
    }

    private static float PressedAt(Vector2 p) => _c.Pressed.GetValueOrDefault(((int)MathF.Floor(p.X * TrackTpm), (int)MathF.Floor(p.Y * TrackTpm)));

    /// <summary>A furrow is its lumpy depth along the path, worn to nothing at its banks, and ends where the stride does;
    /// two footfalls make a stride only close in space and time, under open sky.</summary>
    private static void Furrow()
    {
        _c.Pressed.Clear();
        Vector2 a = new(2f, 2f), b = new(3f, 2f);
        Wade.Furrow(a, b, 0.12f, 0.6f, TrackTpm, &Record);
        float mid = PressedAt(new Vector2(2.5f, 2f));
        Expect(mid > 0.6f * (1f - Wade.FurrowLumps) - 0.05f && mid <= 0.6f + 0.01f && PressedAt(new Vector2(2.5f, 2.2f)) == 0f
               && PressedAt(new Vector2(3.3f, 2f)) == 0f,
            $"a furrow is its lumpy depth along the path, worn to nothing at its banks, and ends where the stride does ({mid:F2})");
        var s = new Wade.StrideState();
        bool first = Wade.Step(s, 7, a, 1f, true, out _);
        bool joined = Wade.Step(s, 7, b, 1.5f, true, out Vector2 from);
        bool late = Wade.Step(s, 7, a, 1.5f + Wade.GapSec + 0.1f, true, out _);
        bool roofed = Wade.Step(s, 7, b, 1.6f + Wade.GapSec, false, out _);
        Expect(!first && joined && from == a && !late && !roofed, "two footfalls make a stride only when close in space and time, under open sky");
        Expect(Wade.DepthIn(Wade.MinM - 0.01f) == 0f && Wade.DepthIn(Wade.FullM) == Wade.DepthMax && Wade.HalfWidth(0.05f, 0.4f) == 0.4f,
            "shallow snow is walked, not waded; deep snow takes the full furrow; a wide stance ploughs its span");
    }

    /// <summary>The stages handed to cx.pass carry no include of the plugin's own, and declare what the record sets.</summary>
    private static void Stages()
    {
        string vs = Glsl.Stage("snow_vs.glsl"), fs = Glsl.Stage("snow_fs.glsl");
        Expect(vs.Length > 0 && fs.Length > 0 && !vs.Contains("#include \"snow_", StringComparison.Ordinal) && !fs.Contains("#include \"snow_", StringComparison.Ordinal),
            "both stages load and their snow_* includes are spliced");
        Expect(vs.Contains("uniform vec4 uSnowGrid;", StringComparison.Ordinal) && vs.Contains("uniform sampler2D uSnowGround;", StringComparison.Ordinal)
               && fs.Contains("uniform vec4 uSnowDepthP;", StringComparison.Ordinal) && !vs.Contains("layout(binding", StringComparison.Ordinal),
            "the stages declare the rings' uniforms and the ground map's sampler, with no unit of their own");
        string ivs = Glsl.Stage("icicle_vs.glsl"), ifs = Glsl.Stage("icicle_fs.glsl");
        Expect(ivs.Length > 0 && ifs.Length > 0 && !ivs.Contains("#include \"icicle_", StringComparison.Ordinal)
               && !ifs.Contains("#include \"icicle_", StringComparison.Ordinal) && ivs.Contains("uniform sampler2D uIcicleSites;", StringComparison.Ordinal)
               && ifs.Contains("uniform sampler2D uFbColor;", StringComparison.Ordinal) && ifs.Contains("uniform sampler2D uFbDepth;", StringComparison.Ordinal),
            "the icicle stages load, their icicle_* includes spliced, reading the site image and the scene copy");
    }
    /// <summary>A 4 m water map at z 1 over ground: a stream bed at 0.5 and a bank at 1.05 lose their snow, a bank at
    /// 1.5 and a bridge deck at 4 keep theirs, and ground off the map keeps its own.</summary>
    private static void Drowned()
    {
        const int W = 6;
        float[] walk = { 0.5f, 1.05f, 1.5f, 4f, float.NegativeInfinity, 0f };
        byte[] snow = { 1, 1, 1, 1, 1, 1 };
        // water map: 8 texels at 2 a metre from (0, 0), all water at z 1; the snow row runs along y 0.25
        var z = new float[8 * 8];
        var key = new byte[8 * 8];
        Array.Fill(z, 1f);
        Array.Fill(key, (byte)1);
        int taken = Ground.Drown(walk, snow, W, 1, 0f, 0f, 1.2f, z, key, 8, 0f, 0f, 2f);
        Expect(taken == 3 && snow[0] == 0 && snow[1] == 0 && snow[2] == 1 && snow[3] == 1 && snow[4] == 0 && snow[5] == 1,
            $"snow leaves the water's bed and waterline only ({taken} taken; {string.Join(",", snow)})");
    }

    /// <summary>A synthetic 10 m square over flat ground at 0: a flat roof at 3 m (walkmesh under it at 0), a walked-on
    /// rise at 3 m, a bridge deck at 3 m over a road at 0, and a lumpy tree canopy at about 5 m. The roof's four sides
    /// and the bridge's two are straight runs; the rise has none; the canopy's are all ragged.</summary>
    private static void IcicleEdges()
    {
        const int W = Side, H = Side;
        var top = new float[W * H];
        var low = new float[W * H];
        var high = new float[W * H];
        for (int y = 0; y < H; y++)
        for (int x = 0; x < W; x++)
        {
            int i = Texel(x, y);
            if (x is >= 8 and <= 27 && y is >= 8 and <= 17) top[i] = 3f;
            if (x is >= 30 and <= 37 && y is >= 2 and <= 9) top[i] = low[i] = high[i] = 3f;
            if (x is >= 30 and <= 37 && y is >= 20 and <= 37) { top[i] = 3.2f; high[i] = 3f; }
            if (Math.Abs(x - 16) + Math.Abs(y - 30) <= 5) top[i] = 5f + 0.4f * Icicles.Hash(x, y, 3);
        }
        var runs = new List<EdgeRun>();
        int edges = Icicles.Scan(top, low, high, W, H, runs);
        static bool In(EdgeRun r, int x0, int x1, int y0, int y1) => r.X >= x0 && r.X <= x1 && r.Y >= y0 && r.Y <= y1;
        List<EdgeRun> roof = runs.FindAll(r => In(r, 8, 27, 8, 17)), rise = runs.FindAll(r => In(r, 30, 37, 2, 9));
        List<EdgeRun> deck = runs.FindAll(r => In(r, 30, 37, 20, 37)), tree = runs.FindAll(r => In(r, 10, 22, 24, 36));
        roof.Sort((a, b) => a.Length.CompareTo(b.Length));
        Expect(roof.Count == 4 && roof.TrueForAll(r => r.Straight) && roof[0].Length == 10 && roof[1].Length == 10 && roof[2].Length == 20 && roof[3].Length == 20,
            $"a roof's four eaves are four straight runs of its sides ({roof.Count}: {string.Join(",", roof.ConvertAll(r => r.Length))})");
        Expect(rise.Count == 0, $"ground walked on at the top of a rise hangs no icicles ({rise.Count})");
        Expect(deck.Exists(r => r.Dx == 1 && r.Straight && r.Length == 18) && deck.Exists(r => r.Dx == -1 && r.Straight && r.Length == 18),
            $"a bridge deck over a road has straight runs down both sides ({deck.Count})");
        Expect(tree.Count > 0 && !tree.Exists(r => r.Straight), $"a lumpy canopy's edge is ragged, never an eave ({tree.Count})");
        Expect(edges >= 60, $"every roof edge texel counts ({edges})");
        // a water plane over a lower bed looks like a roof from the walkmesh; the water map says it is water
        var wetMask = new bool[W * H];
        for (int y = 8; y <= 17; y++)
        for (int x = 8; x <= 27; x++) wetMask[Texel(x, y)] = true;
        var shore = new List<EdgeRun>();
        Icicles.Scan(top, low, high, W, H, shore, water: wetMask);
        Expect(!shore.Exists(r => In(r, 8, 27, 8, 17)), "a water surface's edge is a shore and hangs no icicles");
        // a steep rock face seen from above steps up a texel at a time; none of its steps is a lip
        var face = new float[] { 2.4f, 1.6f, 0.8f, float.NegativeInfinity };
        var faceGround = new float[] { float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity, 0f };
        var faceNone = new float[] { float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity };
        var faceRuns = new List<EdgeRun>();
        Icicles.Scan(face, faceNone, faceGround, 4, 1, faceRuns, flat: [0, 0, 0, 0]);
        var crownRuns = new List<EdgeRun>();
        Icicles.Scan(face, faceNone, faceGround, 4, 1, crownRuns, flat: [1, 1, 1, 0]);
        Expect(faceRuns.Count == 0 && crownRuns.Count == 1, $"a steep face hangs no icicles; a flat crown's lip does ({faceRuns.Count}, {crownRuns.Count})");

        // the walked-on rise: ground inland, a ledge that drips on a bank; and an edge 0.6 m over the ground beside it counts
        var bank = new bool[W * H];
        for (int y = 2; y <= 9; y++)
        for (int x = 30; x <= 37; x++) bank[Texel(x, y)] = true;
        var banked = new List<EdgeRun>();
        Icicles.Scan(top, low, high, W, H, banked, bank: bank);
        Expect(banked.Exists(r => In(r, 30, 37, 2, 9)), "by water a ledge walked on hangs icicles");
        var step = new float[] { 0.7f, 0f, 0f };
        var none = new float[] { float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity };
        var stepRuns = new List<EdgeRun>();
        Icicles.Scan(step, none, new float[] { float.NegativeInfinity, 0f, 0f }, 3, 1, stepRuns);
        Expect(stepRuns.Count == 1 && stepRuns[0].Dx == 1, $"an overhang {Icicles.MinDropM:F1} m or more over the ground beside it counts ({stepRuns.Count})");

        // a roof sloping down to its eave hangs from the eave, not from the slope half a texel in
        var slope = new float[] { 4f, 3.6f, 0f };
        Expect(MathF.Abs(Icicles.EdgeZ(slope, 3, 1, 1, 0, 1, 0) - (3.6f - 0.2f - Icicles.LipM)) < 1e-4f, "an eave on a slope hangs from its lip");
        var sites = new IcicleSite[Icicles.MaxIcicles];
        List<EdgeRun> eaves = runs.FindAll(r => In(r, 8, 27, 8, 17) && r.Dy == 1);
        int n = Icicles.Place(eaves, top, W, H, 0f, 0f, 4f, sites);
        bool hung = true;
        for (int i = 0; i < n; i++)
            hung &= MathF.Abs(sites[i].Root.Y - 4.5f) < 1e-4f && MathF.Abs(sites[i].Root.Z - (3f - Icicles.LipM)) < 1e-4f
                    && sites[i].Root.X is > 2f and < 7f && sites[i].Length is > 0f and <= 1f && sites[i].Out == new Vector2(0f, 1f);
        Expect(n >= 4 && n <= 26 && hung, $"a 5 m eave at 4 a metre hangs a clustered few along its lip, pointing out ({n})");
        int nt = Icicles.Place(tree, top, W, H, 0f, 0f, 4f, sites);
        Expect(nt <= 2 * tree.Count && (nt == 0 || sites[0].Length <= Icicles.RaggedLength), $"a canopy gets at most one short icicle (or a twin) a run ({nt} of {tree.Count})");
        n = Icicles.Place(runs, top, W, H, 0f, 0f, 4f, sites);
        var start = new int[2];
        Icicles.Bucket(sites, n, 0f, 0f, 1, 1, start);
        Expect(start[0] == 0 && start[1] == n, "one bucket holds every site");
    }

    /// <summary>Icicles grow over minutes toward the snow lying, melt quicker than they grow, never overshoot, and none
    /// stand indoors.</summary>
    private static void IcicleGrowth()
    {
        Expect(Icicles.Target(0.8f, 0f, false) == 0.8f && MathF.Abs(Icicles.Target(0f, Icicles.FullDepthM * 0.5f, false) - 0.5f) < 1e-6f
               && Icicles.Target(1f, 1f, true) == 0f, "the target follows the snow shown or lying; indoors it is none");
        float g = Icicles.Grow(0f, 1f, 60f);
        Expect(g > 0f && g < 0.1f, $"a minute of snow grows a little ice, not all of it ({g:F3})");
        g = Icicles.Grow(0f, 1f, Icicles.GrowSec * 0.5f);
        Expect(MathF.Abs(g - 0.5f) < 1e-4f, $"half the growth time grows half way ({g:F3})");
        Expect(Icicles.Grow(0.9f, 1f, 1e5f) == 1f && Icicles.Grow(0.5f, 0.2f, 1e5f) == 0.2f, "growth and melt stop at the target");
        float melt = 1f - Icicles.Grow(1f, 0f, 60f);
        Expect(melt > 60f / Icicles.GrowSec && Icicles.Grow(1f, 0f, Icicles.MeltSec) == 0f, $"they melt quicker than they grow, and melt away ({melt:F3})");
    }

    /// <summary>Near water icicles hang thicker and longer: the distance map measures from the water, the weight is full
    /// within 3 m and gone by 15 m, and a roof by the water gets more and longer icicles than the same roof inland.</summary>
    private static void IcicleWater()
    {
        const int S = 20;
        var key = new byte[S * S];
        for (int y = 0; y < S; y++)
        for (int x = 0; x <= 2; x++) key[Texel(x, y, S)] = 1;
        float[] d = Icicles.WaterDistance(key, S, 1f);
        Expect(d[Texel(1, 5, S)] == 0f && MathF.Abs(d[Texel(12, 5, S)] - 10f) < 1e-4f && MathF.Abs(d[Texel(5, 5, S)] - 3f) < 1e-4f,
            $"the distance map counts metres from the water ({d[Texel(5, 5, S)]:F2}, {d[Texel(12, 5, S)]:F2})");
        Expect(float.IsPositiveInfinity(Icicles.WaterDistance(new byte[S * S], S, 1f)[0]), "with no water every texel is infinitely far from it");
        var near = new Icicles.WaterNear { Dist = d, Side = S, Ox = 0f, Oy = 0f, Tpm = 1f };
        float w4 = Icicles.WaterWeight(near, new Vector2(4.5f, 5f)), w10 = Icicles.WaterWeight(near, new Vector2(10.5f, 5f));
        float w19 = Icicles.WaterWeight(near, new Vector2(19.5f, 5f)), off = Icicles.WaterWeight(near, new Vector2(-5f, 5f));
        Expect(w4 == 1f && w10 > 0f && w10 < 1f && w19 == 0f && off == 0f && Icicles.WaterWeight(null, Vector2.Zero) == 0f,
            $"full within 3 m of water, fading by 15 m, none off the map or without one ({w4:F2} {w10:F2} {w19:F2})");
        const int W = Side;
        var top = new float[W * W];
        var flat = new float[W * W];
        for (int y = 8; y <= 17; y++)
        for (int x = 8; x <= 27; x++) top[Texel(x, y)] = 3f;
        var runs = new List<EdgeRun>();
        Icicles.Scan(top, flat, flat, W, W, runs);
        var wet = new Icicles.WaterNear { Dist = new float[W * W], Side = W, Ox = 0f, Oy = 0f, Tpm = 4f };
        var plain = new IcicleSite[Icicles.MaxIcicles];
        var boosted = new IcicleSite[Icicles.MaxIcicles];
        int np = Icicles.Place(new List<EdgeRun>(runs), top, W, W, 0f, 0f, 4f, plain);
        int nb = Icicles.Place(new List<EdgeRun>(runs), top, W, W, 0f, 0f, 4f, boosted, wet, 1f);
        float mp = 0f, mb = 0f;
        for (int i = 0; i < np; i++) mp += plain[i].Length / np;
        for (int i = 0; i < nb; i++) mb += boosted[i].Length / nb;
        Expect(nb > np * 1.4f && mb > mp * 1.1f, $"a roof by the water hangs more and longer icicles ({np} at {mp:F2} inland, {nb} at {mb:F2} by water)");
        int n0 = Icicles.Place(new List<EdgeRun>(runs), top, W, W, 0f, 0f, 4f, new IcicleSite[Icicles.MaxIcicles], wet, 0f);
        Expect(n0 == np, $"a water boost of 0 treats water like any other ground ({n0} vs {np})");
        bool clear = true, glazed = false;
        for (int i = 0; i < nb; i++) { clear &= boosted[i].Milky == 0f && boosted[i].Wet == 1f; glazed |= boosted[i].Glaze > 0f; }
        Expect(clear && glazed, "by the water the ice is clear spray ice, and the eave is glazed between its icicles");
        // inland, a 3 m eave over walked ground is a low ledge: seep ice, milky; with no ground known, a high eave, less so
        int nl = Icicles.Place(new List<EdgeRun>(runs), top, W, W, 0f, 0f, 4f, boosted, null, 0f, flat);
        float ml = 0f, mh = 0f;
        for (int i = 0; i < nl; i++) ml += boosted[i].Milky / nl;
        for (int i = 0; i < np; i++) mh += plain[i].Milky / np;
        Expect(ml > 0.6f && mh > 0.3f && mh < ml && boosted[0].GroundZ == 0f, $"seep ice off a low ledge is milky, a high eave's less ({ml:F2}, {mh:F2})");
    }
}
