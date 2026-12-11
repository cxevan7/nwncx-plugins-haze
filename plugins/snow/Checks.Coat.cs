// /snowcheck's snow-on-clothes checks: the coat's build, melt, shed and the fallen's boost, on a table of its own.
// Oracles: rates written out by hand from the constants.
using CX.PluginSdk;

namespace CX.Plugins.Snow;

internal static unsafe partial class Checks
{
    /// <summary>What the coat checks' tick handed out last, by body id.</summary>
    private sealed class CoatSink
    {
        public readonly Dictionary<uint, float> Set = [];
    }

    private static readonly CoatSink _sink = new();

    private static void Sink(uint id, float amount) => _sink.Set[id] = amount;

    private static void Coats()
    {
        const float Sec = 60f;
        // a minute of full storm on a standing body; ten seconds of it on a standing body and a fallen one
        float standing = Coat.Step(0f, Sec, true, 1f, false, 0f, 1f, 1f);
        float want = Sec * (Coat.MinRate + 1f) / Coat.FillSec;
        Expect(MathF.Abs(standing - want) < 1e-5f, $"a minute of storm coats a standing body {want:F3} ({standing:F3})");
        float up10 = Coat.Step(0f, 10f, true, 1f, false, 0f, 1f, 1f), down10 = Coat.Step(0f, 10f, true, 1f, true, 0f, 1f, 1f);
        Expect(MathF.Abs(down10 - Coat.DownBoost * up10) < 1e-5f, $"the fallen gather snow {Coat.DownBoost:F0} times faster ({down10:F3} against {up10:F3})");
        float light = Coat.Step(0f, Sec, true, 0.2f, false, 0f, 1f, 1f);
        Expect(light > 0f && light < standing, $"light snow builds a coat, slower than a storm ({light:F3})");
        Expect(Coat.Step(0.6f, 1f, true, 1f, false, 0f, 1f, 0.5f) < 0.6f && Coat.Step(0.4f, 3600f, true, 1f, false, 0f, 1f, 0.5f) == 0.5f,
            "a standing body's coat stops at the coverage knob, and melts down to it when over");
        Expect(Coat.Step(0f, 3600f, true, 1f, true, 0f, 1f, 0.3f) == Coat.DownMax, "the fallen can end up buried past the coverage knob");
        float melted = Coat.Step(1f, Coat.MeltSec * 0.5f, false, 0f, false, 0f, 1f, 1f);
        Expect(MathF.Abs(melted - 0.5f) < 1e-5f && Coat.Step(1f, Coat.MeltSec, false, 0f, false, 0f, 1f, 1f) == 0f,
            $"indoors or once the snow stops a full coat is gone in {Coat.MeltSec:F0} s ({melted:F3} at half)");
        float still = Coat.Step(0.5f, 1f, true, 1f, false, 0f, 1f, 1f), run = Coat.Step(0.5f, 1f, true, 1f, false, 5f, 1f, 1f);
        Expect(run < still && still - run < 0.02f, $"a runner sheds a little ({still - run:F4} a second)");
        Expect(Coat.Step(0.5f, 1f, true, 1f, false, Coat.ShedSpeed, 1f, 1f) == still, "a walker sheds nothing");

        var w = new CxWeatherState { Kind = CxWeatherAbi.KindSnow, Density = 0.5f, Flags = CxWeatherAbi.On };
        Expect(Coat.SnowingOutdoors(w), "snow falling outdoors builds a coat");
        w.Flags |= CxWeatherAbi.Interior;
        Expect(!Coat.SnowingOutdoors(w), "an interior builds none");
        w = new CxWeatherState { Kind = CxWeatherAbi.KindRain, Density = 1f, Flags = CxWeatherAbi.On };
        Expect(!Coat.SnowingOutdoors(w), "rain builds none");

        // damage level rows: Haze's bleed-out and stabilized rows are down, undead and hidden are not
        var rows = new Coat.CoatState();
        Coat.ParseRows(Coat.DownRowsDefault, rows.DownRows);
        static int Lv(int row) => CxCreatureAbi.Level | row << 8 | (row == 5 ? CxCreatureAbi.Down : 0);
        Expect(Coat.IsDown(rows, Lv(5)) && Coat.IsDown(rows, Lv(17)) && Coat.IsDown(rows, Lv(20)) && Coat.IsDown(rows, Lv(21)),
            "the dead row and each bleed-out and stabilized row are down");
        Expect(!Coat.IsDown(rows, Lv(0)) && !Coat.IsDown(rows, Lv(4)) && !Coat.IsDown(rows, Lv(22)) && !Coat.IsDown(rows, Lv(23)),
            "living, undead and hidden rows are not down");
        Expect(Coat.IsDown(rows, CxCreatureAbi.Down) && !Coat.IsDown(rows, 0), "with no row sent, the stock dead flag decides");
        Coat.ParseRows(" 3 , 9-7, x, -2, 300", rows.DownRows);
        Expect(rows.DownRows[3] && rows.DownRows[7] && rows.DownRows[9] && !rows.DownRows[5] && !rows.DownRows[10],
            "the down rows knob reads numbers and either-way ranges and skips the rest");

        // the ground map's cells: a stray cell outside an area's tiles is dropped, not the whole map
        CxSnowCell[] cells = [new() { X = 2, Y = 3 }, new() { X = -1, Y = 0 }, new() { X = 4, Y = 40 }, new() { X = 5, Y = 1 }];
        CxSnowCell[]? kept = Layer.AreaCells(cells, cells.Length, out int kx0, out int ky0, out int kx1, out int ky1, out string why);
        Expect(kept is { Length: 2 } && kx0 == 2 && ky0 == 1 && kx1 == 5 && ky1 == 3 && why.Contains("2 of 4"),
            $"walkmesh cells outside an area's tiles are dropped and the rest mapped ({why})");
        Expect(Layer.AreaCells(cells, 0, out _, out _, out _, out _, out why) == null && why.Length > 0, "no cells, no map, and a reason");

        // the table: two bodies, one fallen; a tick while it snows tracks and coats both, and the fallen more
        var s = new Coat.CoatState();
        _sink.Set.Clear();
        CxCreature[] near = [new() { Id = 11u }, new() { Id = 12u, Flags = CxCreatureAbi.Down }];
        for (int i = 0; i < 600; i++) Coat.Tick(s, 0.1f, true, 1f, near, 1f, 0.7f, &Sink);
        Expect(s.Tracked == 2 && _sink.Set.TryGetValue(11u, out float a11) && _sink.Set.TryGetValue(12u, out float a12) && a12 > a11 && a11 > 0f,
            "a tick while it snows coats each listed body, the fallen one more");
        // the snow stops: both melt; once at nothing they are forgotten
        for (int i = 0; i < (int)(Coat.MeltSec * 10f) + 20; i++) Coat.Tick(s, 0.1f, false, 0f, near, 1f, 0.7f, &Sink);
        Expect(_sink.Set[11u] == 0f && _sink.Set[12u] == 0f && s.Tracked == 0, "once the snow stops both coats melt away and the bodies are let go");
        Coat.Tick(s, 0.1f, false, 0f, near, 1f, 0.7f, &Sink);
        Expect(s.Tracked == 0, "no body is taken on while nothing falls");
        // a body out of sight is forgotten after a while
        Coat.Tick(s, 0.1f, true, 1f, near, 1f, 0.7f, &Sink);
        Coat.Tick(s, Coat.ForgetSec + 1f, true, 1f, ReadOnlySpan<CxCreature>.Empty, 1f, 0.7f, &Sink);
        Expect(s.Tracked == 0, "a body not listed for a while is forgotten");
        // more bodies than slots: the one seen longest ago gives way
        var many = new CxCreature[1];
        for (uint id = 1; id <= Coat.Cap + 1; id++)
        {
            many[0] = new CxCreature { Id = 1000u + id };
            Coat.Tick(s, 0.1f, true, 1f, many, 1f, 0.7f, &Sink);
        }
        Expect(s.Tracked == Coat.Cap && Coat.Slot(s, 1001u, false) < 0 && Coat.Slot(s, 1000u + Coat.Cap + 1, false) >= 0,
            "a full table gives the slot seen longest ago to a new body");
        Coat.Clear(s, &Sink);
        Expect(s.Tracked == 0 && _sink.Set[1000u + Coat.Cap + 1] == 0f, "switching it off takes every coat off");
    }
}
