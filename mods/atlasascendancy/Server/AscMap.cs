using System.Runtime.CompilerServices;
using GameServer.Core.Protocol.Instance;
using GameServer.Modding;

namespace LocalExile.Mods.AtlasAscendancy;

/// <summary>
/// A talent owner's Map while it is played: Fair Wind, Void Hunger and the Feast, the Survey Beacons and Void Tears, the
/// drops and kills, and the stats of everyone in it (<c>AscMonsters.cs</c> has the monsters and the Void packs). One
/// Map is one area: its running state is plain values in the area's own stores, so it lasts as long as the instance and
/// outlives a hot reload. What this instance puts into the game (buffs, monster stats, effect objects) it takes back on
/// Dispose. A Map that no talent owner opened, and every side area, costs one lookup per player per frame.
/// </summary>
internal sealed partial class AscMap : IDisposable
{
    const double StepSeconds = 0.2, MaxStepSeconds = 1;

    readonly IModContext _mod;
    readonly AscDefinitions _defs;
    readonly AscClient _client;
    readonly AscContent _content;
    readonly ConditionalWeakTable<GameArea, Place> _places = new();
    readonly ConditionalWeakTable<Player, Seen> _seen = new();
    readonly ConditionalWeakTable<MapDevice.Run, object> _completed = new();
    // This instance's player stat buffs and monster stat source; a reload makes new ones, so neither removes the other's.
    readonly object _owner = new();
    readonly string _monsterKey = "atlasascendancy." + Guid.NewGuid().ToString("N")[..8];
    readonly IDisposable _moreDamage, _damageTaken;
    volatile bool _disposed;

    public AscMap(IModContext mod, AscDefinitions defs, AscClient client, AscContent content)
    {
        _mod = mod;
        _defs = defs;
        _client = client;
        _content = content;
        // "More" damage of monsters (the beacons', Only the Strong's) and "more" damage taken by players (charges).
        _moreDamage = MonsterModEffects.HandOverMore([], [BeaconDamageStat, StrongDamageStat]);
        _damageTaken = IncomingResourceDefences.HandOverFinalTaken([Stat.DamageTakenPlusPctFinalFromCustomLeague]);
    }

    sealed class Place
    {
        public required MapDevice.Run Run { get; init; }
        public required AscTalents Talents { get; init; }
        public required AscOpening Opening { get; init; }
        public required Dictionary<string, double> Bag { get; init; }
        /// <summary><see cref="AscBeacon"/> entries.</summary>
        public required List<double[]> Beacons { get; init; }
        /// <summary><see cref="AscTear"/> entries.</summary>
        public required List<double[]> Tears { get; init; }
        public AscLedger Map => new(Bag);

        /// <summary>Walkable, reachable cells on a coarse grid; found once, when first needed.</summary>
        public List<(int X, int Y)>? Cells;
        public int SweptState = -1, SweptVersion = -1;
        public double NextSweep;
        public readonly ConditionalWeakTable<SpawnedMonster, Applied> Monsters = new();
        public bool MonstersChanged;
        public readonly List<(uint Id, SpawnedMonster Monster)> Scratch = [];
        public readonly HashSet<uint> Buffed = [];
    }

    /// <summary>What one connection was last given.</summary>
    sealed class Seen
    {
        public GameArea? Area;
        public long? Buffs;
        public double BuffedAt;
        public bool Synced;
        public (int Charges, int Max, bool Feast)? Hud;
        public long HudAt;
    }

    /// <summary>The run of the Map <paramref name="player"/> is in, when a talent owner opened it; else null.</summary>
    public static MapDevice.Run? RunOf(Player player) =>
        global::Game.MapRunOf(player) is { ContentData: { } data } run && data.ContainsKey(AscEffects.PlanKey) ? run : null;

    static bool IsOwner(Player player, MapDevice.Run run) =>
        string.Equals(AscService.Who(player), run.Owner, StringComparison.Ordinal);

    AscTalents TalentsOf(MapDevice.Run run) => AscTalents.From((run.ContentData?.GetValueOrDefault(AscEffects.NodesKey) ?? "")
        .Split('|', StringSplitOptions.RemoveEmptyEntries).Select(_defs.NodeById).OfType<AscNode>().ToList());

    Place PlaceOf(GameArea area, MapDevice.Run run)
    {
        if (_places.TryGetValue(area, out var place) && ReferenceEquals(place.Run, run)) return place;
        var first = new EntityId(0);
        place = new Place
        {
            Run = run,
            Talents = TalentsOf(run),
            Opening = AscOpening.Read(run.ContentData?.GetValueOrDefault(AscEffects.PlanKey)),
            Bag = area.Store<Dictionary<string, double>>("atlasascendancy.map").GetOrAdd(first, _ => new(StringComparer.Ordinal)),
            Beacons = area.Store<List<double[]>>("atlasascendancy.beacons").GetOrAdd(first, _ => []),
            Tears = area.Store<List<double[]>>("atlasascendancy.tears").GetOrAdd(first, _ => []),
        };
        _places.AddOrUpdate(area, place);
        return place;
    }

    void Log(Player player, Place place, string text) =>
        _mod.Log($"{AscService.Who(player)}: {place.Run.Area.Id}: {text}");

    static void Gather(ref List<Task>? sends, Task send)
    {
        if (!send.IsCompletedSuccessfully) (sends ??= []).Add(send);
    }

    /// <summary>One frame of one player. Every change to the Map's state happens before the first send is awaited.</summary>
    public Task Tick(Player player)
    {
        if (_disposed || RunOf(player) is not { } run) return Task.CompletedTask;
        var area = player.Area;
        var place = PlaceOf(area, run);
        var seen = _seen.GetValue(player, static _ => new Seen());
        if (!ReferenceEquals(seen.Area, area))
        {
            seen.Area = area;
            seen.Buffs = null;
            seen.Synced = false;
            seen.Hud = null;
        }
        var t = place.Talents;
        if (!seen.Synced)
        {
            seen.Synced = true;
            if (t.Endless && IsOwner(player, run)) Sync(player, place);
        }
        if (player.Paused) return Task.CompletedTask;

        List<Task>? sends = null;
        double now = area.Time;
        var map = place.Map;
        if (!map.Started || now - map.Time >= StepSeconds) Advance(player, place, now, ref sends);
        bool alive = player.PlayerLife > 0;
        bool inTear = false;
        if (alive && (t.Triangulation || t.VoidTears))
        {
            var at = player.Walk.Position(global::Game.AreaTime(player));
            if (t.Triangulation) Light(player, place, at, now, ref sends);
            inTear = t.VoidTears && InTear(place, at.X, at.Y, now, 0);
        }
        if (t.Hunger)
        {
            Buff(player, place, seen, inTear, now);
            Gather(ref sends, Hud(player, place, seen));
        }
        return sends is null ? Task.CompletedTask : Task.WhenAll(sends);
    }

    /// <summary>The Map's own time passes (it stands still while nobody is in it).</summary>
    void Advance(Player player, Place place, double now, ref List<Task>? sends)
    {
        var t = place.Talents;
        var map = place.Map;
        if (!map.Started)
        {
            map.Started = true;
            map.Time = now;
            map.NextPack = AscTuning.PackSeconds;
        }
        double seconds = Math.Clamp(now - map.Time, 0, MaxStepSeconds);
        map.Time = now;
        map.Elapsed += seconds;

        if (AscWind.Tick(map, t, place.Opening.FairExtend))
        {
            map.MonsterState++;
            Log(player, place, $"Fair Wind died down after {map.Elapsed:0} s");
        }
        bool feasting = map.Feasting;
        if (AscHunger.Tick(map, t, seconds))
        {
            Log(player, place, "a Feast starts");
            if (t.Endless) Spent(place);
        }
        if (feasting != map.Feasting) map.MonsterState++;

        for (int i = place.Tears.Count - 1; i >= 0; i--)
        {
            var tear = place.Tears[i];
            if (AscTear.Phase(tear[AscTear.Until], now, _content.Tear) is { } phase)
            {
                Present(player, tear, AscTear.Object, AscTear.Shown, _content.Tear ? AscOwnContent.Tear : null,
                    AscTuning.TearEffect, (int)tear[AscTear.X], (int)tear[AscTear.Y], phase, ref sends);
                continue;
            }
            Gather(ref sends, Hide(player, tear, AscTear.Object));
            place.Tears.RemoveAt(i);
        }

        if (t.Triangulation)
        {
            if (!map.BeaconsPlaced) PlaceBeacons(player, place);
            foreach (var beacon in place.Beacons)
                // The own beacon stays and shows that it is lit; the stock marker goes.
                if (_content.Beacon || beacon[AscBeacon.Lit] == 0)
                    Present(player, beacon, AscBeacon.Object, AscBeacon.Shown, _content.Beacon ? AscOwnContent.Beacon : null,
                        AscTuning.BeaconEffect, (int)beacon[AscBeacon.X], (int)beacon[AscBeacon.Y],
                        AscBeacon.Phase(beacon, now), ref sends);
        }

        if (t.MarkedPrey) Packs(player, place, ref sends);
        Sweep(player, place, now);
    }

    void PlaceBeacons(Player player, Place place)
    {
        if (player.Layout.Walkable is null) return;
        var map = place.Map;
        map.BeaconsPlaced = true;
        var cells = Cells(player, place);
        foreach (var (x, y) in AscBeacon.Spread(cells, player.Layout.Anchor, AscTuning.Beacons))
            place.Beacons.Add(AscBeacon.At(x, y));
        Log(player, place, place.Beacons.Count == 0
            ? "no room for Survey Beacons (the area has no walk map)"
            : $"Survey Beacons at {string.Join(", ", place.Beacons.Select(b => $"({b[AscBeacon.X]:0}, {b[AscBeacon.Y]:0})"))}");
    }

    /// <summary>Every 8th walkable cell the arrival walks to, outside prepared sub-areas.</summary>
    static List<(int X, int Y)> Cells(Player player, Place place)
    {
        if (place.Cells is { } known) return known;
        var cells = new List<(int X, int Y)>();
        var layout = player.Layout;
        if (layout.Walkable is { } walkable
            && (AreaPopulation.Reachable(layout.GridW, layout.GridH, walkable, layout.Anchor)
                ?? AreaPopulation.Reachable(layout.GridW, layout.GridH, walkable,
                    player.Walk.Position(global::Game.AreaTime(player)))) is { } reach)
            for (int y = 4; y < layout.GridH - 4; y += 8)
                for (int x = 4; x < layout.GridW - 4; x += 8)
                    if (reach[y * layout.GridW + x] && layout.WalkableFor(x, y, 3) && !layout.InFeatureArea(x, y))
                        cells.Add((x, y));
        return place.Cells = cells;
    }

    /// <summary>A player stands next to beacons: two seconds light one.</summary>
    void Light(Player player, Place place, (int X, int Y) at, double now, ref List<Task>? sends)
    {
        var beacons = place.Beacons;
        for (int i = 0; i < beacons.Count; i++)
        {
            var beacon = beacons[i];
            if (beacon[AscBeacon.Lit] != 0 || !Within(at.X, at.Y, beacon[AscBeacon.X], beacon[AscBeacon.Y], AscTuning.BeaconRadius)
                || !AscBeacon.Near(beacon, now)) continue;
            var map = place.Map;
            map.Beacons++;
            map.MonsterState++;
            AscWind.BeaconLit(map, place.Talents);
            if (!_content.Beacon) Gather(ref sends, Hide(player, beacon, AscBeacon.Object));
            Log(player, place, $"Survey Beacon lit ({map.Beacons} of {beacons.Count})");
        }
    }

    static bool Within(double ax, double ay, double bx, double by, double radius) =>
        (ax - bx) * (ax - bx) + (ay - by) * (ay - by) <= radius * radius;

    static bool InTear(Place place, int x, int y, double now, uint victim)
    {
        var tears = place.Tears;
        for (int i = 0; i < tears.Count; i++)
        {
            var tear = tears[i];
            // The monster that left a tear did not die inside it.
            if (now < tear[AscTear.Until] && (victim == 0 || (uint)tear[AscTear.Source] != victim)
                && Within(x, y, tear[AscTear.X], tear[AscTear.Y], AscTuning.TearRadius)) return true;
        }
        return false;
    }

    /// <summary>Puts a beacon's or tear's object into the area if it has none, and moves the own object to
    /// <paramref name="phase"/>. Without the own model a stock effect stands there and has no phases.</summary>
    static void Present(Player player, double[] entry, int index, int shown, AscOwnObject? own, string stock,
        int x, int y, int phase, ref List<Task>? sends)
    {
        var type = own is null ? null : ObjectTypes.FindOverlay(own.Path);
        if (entry[index] == 0)
        {
            uint created = player.TakeObjectId();
            entry[index] = created;
            entry[shown] = 0;
            if (type is null)
            {
                var effect = new EffectObject(x, y, stock) { Flags0 = EffectObject.FixedRotation };
                Gather(ref sends, global::Game.SendWorldCreate(player, created, () => global::Game.CreateEffectObject(created, effect),
                    $"0x02bb atlasascendancy effect 0x{created:x} at ({x}, {y})", awaitBirth: false));
            }
            else
                Gather(ref sends, global::Game.SendWorldCreate(player, created, () => Created(created, type, x, y, 0),
                    $"0x02bb atlasascendancy {own!.Key} 0x{created:x} at ({x}, {y})", wake: true, awaitBirth: false));
        }
        if (type is null || (int)entry[shown] == phase) return;
        entry[shown] = phase;
        uint id = (uint)entry[index];
        byte component = (byte)Array.IndexOf(own!.Components, "StateMachine");
        Gather(ref sends, global::Game.SendWorldRecord(player, id,
            InstanceEntities.StateMachineUpdate(id, component, type.StateMachine!.Set("phase", phase)),
            $"0x02bc atlasascendancy {own.Key} 0x{id:x} phase {phase}"));
        // Whoever comes later is given the object as it is now.
        player.Area.Objects.ReplaceCreate(id, Created(id, type, x, y, phase));
    }

    static byte[] Created(uint id, ObjectTypes.TypeOverlay type, int x, int y, int phase) =>
        InstanceEntities.CreateObject(id, InstanceEntities.ObjectTypeHash(type.Type),
            new QuestObject(x, y, type.Components) { Awake = true, StateMachine = type.StateMachine!.Set("phase", phase) }.Blob());
    static Task Hide(Player player, double[] entry, int index)
    {
        uint id = (uint)entry[index];
        if (id == 0) return Task.CompletedTask;
        entry[index] = 0;
        return global::Game.SendWorldRemoval(player, id, $"0x02bd atlasascendancy effect 0x{id:x}");
    }

    /// <summary>What charges and tears do to a player, as one stat buff, replaced only when it changes.</summary>
    void Buff(Player player, Place place, Seen seen, bool inTear, double now)
    {
        var t = place.Talents;
        int charges = place.Map.Charges;
        int taken = AscHunger.DamageTaken(t, charges);
        int recovery = AscHunger.Recovery(t, charges);
        bool noRegeneration = AscHunger.NoRegeneration(t, charges);
        // Zero means there is nothing to apply.
        long signature = taken * 1_000_000L - recovery * 10L + (noRegeneration ? 2 : 0) + (inTear ? 1 : 0);
        var area = player.Area;
        var entity = new EntityId(player.Id);
        // Set again if the area lost it (a buff applies on the next frame, hence the second's grace).
        if (seen.Buffs == signature && (signature == 0 || now - seen.BuffedAt < 1 || area.StatBuff(entity, _owner) is not null)) return;
        seen.Buffs = signature;
        seen.BuffedAt = now;
        if (signature == 0)
        {
            area.RemoveStatBuff(entity, _owner);
            place.Buffed.Remove(player.Id);
            return;
        }
        var stats = new Dictionary<uint, int>();
        if (taken != 0) stats[Stat.DamageTakenPlusPctFinalFromCustomLeague] = taken;
        if (recovery != 0)
        {
            stats[Stat.LifeRecoverySpeedPlusPctFinalFromMap] = recovery;
            stats[Stat.EnergyShieldRecoverySpeedPlusPctFinalFromMap] = recovery;
        }
        if (noRegeneration) stats[Stat.NoLifeRegeneration] = 1;
        if (inTear)
        {
            stats[Stat.ActionSpeedMinusPct] = AscTuning.TearSlow;
            stats[Stat.LifeDegenerationPctPerMinuteNotInGrace] = AscTuning.TearLifeLossPercentPerSecond * 60;
        }
        area.SetStatBuff(entity, _owner, stats);
        place.Buffed.Add(player.Id);
    }

    /// <summary>The vessel of a client half that has spoken on this connection.</summary>
    Task Hud(Player player, Place place, Seen seen)
    {
        if (!_client.HasClient(player)) return Task.CompletedTask;
        var map = place.Map;
        var value = (map.Charges, AscHunger.Max(place.Talents), map.Feasting);
        if (seen.Hud == value) return Task.CompletedTask;
        long tick = Environment.TickCount64;
        if (tick - seen.HudAt < 200) return Task.CompletedTask;
        seen.Hud = value;
        seen.HudAt = tick;
        return _client.SendHunger(player, value.Charges, value.Item2, value.Feasting, (int)Math.Ceiling(map.FeastLeft));
    }

    /// <summary>GameEvents.Kill: charges, the Feast and Void Tears. The party's kills count.</summary>
    public void OnKill(KillContext kill)
    {
        var player = kill.Player;
        if (_disposed || RunOf(player) is not { } run) return;
        var place = PlaceOf(player.Area, run);
        var t = place.Talents;
        if (!t.Hunger) return;
        var monster = kill.Monster;
        var map = place.Map;
        int gain = monster.Rarity switch
        {
            MonsterRarity.Rare => AscTuning.HungerPerRare,
            MonsterRarity.Unique => AscTuning.HungerPerUnique,
            _ => 0,
        };
        if (map.Leader != 0 && monster.ObjectId == map.Leader)
        {
            map.Leader = 0;
            gain = AscTuning.LeaderHunger;
        }
        if (gain == 0) return;
        bool tear = monster.Rarity == MonsterRarity.Rare && AscHunger.Tears(t, map.Charges, Random.Shared.Next(100));
        if (AscHunger.Kill(map, t, gain))
        {
            map.MonsterState++;
            Log(player, place, "a Feast starts");
        }
        if (!tear) return;
        Spend(place, AscTuning.TearCost);
        // The next step of the area shows it, on the area's frame, so everyone in the Map sees it.
        place.Tears.Add(AscTear.At(kill.At.X, kill.At.Y, player.Area.Time + AscTuning.TearSeconds, monster.ObjectId));
        Log(player, place, $"a Void Tear at ({kill.At.X}, {kill.At.Y}), {map.Charges} charge(s) left");
    }

    /// <summary>GameEvents.Drops: every "more / less Items" of both ascendancies, added up and applied once.</summary>
    public void OnDrop(DropRoll drop)
    {
        var player = drop.Player;
        if (_disposed || RunOf(player) is not { } run) return;
        var place = PlaceOf(player.Area, run);
        var t = place.Talents;
        var victim = drop.Monster;
        if (t.OnlyStrong && victim.Rarity == MonsterRarity.Normal)
        {
            drop.Cancel = true;
            return;
        }
        var map = place.Map;
        bool inTear = t.VoidTears && InTear(place, victim.X, victim.Y, player.Area.Time, victim.ObjectId);
        int sum = AscItems.Sum(t, place.Opening.RouteItems, map.WindOver, map.Beacons, map.Charges, map.Feasting,
            victim.Rarity == MonsterRarity.Rare, inTear);
        if (sum != 0) drop.Quantity *= AscItems.Factor(sum);
    }

    // ----- Endless Hunger: the charges live in the owner's save between Maps -----

    static Player? Online(string name)
    {
        foreach (var (player, _) in global::Program.InGame)
            if (!player.Closed && string.Equals(AscService.Who(player), name, StringComparison.Ordinal)) return player;
        return null;
    }

    void ChangeCarry(Player player, Func<AscCarry, AscCarry> change)
    {
        try
        {
            global::Program.WorldOf(player).AccountData.Change(AscCarryStore.Key, current => AscCarryStore.Changed(current, change));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _mod.Log($"{AscService.Who(player)}: Void Hunger was not saved: {ex.Message}");
        }
    }

    static AscCarry CarryOf(Player player) =>
        AscCarryStore.Read(global::Program.WorldOf(player).AccountData.Get(AscCarryStore.Key)).Carry;

    /// <summary>The Feast eats everything: saved as it starts, so leaving the Map does not give the charges back.</summary>
    void Spent(Place place)
    {
        if (Online(place.Run.Owner) is { } owner) ChangeCarry(owner, c => c with { Charges = 0 });
        else
        {
            var map = place.Map;
            map.Unsaved = true;
        }
    }

    /// <summary>A price paid in charges (a Void Tear, a devouring leader).</summary>
    void Spend(Place place, int amount)
    {
        var map = place.Map;
        if (map.Feasting) return;
        AscHunger.Lose(map, amount);
        if (!place.Talents.Endless) return;
        if (Online(place.Run.Owner) is { } owner)
            ChangeCarry(owner, c => c with { Charges = Math.Max(0, c.Charges - amount) });
        else map.Unsaved = true;
    }

    /// <summary>The owner is (back) in the Map: take the saved charges, or save what changed while they were away.</summary>
    void Sync(Player owner, Place place)
    {
        var map = place.Map;
        if (map.Unsaved)
        {
            int left = map.Feasting ? 0 : map.Charges;
            map.Unsaved = false;
            ChangeCarry(owner, c => c with { Charges = left });
            return;
        }
        if (map.Feasting) return;
        map.Charges = Math.Min(AscHunger.Max(place.Talents), CarryOf(owner).Charges);
    }

    /// <summary>GameEvents.PlayerDied: a death burns what its player carries.</summary>
    public Task OnDeath(Player player)
    {
        if (_disposed) return Task.CompletedTask;
        if (CarryOf(player).Charges > 0) ChangeCarry(player, c => c with { Charges = 0 });
        if (RunOf(player) is { } run && IsOwner(player, run))
        {
            var area = player.Area;
            // The area's state is changed on its own frame only.
            area.Defer(_ =>
            {
                var place = PlaceOf(area, run);
                if (!place.Talents.Endless) return;
                var map = place.Map;
                if (map.Feasting) map.MonsterState++;
                AscHunger.Burn(map);
                map.Unsaved = false;
                Log(player, place, "death burned the Void Hunger");
            });
        }
        return Task.CompletedTask;
    }

    /// <summary>GameEvents.MapCompleted: one charge for the owner of an Endless Hunger Map, once per run.</summary>
    public void OnMapCompleted(Player player)
    {
        if (_disposed || player.Instance?.Map is not { } run || run.ContentData?.ContainsKey(AscEffects.PlanKey) != true
            || !IsOwner(player, run)) return;
        var talents = TalentsOf(run);
        if (!talents.Endless || !_completed.TryAdd(run, this)) return;
        ChangeCarry(player, c => c with { Charges = AscHunger.Complete(c.Charges, talents) });
        int charges = CarryOf(player).Charges;
        // Shown right away when the owner stands in the Map itself.
        if (ReferenceEquals(RunOf(player), run))
        {
            var area = player.Area;
            area.Defer(_ =>
            {
                var map = PlaceOf(area, run).Map;
                map.Completed = true;
                if (!map.Feasting) map.Charges = charges;
            });
        }
        _mod.Log($"{AscService.Who(player)}: {run.Area.Id} completed, {charges} Void Hunger carried");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var (area, place) in _places)
        {
            var (where, what) = (area, place);
            where.Defer(_ => Undo(where, what));
        }
        _moreDamage.Dispose();
        _damageTaken.Dispose();
    }

    /// <summary>Takes back what this instance put into an area. Beacons and tears stay in the area's stores: a newly
    /// loaded instance shows them again, or keeps the objects that nobody was there to have removed.</summary>
    void Undo(GameArea area, Place place)
    {
        foreach (uint player in place.Buffed) area.RemoveStatBuff(new EntityId(player), _owner);
        place.Buffed.Clear();
        var present = SomeoneIn(area);
        UndoMonsters(area, place, present);
        if (present is null) return;
        foreach (var beacon in place.Beacons) _ = Hide(present, beacon, AscBeacon.Object);
        foreach (var tear in place.Tears) _ = Hide(present, tear, AscTear.Object);
    }

    static Player? SomeoneIn(GameArea area)
    {
        foreach (var (player, _) in global::Program.InGame)
            if (!player.Closed && !player.LeavingArea && ReferenceEquals(player.Area, area)) return player;
        return null;
    }
}
