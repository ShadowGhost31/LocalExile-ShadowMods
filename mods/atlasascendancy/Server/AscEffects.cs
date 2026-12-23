using System.Globalization;
using GameServer.Core.Protocol.Instance;
using GameServer.Modding;
using GameServer.Modules.Atlas;

namespace LocalExile.Mods.AtlasAscendancy;

/// <summary>
/// What the nodes do to a Map when it is opened (PLAN.md §4.2). <see cref="OnMapOpening"/> reads the opener's state once
/// and fixes the run's share: the opening itself (modifiers added, portals), the stats the nodes give, and what else is
/// settled then, all written into the run's content data by name. <see cref="OnMapAtlas"/> adds those stats to the run's
/// Atlas stats each time its area stats are built, the way an Atlas passive's do; <see cref="AscMap"/> runs the rest
/// while the Map is played. Only the opener's Atlas Ascendancy applies; a change takes effect on the next Map.
/// </summary>
internal sealed class AscEffects
{
    /// <summary>Content data key: the opener's effective node Ids, '|' separated.</summary>
    public const string NodesKey = "atlasascendancy.nodes";
    /// <summary>Content data key: the run's stats, <c>name=value</c> pairs separated by ';'.</summary>
    public const string StatsKey = "atlasascendancy.stats";
    /// <summary>Content data key: <see cref="AscOpening"/>.</summary>
    public const string PlanKey = "atlasascendancy.plan";

    const string QuantityStat = "map_item_drop_quantity_+%";
    const string ExtraShrinesStat = "map_num_extra_shrines";

    readonly IModContext _mod;
    readonly AscDefinitions _defs;

    readonly AscContent _content;

    AscEffects(IModContext mod, AscDefinitions defs, AscContent content)
    {
        _mod = mod;
        _defs = defs;
        _content = content;
    }

    /// <summary>Checks that the client knows every stat the definitions and the code name; a typo stops the mod from
    /// loading.</summary>
    public static AscEffects Create(IModContext mod, AscDefinitions defs, AscContent content)
    {
        var unknown = defs.StatNames().Append(QuantityStat).Append(ExtraShrinesStat)
            .Where(name => !global::Program.Stats.Has(name)).Distinct(StringComparer.Ordinal).ToList();
        if (unknown.Count > 0)
            throw new InvalidDataException($"definitions.json names stats the client does not have: {string.Join(", ", unknown)}");
        return new AscEffects(mod, defs, content);
    }

    /// <summary>GameEvents.MapOpening: applies the opener's effective nodes to an Atlas Map activation.</summary>
    public void OnMapOpening(MapOpening request)
    {
        if (request.Opening is not { } opening || request.Campaign || !opening.Area.UsesAtlas) return;
        MapDevice.Slot? mapSlot = null;
        foreach (var candidate in request.Slots)
            if (candidate.IsMap) { mapSlot = candidate; break; }
        if (mapSlot is not { } slot) return;
        var player = request.Player;
        if (!AscService.HasAtlas(player)) return;

        var state = AscStore.Read(global::Program.WorldOf(player).AccountData.Get(AscStore.Key)).State;
        if (!AscRules.Unlocked(state)) return;
        var nodes = AscRules.EffectiveNodes(_defs, state, global::Game.AtlasActivePreset(player));
        if (nodes.Count == 0) return;
        var talents = AscTalents.From(nodes);

        var mods = opening.Mods;
        var stats = new Dictionary<string, int>(StringComparer.Ordinal);
        void Add(string name, int value) =>
            stats[name] = (int)Math.Clamp((long)stats.GetValueOrDefault(name) + value, int.MinValue, int.MaxValue);
        foreach (var node in nodes)
            foreach (var (name, value) in node.Stats)
                Add(name, value);

        List<string> notes = [];
        var data = global::Program.WorldOf(player).AccountData;
        string area = opening.Area.Id;
        int routeItems = 0;
        bool repeated = false;
        if (talents.Route)
        {
            var step = AscRoute.Open(AscCarryStore.Read(data.Get(AscCarryStore.Key)).Carry.Route, area);
            repeated = step.Repeated;
            routeItems = step.Items;
            if (step.Quantity != 0) Add(QuantityStat, step.Quantity);
            notes.Add(repeated ? "repeated on the Route" : $"Route +{step.Quantity}%");
        }

        // A unique map keeps its fixed modifiers: Terra Incognita does nothing for it.
        if (talents.Terra && slot.Rarity != ItemRarity.Unique)
        {
            int added;
            (mods, added) = AddRandomMods(player, opening, slot, mods, AscTuning.TerraExtraMods);
            Add(QuantityStat, AscTuning.TerraQuantityPerMod * mods.ExplicitMods.Count);
            notes.Add($"added {added} modifier(s), {mods.ExplicitMods.Count} in all");
        }

        double extend = talents.TradeWindsExtend ? AscWind.TradeWinds(mods.ExplicitMods.Count) : 0;
        if (talents.ShipsLog && !repeated) Add(ExtraShrinesStat, 1);

        ushort portal = opening.PortalVariation;
        if (talents.NoReturn)
        {
            // The portal count is read from the opening's stats after this event: make the total exactly one.
            int others = mods.Get(Stat.MapPortalLimit) - mods.Fragments.GetValueOrDefault(Stat.MapPortalLimit);
            mods = mods.WithFragmentStat(Stat.MapPortalLimit, AscTuning.NoReturnPortals - others);
            portal = _content.PortalVariation;
        }

        var content = opening.ContentData?.ToDictionary() ?? new Dictionary<string, string>(StringComparer.Ordinal);
        content[NodesKey] = string.Join('|', nodes.Select(n => n.Id));
        content[StatsKey] = FormatStats(stats);
        content[PlanKey] = new AscOpening(routeItems, extend, talents.ShipsLog && repeated).Write();
        // Everything is computed: change the request last, all of it or nothing.
        request.Opening = opening with { Mods = mods, ContentData = content, PortalVariation = portal };
        // The Route moves on only once the Map is really open.
        if (talents.Route)
            request.OnActivated.Add((who, _) =>
            {
                RecordRoute(who, area);
                return Task.CompletedTask;
            });
        _mod.Log($"{AscService.Who(player)}: {nodes[0].Ascendancy.Key} on {area}: {nodes.Count} node(s), " +
            $"stats [{content[StatsKey]}]{(notes.Count > 0 ? ", " + string.Join(", ", notes) : "")}");
    }

    void RecordRoute(Player player, string area)
    {
        try
        {
            global::Program.WorldOf(player).AccountData.Change(AscCarryStore.Key,
                current => AscCarryStore.Changed(current, carry => carry with { Route = AscRoute.Open(carry.Route, area).Route }));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _mod.Log($"{AscService.Who(player)}: the Route was not saved: {ex.Message}");
        }
    }

    /// <summary>GameHooks.MapAtlas: adds the stats the opener's nodes gave the run. Pure (it runs for the area stats and
    /// again for the shown stats).</summary>
    public static void OnMapAtlas(string? league, MapDevice.Run run, IReadOnlyList<AtlasPassives.Node> nodes, Dictionary<uint, int> atlas)
    {
        if (run.ContentData is not { } data || !data.TryGetValue(StatsKey, out string? text)) return;
        foreach (var (name, value) in ParseStats(text))
            if (global::Program.Stats.Key(name) is uint id)
                atlas[id] = (int)Math.Clamp((long)atlas.GetValueOrDefault(id) + value, int.MinValue, int.MaxValue);
        // Ship's Log on a Map of the Route: no shrines. The stat is a bit set, so the bit is set rather than added.
        if (data.TryGetValue(PlanKey, out string? plan) && AscOpening.Read(plan).NoShrines
            && ((atlas.GetValueOrDefault(Stat.MapDisableLeagues) + run.Mods.Get(Stat.MapDisableLeagues)) & AscTuning.ShrineLeagueBit) == 0)
            atlas[Stat.MapDisableLeagues] = atlas.GetValueOrDefault(Stat.MapDisableLeagues) + AscTuning.ShrineLeagueBit;
    }

    internal static string FormatStats(IReadOnlyDictionary<string, int> stats) =>
        string.Join(';', stats.Where(kv => kv.Value != 0).OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => $"{kv.Key}={kv.Value.ToString(CultureInfo.InvariantCulture)}"));

    /// <summary>Reads <see cref="FormatStats"/> output; malformed pairs are skipped (saved runs outlive versions).</summary>
    internal static IEnumerable<(string Name, int Value)> ParseStats(string? text)
    {
        if (string.IsNullOrEmpty(text)) yield break;
        foreach (string pair in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = pair.LastIndexOf('=');
            if (eq <= 0 || eq == pair.Length - 1) continue;
            if (int.TryParse(pair.AsSpan(eq + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value) && value != 0)
                yield return (pair[..eq], value);
        }
    }

    /// <summary>Rolls <paramref name="count"/> more explicit modifiers onto the map, as the Cartography Scarab of Risk
    /// does in the device.</summary>
    static (MapMods Mods, int Added) AddRandomMods(Player player, MapDevice.Opening opening, MapDevice.Slot slot, MapMods mods, int count)
    {
        if (global::Program.Items.ByHash(slot.TypeHash) is not { } mapType) return (mods, 0);
        var explicitMods = mods.ExplicitMods.ToList();
        var kinds = mods.ExplicitModKinds.ToList();
        var sum = mods.Stats.ToDictionary();
        var probe = ItemCatalog.Create(mapType) with { ItemLevel = (byte)Math.Clamp(opening.Area.Level, 1, 100), Rarity = ItemRarity.Rare };
        var rolled = global::Game.RollsFor(player).Roll(probe, ItemRarity.Rare, global::Game.AreaRng(player),
            shape: (count, Math.Max(1, (count + 1) / 2)));
        int added = 0;
        foreach (var mod in rolled.Mods.Where(m => m.Section == ModSection.Explicit).Take(count))
        {
            if (global::Program.Items.Mods.ByHash(mod.Hash) is not { } def) continue;
            var own = new Dictionary<uint, int>();
            for (int s = 0; s < def.Stats.Count && s < mod.Values.Count; s++)
            {
                if (mod.Values[s] == 0) continue;
                uint id = def.Stats[s].Id;
                own[id] = own.GetValueOrDefault(id) + mod.Values[s];
                sum[id] = sum.GetValueOrDefault(id) + mod.Values[s];
            }
            if (own.Count == 0) continue;
            explicitMods.Add(own);
            // Keep the kinds list parallel when it was (a flat opening may have none).
            if (kinds.Count == explicitMods.Count - 1) kinds.Add(def.GenerationType);
            added++;
        }
        return added == 0 ? (mods, 0) : (Rebuild(mods, sum, explicitMods, kinds), added);
    }

    static MapMods Rebuild(MapMods mods, IReadOnlyDictionary<uint, int> sum, IReadOnlyList<IReadOnlyDictionary<uint, int>> explicitMods,
        IReadOnlyList<int> kinds) => new(sum, mods.Quality)
    {
        ExplicitMods = explicitMods, ExplicitModKinds = kinds, Implicit = mods.Implicit, Fragments = mods.Fragments,
        FragmentCount = mods.FragmentCount, ScarabCount = mods.ScarabCount, ScarabKinds = mods.ScarabKinds,
        MapRarity = mods.MapRarity, Corrupted = mods.Corrupted, AtlasFamilies = mods.AtlasFamilies, ContentFlags = mods.ContentFlags,
    };
}
