using System.Globalization;

namespace LocalExile.Mods.AtlasAscendancy;

/// <summary>Which of the v4 talents a Map's owner took, read from the effective nodes (start first).</summary>
public readonly record struct AscTalents
{
    public bool Route { get; init; }
    public bool Terra { get; init; }
    public bool FairWind { get; init; }
    public bool Triangulation { get; init; }
    public bool NoReturn { get; init; }
    public bool TradeWindsExtend { get; init; }
    public bool ShipsLog { get; init; }
    public bool ShipsLogExtend { get; init; }
    public bool Hunger { get; init; }
    public bool Insatiable { get; init; }
    public bool Feast { get; init; }
    public bool OnlyStrong { get; init; }
    public bool MarkedPrey { get; init; }
    public bool Numb { get; init; }
    public bool VoidTears { get; init; }
    public bool Endless { get; init; }

    /// <summary>A second line counts when every neighbour of its node is taken too.</summary>
    public static AscTalents From(IReadOnlyList<AscNode> effective)
    {
        var taken = effective.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        bool Has(AscEffectKind kind) => effective.Any(n => n.Effect == kind);
        bool Second(AscEffectKind kind) => effective.Any(n => n.Effect == kind && n.Links.Count > 0 && n.Links.All(taken.Contains));
        return new AscTalents
        {
            Route = Has(AscEffectKind.Route),
            Terra = Has(AscEffectKind.TerraIncognita),
            FairWind = Has(AscEffectKind.FairWind),
            Triangulation = Has(AscEffectKind.Triangulation),
            NoReturn = Has(AscEffectKind.PointOfNoReturn),
            TradeWindsExtend = Second(AscEffectKind.TradeWinds),
            ShipsLog = Has(AscEffectKind.ShipsLog),
            ShipsLogExtend = Second(AscEffectKind.ShipsLog),
            Hunger = Has(AscEffectKind.VoidHunger),
            Insatiable = Has(AscEffectKind.Insatiable),
            Feast = Has(AscEffectKind.Feast),
            OnlyStrong = Has(AscEffectKind.OnlyTheStrong),
            MarkedPrey = Has(AscEffectKind.MarkedPrey),
            Numb = Has(AscEffectKind.Numb),
            VoidTears = Has(AscEffectKind.VoidTears),
            Endless = Has(AscEffectKind.EndlessHunger),
        };
    }
}

/// <summary>What is settled when a Map is opened and travels with it (content data <c>atlasascendancy.plan</c>).</summary>
/// <param name="RouteItems">"More" items from the Route: 0, or the penalty of a repeated Map (negative).</param>
/// <param name="FairExtend">Seconds Trade Winds adds to Fair Wind.</param>
/// <param name="NoShrines">Ship's Log: the Map is on the Route, so it has no shrines.</param>
public readonly record struct AscOpening(int RouteItems, double FairExtend, bool NoShrines)
{
    public string Write() => string.Create(CultureInfo.InvariantCulture,
        $"items={RouteItems};extend={FairExtend};noshrines={(NoShrines ? 1 : 0)}");

    /// <summary>Unknown or unreadable entries read as nothing.</summary>
    public static AscOpening Read(string? text)
    {
        int items = 0;
        double extend = 0;
        bool noShrines = false;
        foreach (string entry in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int at = entry.IndexOf('=');
            if (at <= 0) continue;
            string name = entry[..at], value = entry[(at + 1)..];
            if (name == "items" && int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int i)) items = i;
            else if (name == "extend" && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double e) && double.IsFinite(e) && e >= 0) extend = e;
            else if (name == "noshrines") noShrines = value == "1";
        }
        return new(items, extend, noShrines);
    }
}

/// <summary>The Cartographer's Route: the last Maps opened, by area id, oldest first.</summary>
public static class AscRoute
{
    /// <summary>What opening <see cref="Map"/> does.</summary>
    /// <param name="Repeated">The Map was still on the Route.</param>
    /// <param name="Quantity">% increased Quantity from the Route (the Maps before this one).</param>
    /// <param name="Items">% "more" Items: the penalty of a repeat (negative), else 0.</param>
    /// <param name="Route">The Route after the opening.</param>
    public readonly record struct Step(bool Repeated, int Quantity, int Items, IReadOnlyList<string> Route);

    public static bool Contains(IReadOnlyList<string> route, string map) => route.Contains(map, StringComparer.Ordinal);

    public static Step Open(IReadOnlyList<string> route, string map)
    {
        // A repeat burns the whole Route: nothing to carry on, and no bonus for this Map.
        if (Contains(route, map)) return new(true, 0, -AscTuning.RouteRepeatLessItems, []);
        int before = Math.Min(route.Count, AscTuning.RouteLength);
        return new(false, before * AscTuning.RouteQuantityPerMap, 0, route.Append(map).TakeLast(AscTuning.RouteLength).ToList());
    }
}

/// <summary>The one "more / less Items" number of both ascendancies: everything adds up and is applied once.</summary>
public static class AscItems
{
    public static int Sum(in AscTalents t, int routeItems, bool windOver, int beacons, int charges, bool feasting, bool rare, bool inTear)
    {
        int sum = routeItems;
        if (t.FairWind) sum += windOver ? -AscTuning.FairWindItems : AscTuning.FairWindItems;
        if (t.Triangulation) sum += AscTuning.BeaconItems * beacons;
        if (t.NoReturn) sum += AscTuning.NoReturnItems;
        if (t.Hunger) sum += AscTuning.HungerItems * charges;
        if (t.Feast && feasting) sum += AscTuning.FeastItems;
        if (t.OnlyStrong && rare) sum += AscTuning.StrongRareItems;
        if (t.VoidTears && inTear) sum += AscTuning.TearItems;
        return sum;
    }

    /// <summary>The multiplier on the drop roll (never below nothing).</summary>
    public static double Factor(int sum) => Math.Max(0, 100 + sum) / 100.0;
}

/// <summary>A Map's running state, over a plain dictionary the area keeps (it outlives a hot reload of the mod).</summary>
public readonly struct AscLedger(Dictionary<string, double> bag)
{
    public Dictionary<string, double> Bag => bag;

    double Get(string key) => bag.GetValueOrDefault(key);
    void Set(string key, double value) => bag[key] = value;

    /// <summary>The area time of the last update, and whether there was one.</summary>
    public double Time { get => Get("time"); set => Set("time", value); }
    public bool Started { get => Get("started") != 0; set => Set("started", value ? 1 : 0); }
    /// <summary>Seconds the Map has been played (it stands still while nobody is in it).</summary>
    public double Elapsed { get => Get("elapsed"); set => Set("elapsed", value); }

    public int Charges { get => (int)Get("charges"); set => Set("charges", value); }
    public double Idle { get => Get("idle"); set => Set("idle", value); }
    public double FeastLeft { get => Get("feast"); set => Set("feast", value); }
    public double LockLeft { get => Get("lock"); set => Set("lock", value); }

    public int Beacons { get => (int)Get("beacons"); set => Set("beacons", value); }
    public bool BeaconsPlaced { get => Get("placed") != 0; set => Set("placed", value ? 1 : 0); }
    public double WindExtra { get => Get("windextra"); set => Set("windextra", value); }
    public bool WindOver { get => Get("windover") != 0; set => Set("windover", value ? 1 : 0); }

    public int Packs { get => (int)Get("packs"); set => Set("packs", value); }
    /// <summary>Elapsed time at which the next pack comes.</summary>
    public double NextPack { get => Get("nextpack"); set => Set("nextpack", value); }
    public uint Leader { get => (uint)Get("leader"); set => Set("leader", value); }
    public double LeaderUntil { get => Get("leaderuntil"); set => Set("leaderuntil", value); }

    public bool Completed { get => Get("completed") != 0; set => Set("completed", value ? 1 : 0); }
    /// <summary>Endless Hunger: the charges changed while their owner was away; save them when the owner is back.</summary>
    public bool Unsaved { get => Get("unsaved") != 0; set => Set("unsaved", value ? 1 : 0); }
    /// <summary>Raised by every change monsters' stats depend on.</summary>
    public int MonsterState { get => (int)Get("monsterstate"); set => Set("monsterstate", value); }

    public bool Feasting => FeastLeft > 0;
}

/// <summary>Void Hunger: charges, their loss over time and the Feast.</summary>
public static class AscHunger
{
    public static int Max(in AscTalents t) => t.Insatiable ? AscTuning.HungerMaxInsatiable : AscTuning.HungerMax;

    public static double DecaySeconds(in AscTalents t) =>
        t.Insatiable ? AscTuning.HungerDecaySecondsInsatiable : AscTuning.HungerDecaySeconds;

    /// <summary>A kill worth <paramref name="amount"/> charges (a rare 1, a unique or a void leader 3). Endless Hunger
    /// takes charges from completed Maps only; during a Feast and the rest after it nothing is gained.
    /// True when this kill starts a Feast.</summary>
    public static bool Kill(in AscLedger map, in AscTalents t, int amount)
    {
        if (!t.Hunger || t.Endless || map.Feasting || map.LockLeft > 0) return false;
        map.Idle = 0;
        map.Charges = Math.Min(Max(t), map.Charges + amount);
        return TryFeast(map, t);
    }

    /// <summary>One charge for completing the Map (Endless Hunger). The new count.</summary>
    public static int Complete(int charges, in AscTalents t) => Math.Min(Max(t), Math.Max(0, charges) + 1);

    /// <summary>A price paid in charges. A running Feast has already taken them all: nothing more to pay.</summary>
    public static void Lose(in AscLedger map, int amount)
    {
        if (!map.Feasting) map.Charges = Math.Max(0, map.Charges - amount);
    }

    /// <summary>Death (Endless Hunger) burns everything, a Feast too.</summary>
    public static void Burn(in AscLedger map)
    {
        map.Charges = 0;
        map.Idle = 0;
        map.FeastLeft = 0;
    }

    /// <summary>Time passes. True when a Feast starts.</summary>
    public static bool Tick(in AscLedger map, in AscTalents t, double seconds)
    {
        if (!t.Hunger || seconds <= 0) return false;
        if (map.Feasting)
        {
            map.FeastLeft = Math.Max(0, map.FeastLeft - seconds);
            if (!map.Feasting)
            {
                map.Charges = 0;
                map.Idle = 0;
                map.LockLeft = AscTuning.FeastLockSeconds;
            }
            return false;
        }
        if (map.LockLeft > 0)
        {
            map.LockLeft = Math.Max(0, map.LockLeft - seconds);
            return false;
        }
        if (TryFeast(map, t)) return true;
        if (t.Endless || map.Charges == 0)
        {
            map.Idle = 0;
            return false;
        }
        double period = DecaySeconds(t);
        map.Idle += seconds;
        while (map.Idle >= period - 1e-9 && map.Charges > 0)
        {
            map.Idle -= period;
            map.Charges--;
        }
        return false;
    }

    static bool TryFeast(in AscLedger map, in AscTalents t)
    {
        // A charge earned by completing this Map waits for the next one: the Feast would be spent on an empty Map.
        if (!t.Feast || map.Feasting || map.LockLeft > 0 || map.Charges < Max(t) || t.Endless && map.Completed) return false;
        map.FeastLeft = AscTuning.FeastSeconds;
        map.Idle = 0;
        return true;
    }

    /// <summary>Damage taken "more" from charges, in % (Numb takes it away).</summary>
    public static int DamageTaken(in AscTalents t, int charges) => t.Hunger && !t.Numb ? AscTuning.HungerDamageTaken * charges : 0;

    /// <summary>Life and energy shield recovery, in % "more" (negative): Numb's price.</summary>
    public static int Recovery(in AscTalents t, int charges) => t.Hunger && t.Numb ? -AscTuning.NumbLessRecovery * charges : 0;

    public static bool NoRegeneration(in AscTalents t, int charges) => t.Insatiable && charges > AscTuning.NoRegenAbove;

    /// <summary>Void Tears: whether a rare killed now (with <paramref name="roll"/> from 0 to 99) leaves a tear.</summary>
    public static bool Tears(in AscTalents t, int charges, int roll) =>
        t.VoidTears && charges >= AscTuning.TearMinHunger && roll < AscTuning.TearChance;
}

/// <summary>Fair Wind's three minutes, and what stretches them.</summary>
public static class AscWind
{
    public static double Limit(in AscLedger map, in AscTalents t, double fairExtend) =>
        AscTuning.FairWindSeconds + (t.TradeWindsExtend ? fairExtend : 0) + map.WindExtra;

    /// <summary>Seconds Trade Winds adds for a Map with <paramref name="modifiers"/> explicit modifiers.</summary>
    public static double TradeWinds(int modifiers) =>
        Math.Max(0, modifiers - AscTuning.TradeWindsModThreshold) * AscTuning.TradeWindsSecondsPerMod;

    /// <summary>A beacon was lit: it stretches the wind only while the wind still blows.</summary>
    public static void BeaconLit(in AscLedger map, in AscTalents t)
    {
        if (t.ShipsLogExtend && !map.WindOver) map.WindExtra += AscTuning.ShipsLogSecondsPerBeacon;
    }

    /// <summary>True when the wind dies down now (it never comes back).</summary>
    public static bool Tick(in AscLedger map, in AscTalents t, double fairExtend)
    {
        if (!t.FairWind || map.WindOver || map.Elapsed < Limit(map, t, fairExtend)) return false;
        map.WindOver = true;
        return true;
    }
}

/// <summary>A Survey Beacon as the area keeps it: <c>[x, y, lit, since, seen, object, shown phase]</c>.</summary>
public static class AscBeacon
{
    public const int X = 0, Y = 1, Lit = 2, Since = 3, Seen = 4, Object = 5, Shown = 6, Length = 7;
    /// <summary>The phases of the own beacon object.</summary>
    public const int Idle = 0, Charging = 1, Glowing = 2;

    public static double[] At(int x, int y) => [x, y, 0, 0, double.NegativeInfinity, 0, Idle];

    /// <summary>What the beacon shows at <paramref name="now"/>: lit, charging while someone stands by it, else idle.</summary>
    public static int Phase(double[] beacon, double now) =>
        beacon[Lit] != 0 ? Glowing : now - beacon[Seen] <= AscTuning.BeaconAwaySeconds ? Charging : Idle;

    /// <summary>A player stands next to it at <paramref name="now"/>. True when this lights it.</summary>
    public static bool Near(double[] beacon, double now)
    {
        if (beacon[Lit] != 0) return false;
        if (now - beacon[Seen] > AscTuning.BeaconAwaySeconds) beacon[Since] = now;
        beacon[Seen] = now;
        if (now - beacon[Since] < AscTuning.BeaconSeconds - 1e-9) return false;
        beacon[Lit] = 1;
        return true;
    }

    /// <summary>Up to <paramref name="count"/> of <paramref name="candidates"/>, each as far as can be from the arrival
    /// point and from the ones already chosen.</summary>
    public static List<(int X, int Y)> Spread(IReadOnlyList<(int X, int Y)> candidates, (int X, int Y) arrival, int count)
    {
        var chosen = new List<(int X, int Y)>(count);
        var nearest = new double[candidates.Count];
        for (int i = 0; i < candidates.Count; i++) nearest[i] = Distance(candidates[i], arrival);
        while (chosen.Count < count)
        {
            int best = -1;
            for (int i = 0; i < candidates.Count; i++)
                if (nearest[i] > 0 && (best < 0 || nearest[i] > nearest[best])) best = i;
            if (best < 0) break;
            var place = candidates[best];
            chosen.Add(place);
            for (int i = 0; i < candidates.Count; i++) nearest[i] = Math.Min(nearest[i], Distance(candidates[i], place));
        }
        return chosen;
    }

    static double Distance((int X, int Y) a, (int X, int Y) b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return dx * dx + dy * dy;
    }
}

/// <summary>A Void Tear as the area keeps it: <c>[x, y, until, object, source monster, shown phase]</c>.</summary>
public static class AscTear
{
    public const int X = 0, Y = 1, Until = 2, Object = 3, Source = 4, Shown = 5;
    /// <summary>The phases of the own tear object.</summary>
    public const int Idle = 0, Open = 1, Close = 2;
    /// <summary>How long the own object's close clip plays after the tear stops working.</summary>
    public const double CloseSeconds = 0.9;

    public static double[] At(int x, int y, double until, uint source) => [x, y, until, 0, source, Idle];

    /// <summary>What the tear's object shows at <paramref name="now"/>; null when it is to be removed. The stock effect
    /// has no phases and goes when the tear ends.</summary>
    public static int? Phase(double until, double now, bool own) =>
        now < until ? own ? Open : Idle
        : own && now < until + CloseSeconds - 1e-9 ? Close
        : null;
}
