using GameServer.Core.Protocol.Instance;
using GameServer.Modding;

namespace LocalExile.Mods.AtlasAscendancy;

/// <summary>
/// The monsters of a talent owner's Map: the beacons', the Feast's, Fair Wind's and Only the Strong's stats, and Marked
/// Prey's Void packs. Speed and "more" damage are a temporary stat source of this mod; "more" life scales the monster's
/// own maximum, so it can be taken back without knowing how that maximum was built.
/// </summary>
internal sealed partial class AscMap
{
    const double SweepSeconds = 0.5;

    static readonly uint BeaconDamageStat = Stat.Of("server_atlasascendancy_beacon_monster_damage_+%_final");
    static readonly uint StrongDamageStat = Stat.Of("server_atlasascendancy_rare_monster_damage_+%_final");

    /// <summary>What one monster has been given.</summary>
    sealed class Applied
    {
        public long Signature;
        public double LifeFactor = 1;
    }

    /// <summary>At once when what the Map asks of monsters changes; else only for new monsters, twice a second at most.</summary>
    void Sweep(Player player, Place place, double now)
    {
        var area = player.Area;
        var map = place.Map;
        if (map.MonsterState == place.SweptState
            && (area.MonstersVersion == place.SweptVersion || now < place.NextSweep)) return;
        place.SweptState = map.MonsterState;
        place.SweptVersion = area.MonstersVersion;
        place.NextSweep = now + SweepSeconds;

        var t = place.Talents;
        int speed = (t.FairWind && map.WindOver ? AscTuning.FairWindLateSpeed : 0)
            + (t.Feast && map.Feasting ? AscTuning.FeastMonsterSpeed : 0);
        int beacons = t.Triangulation ? map.Beacons : 0;
        if (speed == 0 && beacons == 0 && !t.OnlyStrong && !place.MonstersChanged) return;

        // Collected first: applying stats may change the table.
        foreach (var (id, monster) in area.Monsters)
            if (monster is { Hostile: true, Dead: false, Life: > 0 }) place.Scratch.Add((id, monster));
        foreach (var (id, monster) in place.Scratch)
            if (!Apply(player, place, id, monster, speed, beacons)) place.SweptVersion = -1;
        place.Scratch.Clear();
    }

    /// <summary>False when the monster could not take its stats yet.</summary>
    bool Apply(Player player, Place place, uint id, SpawnedMonster monster, int speed, int beacons)
    {
        bool strong = place.Talents.OnlyStrong && monster.Rarity == MonsterRarity.Rare;
        // Zero means the monster is as the game made it.
        long signature = speed * 10_000L + beacons * 10L + (strong ? 1 : 0);
        place.Monsters.TryGetValue(monster, out var applied);
        if ((applied?.Signature ?? 0) == signature) return true;

        if (signature == 0) global::Game.ClearMonsterTemporaryStats(player, id, monster, _monsterKey);
        else
        {
            var stats = new Dictionary<uint, int>();
            if (speed != 0)
            {
                stats[Stat.AttackSpeedPlusPct] = speed;
                stats[Stat.BaseCastSpeedPlusPct] = speed;
                stats[Stat.BaseMovementVelocityPlusPct] = speed;
            }
            if (beacons != 0) stats[BeaconDamageStat] = beacons * AscTuning.BeaconMonsterDamage;
            if (strong) stats[StrongDamageStat] = AscTuning.StrongRareDamage;
            if (!global::Game.SetMonsterTemporaryStats(player, id, monster, _monsterKey, stats)) return false;
        }

        double factor = (1 + beacons * AscTuning.BeaconMonsterLife / 100.0)
            * (strong ? 1 + AscTuning.StrongRareLife / 100.0 : 1);
        if (applied is null) place.Monsters.Add(monster, applied = new Applied());
        Scale(player.Area, id, monster, factor / applied.LifeFactor);
        applied.LifeFactor = factor;
        applied.Signature = signature;
        place.MonstersChanged = true;
        return true;
    }

    /// <summary>"More" maximum Life: the monster keeps the share of it that it has left.</summary>
    static void Scale(GameArea area, uint id, SpawnedMonster monster, double ratio)
    {
        uint before = monster.MaxLife;
        uint after = (uint)Math.Clamp(Math.Round(before * ratio), 1, int.MaxValue);
        if (after == before) return;
        monster.MaxLife = after;
        area.Stats.Set(id, Stat.MaximumLife, (int)after);
        if (monster.Life == 0) return;
        monster.Life = (uint)Math.Clamp(Math.Ceiling(monster.Life * (double)after / Math.Max(1u, before)), 1, after);
        area.Life.Changed(id, InstanceProtocol.LifeReasonHit);
    }

    /// <summary>Also for dormant monsters and an empty area, where no player can carry the change to a client.</summary>
    void UndoMonsters(GameArea area, Place place, Player? present)
    {
        foreach (var (monster, applied) in place.Monsters)
        {
            uint id = monster.ObjectId;
            if (monster.Dead || monster.Life == 0) continue;
            bool awake = ReferenceEquals(area.Monsters.GetValueOrDefault(id), monster);
            if (!awake && !ReferenceEquals(area.DormantMonsters.GetValueOrDefault(id), monster)) continue;
            if (present is null || !awake || !global::Game.ClearMonsterTemporaryStats(present, id, monster, _monsterKey))
                monster.RemoveTemporaryStats(_monsterKey);
            Scale(area, id, monster, 1 / applied.LifeFactor);
        }
        place.Monsters.Clear();
    }

    // ----- Marked Prey -----

    void Packs(Player player, Place place, ref List<Task>? sends)
    {
        var map = place.Map;
        if (map.Leader != 0 && map.Elapsed >= map.LeaderUntil) Devour(player, place, ref sends);
        if (map.Packs >= AscTuning.PackMax || map.Elapsed < map.NextPack) return;
        map.NextPack = map.Elapsed + AscTuning.PackSeconds;
        map.Packs++;
        Gather(ref sends, SpawnPack(player, place));
    }

    /// <summary>The talent owner while alive in this area, else whoever's frame this is.</summary>
    static Player Hunted(Player ticking, MapDevice.Run run)
    {
        foreach (var peer in ticking.Frames.Players())
            if (!peer.Closed && !peer.LeavingArea && peer.PlayerLife > 0 && IsOwner(peer, run)
                && ReferenceEquals(peer.Instance, ticking.Instance)) return peer;
        return ticking;
    }

    /// <summary>A random cell 6 to 12 metres from <paramref name="at"/> that the arrival walks to.</summary>
    static (int X, int Y)? Around(List<(int X, int Y)> cells, (int X, int Y) at)
    {
        (int X, int Y)? picked = null;
        int seen = 0;
        foreach (var (x, y) in cells)
            if (Within(x, y, at.X, at.Y, AscTuning.PackFar) && !Within(x, y, at.X, at.Y, AscTuning.PackNear)
                && Random.Shared.Next(++seen) == 0) picked = (x, y);
        return picked;
    }

    async Task SpawnPack(Player player, Place place)
    {
        var hunted = Hunted(player, place.Run);
        var at = hunted.Walk.Position(global::Game.AreaTime(hunted));
        var world = global::Program.WorldOf(player);
        if ((Around(Cells(player, place), at) ?? world.FindOpenSpot(at, AscTuning.PackNear, AscTuning.PackFar)) is not { } spot)
        {
            Log(player, place, "no room for a Void pack");
            return;
        }
        var area = player.Area;
        // Every spawn starts here, on the area's thread, before the first one is awaited.
        var leader = world.SpawnMonsterAsync(_content.LeaderQuery, spot.X, spot.Y,
            new MonsterSpawnOptions(Rarity: MonsterRarity.Rare, Name: AscTuning.LeaderName,
                ExtraStats: [(Stat.BaseMovementVelocityPlusPct, -AscTuning.LeaderSlow)]));
        int hounds = Random.Shared.Next(AscTuning.HoundsMin, AscTuning.HoundsMax + 1);
        var pack = new List<Task<uint?>> { leader };
        var taken = new List<(int X, int Y)> { spot };
        for (int i = 0; i <= hounds; i++)
        {
            var next = world.FindOpenSpot(spot, 4, 30, taken, 6) ?? spot;
            taken.Add(next);
            pack.Add(world.SpawnMonsterAsync(i < hounds ? _content.HoundQuery : _content.WatcherQuery, next.X, next.Y));
        }
        await Task.WhenAll(pack);
        if (await leader is not { } id)
        {
            Log(player, place, $"the Void pack leader (monster variety {_content.LeaderQuery}) did not spawn");
            return;
        }
        area.Defer(_ =>
        {
            var map = place.Map;
            map.Leader = id;
            map.LeaderUntil = map.Elapsed + AscTuning.LeaderSeconds;
        });
        Log(player, place, $"a Void pack of {pack.Count} at ({spot.X}, {spot.Y})");
    }

    /// <summary>The leader outlived its time: it takes five charges and is gone, without loot.</summary>
    void Devour(Player player, Place place, ref List<Task>? sends)
    {
        var area = player.Area;
        var map = place.Map;
        uint id = map.Leader;
        map.Leader = 0;
        if (!area.Monsters.TryGetValue(id, out var leader) || leader.Dead || leader.Life == 0) return;
        Spend(place, AscTuning.DevouredHunger);
        area.Monsters.Remove(id);
        leader.Dead = true;
        leader.Life = 0;
        ++leader.ActionGeneration;
        player.Instance?.World.MonsterOrigins.TryRemove(id, out _);
        Gather(ref sends, global::Game.SendWorldRemoval(player, id, $"0x02bd atlasascendancy: the Void pack leader 0x{id:x} leaves"));
        Log(player, place, $"the Void pack leader devoured Void Hunger, {map.Charges} charge(s) left");
    }
}
