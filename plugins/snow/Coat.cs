// Snow on clothes: each creature near the focus gathers a coat of snow while it snows outdoors, faster in a storm and
// much faster lying at 0 HP, and sheds it indoors, when the snow stops or a little as it runs. Handed to CX per body
// through cx.creature set_coat; the lit stage's "coat" slot (glsl/coat_slot.glsl) draws it on up-facing surfaces.
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using CX.PluginSdk;

namespace CX.Plugins.Snow;

internal static unsafe class Coat
{
    /// <summary>Bodies tracked at once; a new one past this takes the slot seen longest ago.</summary>
    internal const int Cap = 128;
    /// <summary>The most bodies one frame lists, and how far around the focus it looks, metres.</summary>
    internal const int NearCap = 64;
    internal const float RangeM = 40f;
    /// <summary>Seconds of full snowfall for a standing body's coat to reach full at build rate 1.</summary>
    internal const float FillSec = 240f;
    /// <summary>Light snow still builds a coat: the density's share of the rate starts here.</summary>
    internal const float MinRate = 0.2f;
    /// <summary>How much faster a body that is down (dead to the server) gathers snow, and the coat it can reach.</summary>
    internal const float DownBoost = 6f, DownMax = 1f;
    /// <summary>The damagelevels.2da rows read as down by default: the stock dead row and Haze's bleed-out and stabilized rows.</summary>
    internal const string DownRowsDefault = "5,17-21";
    /// <summary>damagelevels.2da rows a flags byte can name.</summary>
    internal const int Rows = 256;
    /// <summary>Seconds for a full coat to melt off indoors or once the snow stops.</summary>
    internal const float MeltSec = 90f;
    /// <summary>A body faster than this (m/s) sheds a little coat, per second for every m/s over.</summary>
    internal const float ShedSpeed = 2.5f, ShedPerMps = 0.004f;
    /// <summary>A body not listed for this long is forgotten.</summary>
    internal const float ForgetSec = 30f;
    /// <summary>The longest frame integrated, seconds: a hitch does not dump a minute of snow at once.</summary>
    internal const float MaxDt = 0.25f;

    internal sealed class CoatState
    {
        public readonly uint[] Id = new uint[Cap];
        public readonly float[] Amount = new float[Cap];
        public readonly float[] Seen = new float[Cap];
        public readonly bool[] Used = new bool[Cap];
        public readonly bool[] Down = new bool[Cap];
        /// <summary>Which damage level rows count as down, from the coatdown knob.</summary>
        public readonly bool[] DownRows = new bool[Rows];
        public readonly CxCreature[] Near = new CxCreature[NearCap];
        public float Clock;
        public int Tracked;
        public CxCreatureService* Cr;
        public CxWeatherService* Wx;
        public CxSnowService* Sn;
        public int On = -1, Rate = -1, Max = -1, DownList = -1;
        public bool Snowing, WasOn;
    }

    private static readonly CoatState _s = new();

    /// <summary>The knobs, the slot text and the frame callback; false (and nothing registered past the knobs) on a CX
    /// without cx.creature v2 or the coat slot. Init only.</summary>
    internal static bool Init(CxWeatherService* wx, CxSnowService* sn)
    {
        _s.Wx = wx;
        _s.Sn = sn;
        _s.Cr = Cx.Service<CxCreatureService>("cx.creature", 2);
        var sh = Cx.Service<CxShaderService>("cx.shader", 1);
        if (_s.Cr == null || sh == null) { Cx.Log("this CX lacks cx.creature v2 or cx.shader -- no snow on clothes"); return false; }
        _s.On = Cx.Toggle("coat", "Snow on clothes", true,
            "Snow builds up on creatures' shoulders, heads and hats while it snows outdoors, faster in a storm and much faster "
            + "on the fallen. It melts off indoors or once the snow stops, and running sheds a little.");
        _s.Rate = Cx.Slider("coatrate", "Snow on clothes build rate", 0.25f, 4f, 0.25f, 1f,
            "How fast snow gathers on clothes: 1 covers a standing creature in about four minutes of heavy snow.", CxAbi.TierAdvanced);
        _s.Max = Cx.Slider("coatmax", "Snow on clothes coverage", 0.1f, 1f, 0.05f, 0.6f,
            "How much of a standing creature's up-facing surfaces snow can cover. The fallen can end up buried whatever this says.",
            CxAbi.TierAdvanced);
        _s.DownList = Cx.Text("coatdown", "Snow on clothes: down rows", DownRowsDefault,
            "The damagelevels.2da rows (as the server sends them) that mean a creature is down and gathers snow fast: numbers and "
            + "ranges, comma separated. Stock NWN shows 0 to -9 HP as dead (5); Haze's bleed-out stages are 17-20, stabilized 21.",
            CxAbi.TierAdvanced);
        ParseRows(Cx.GetText(_s.DownList), _s.DownRows);
        Cx.Host->KnobOnChange(_s.DownList, &OnDownList, null);
        byte[] slot = Encoding.UTF8.GetBytes("coat\0"), text = Encoding.UTF8.GetBytes(Glsl.Stage("coat_slot.glsl") + "\0");
        int rc;
        fixed (byte* ps = slot)
        fixed (byte* pt = text)
            rc = sh->Splice(Cx.Self, ps, pt);
        if (rc < 0) { Cx.Log($"cx.shader refused the coat slot ({rc}) -- no snow on clothes"); _s.Cr = null; return false; }
        if (Cx.On("frame.start", CxAbi.After, &OnFrame) < 0) { Cx.Log("frame.start refused a callback -- no snow on clothes"); _s.Cr = null; return false; }
        return true;
    }

    /// <summary>One body's coat after <paramref name="dt"/> seconds: it builds toward its ceiling while it snows (the
    /// ceiling is the coverage knob, or <see cref="DownMax"/> for a body that is down), melts otherwise, and a fast mover
    /// sheds a little either way.</summary>
    internal static float Step(float amount, float dt, bool snowing, float density, bool down, float speed, float rate, float max)
    {
        float ceiling = down ? DownMax : Math.Clamp(max, 0f, 1f);
        if (snowing && amount < ceiling)
            amount = MathF.Min(ceiling, amount + dt * rate * (MinRate + Math.Clamp(density, 0f, 1f)) / FillSec * (down ? DownBoost : 1f));
        else
            amount = MathF.Max(snowing ? ceiling : 0f, amount - dt / MeltSec);
        if (speed > ShedSpeed) amount -= dt * ShedPerMps * (speed - ShedSpeed);
        return Math.Clamp(amount, 0f, 1f);
    }

    /// <summary>Is a body with <paramref name="flags"/> down: its damage level row is one of the down rows, or, on a CX that
    /// sends no row, the stock dead flag.</summary>
    internal static bool IsDown(CoatState s, int flags)
        => (flags & CxCreatureAbi.Level) != 0 ? s.DownRows[CxCreatureAbi.LevelOf(flags)] : (flags & CxCreatureAbi.Down) != 0;

    /// <summary><paramref name="text"/> ("5,17-21") into <paramref name="rows"/>; anything unreadable is skipped.</summary>
    internal static void ParseRows(string text, bool[] rows)
    {
        Array.Clear(rows);
        foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int dash = part.IndexOf('-', 1);
            string a = dash > 0 ? part[..dash] : part, b = dash > 0 ? part[(dash + 1)..] : part;
            if (!int.TryParse(a, out int lo) || !int.TryParse(b, out int hi)) continue;
            for (int r = Math.Max(0, Math.Min(lo, hi)); r <= Math.Min(Rows - 1, Math.Max(lo, hi)); r++) rows[r] = true;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDownList(void* user, int knob) => ParseRows(Cx.GetText(_s.DownList), _s.DownRows);

    /// <summary>True when snow falls where the player is: CX draws the weather, the area is not an interior, and it is snow.</summary>
    internal static bool SnowingOutdoors(in CxWeatherState w)
        => (w.Flags & CxWeatherAbi.On) != 0 && (w.Flags & CxWeatherAbi.Interior) == 0 && w.Kind == CxWeatherAbi.KindSnow && w.Density > 0f;

    /// <summary>The slot tracking <paramref name="id"/>; a free one (or the one seen longest ago) when <paramref name="take"/>,
    /// else -1.</summary>
    internal static int Slot(CoatState s, uint id, bool take)
    {
        int free = -1, oldest = 0;
        for (int k = 0; k < Cap; k++)
        {
            if (s.Used[k] && s.Id[k] == id) return k;
            if (!s.Used[k]) { if (free < 0) free = k; }
            else if (s.Seen[k] < s.Seen[oldest] || !s.Used[oldest]) oldest = k;
        }
        if (!take) return -1;
        int at = free >= 0 ? free : oldest;
        if (!s.Used[at]) s.Tracked++;
        s.Used[at] = true;
        s.Id[at] = id;
        s.Amount[at] = 0f;
        s.Down[at] = false;
        s.Seen[at] = s.Clock;
        return at;
    }

    /// <summary>Lets slot <paramref name="k"/> go.</summary>
    private static void Drop(CoatState s, int k)
    {
        if (!s.Used[k]) return;
        s.Used[k] = false;
        s.Tracked--;
    }

    /// <summary>One frame of every listed body: the slot for each (a new one only while it snows), its coat stepped and
    /// handed to <paramref name="set"/>; then slots not seen for <see cref="ForgetSec"/>, or melted to nothing, go.
    /// No allocation.</summary>
    internal static void Tick(CoatState s, float dt, bool snowing, float density, ReadOnlySpan<CxCreature> near, float rate, float max,
                              delegate*<uint, float, void> set)
    {
        s.Clock += dt;
        s.Snowing = snowing;
        foreach (ref readonly CxCreature c in near)
        {
            int k = Slot(s, c.Id, snowing);
            if (k < 0) continue;
            bool down = IsDown(s, c.Flags);
            float speed = new Vector2(c.Vel.X, c.Vel.Y).Length();
            s.Amount[k] = Step(s.Amount[k], dt, snowing, density, down, speed, rate, max);
            s.Down[k] = down;
            s.Seen[k] = s.Clock;
            set(c.Id, s.Amount[k]);
        }
        for (int k = 0; k < Cap; k++)
        {
            if (!s.Used[k]) continue;
            if (s.Clock - s.Seen[k] > ForgetSec || (!snowing && s.Amount[k] <= 0f)) Drop(s, k);
        }
    }

    /// <summary>Takes every coat off and forgets every body: the knob turned off.</summary>
    internal static void Clear(CoatState s, delegate*<uint, float, void> set)
    {
        for (int k = 0; k < Cap; k++)
        {
            if (!s.Used[k]) continue;
            if (s.Amount[k] > 0f) set(s.Id[k], 0f);
            s.Amount[k] = 0f;
            Drop(s, k);
        }
    }

    private static void SetLive(uint id, float amount) => _s.Cr->SetCoat(id, amount);

    /// <summary>frame.start: lists the bodies around the focus and steps their coats.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnFrame(void* user, void* ctx)
    {
        if (_s.Cr == null) return CxAbi.Continue;
        if (!Cx.GetBool(_s.On))
        {
            if (_s.WasOn) Clear(_s, &SetLive);
            _s.WasOn = false;
            return CxAbi.Continue;
        }
        _s.WasOn = true;
        float dt = Math.Clamp((float)((CxFrameCtx*)ctx)->Dt, 0f, MaxDt);
        CxWeatherState w;
        _s.Wx->State(&w);
        bool snowing = SnowingOutdoors(w);
        if (!snowing && _s.Tracked == 0) return CxAbi.Continue;
        Vector2 focus;
        _s.Sn->Focus((float*)&focus);
        int n;
        fixed (CxCreature* b = _s.Near) n = _s.Cr->Nearby(focus.X, focus.Y, RangeM, b, NearCap);
        Tick(_s, dt, snowing, w.Density, new ReadOnlySpan<CxCreature>(_s.Near, 0, Math.Max(n, 0)), Cx.GetFloat(_s.Rate), Cx.GetFloat(_s.Max), &SetLive);
        return CxAbi.Continue;
    }

    /// <summary>/snow's line: bodies tracked, how many are down, and the deepest coat.</summary>
    internal static string Stats()
    {
        if (_s.Cr == null) return "snow on clothes: unavailable";
        if (!Cx.GetBool(_s.On)) return "snow on clothes: off";
        int down = 0;
        float most = 0f;
        for (int k = 0; k < Cap; k++)
        {
            if (!_s.Used[k]) continue;
            if (_s.Down[k]) down++;
            most = MathF.Max(most, _s.Amount[k]);
        }
        return $"snow on clothes: {_s.Tracked} bodies ({down} down), deepest coat {most * 100f:F0}%, {(_s.Snowing ? "snowing" : "melting")}";
    }
}
