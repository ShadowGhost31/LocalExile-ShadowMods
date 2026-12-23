using GameServer.Core.Protocol.Instance;
using GameServer.Modding;

namespace LocalExile.Mods.AtlasAscendancy;

/// <summary>Registers what the server needs to run the own models that the merged content has. Every registration is
/// owned by the mod, so an unload or hot reload takes it back before the next instance registers again.</summary>
internal static class AscContentHost
{
    public static AscContent Register(IModContext mod)
    {
        string owner = mod.Manifest.Id;
        var found = AscContent.Find(static (table, key) => MergedContentSnapshot.Current?.Map.Find(table, key) is not null);
        var usable = new AscContent(
            found.Devourer && Monster(mod, owner, AscOwnContent.Devourer),
            found.Hound && Monster(mod, owner, AscOwnContent.Hound),
            found.Watcher && Monster(mod, owner, AscOwnContent.Watcher),
            found.Portal,
            found.Tear && Object(owner, AscOwnContent.Tear),
            found.Beacon && Object(owner, AscOwnContent.Beacon));
        mod.Log(usable.ToString());
        return usable;
    }

    static bool Monster(IModContext mod, string owner, AscOwnMonster own)
    {
        if (global::Game.Monsters.Find(own.Id) is not { } variety
            || !string.Equals(variety.Id, own.Id, StringComparison.OrdinalIgnoreCase))
        {
            mod.Log($"{own.Id} is in the merged content but not in the monster catalog: using a stock monster");
            return false;
        }
        // The Id has no type in object_types, so the catalog loads it without components and could not spawn it. The
        // client's .ot is a plain Metadata/Monsters/Monster: these are that type's components and Life data.
        MonsterCatalog.RegisterOverlay(owner, variety with
        {
            Components = MonsterObject.BaseComponents,
            LifeData = new(true, false, false),
            Chain = ["Metadata/Monsters/Monster"],
            SlowAnimationsGoToIdle = true,
            TakeHitClips = [new HitAnimation(own.TakeHit, own.TakeHitSeconds)],
            EmergeClip = new HitAnimation(own.Emerge, own.EmergeSeconds),
            CorpseUnblockDelayMs = AscOwnContent.CorpseUnblockMs,
        });
        foreach (var (pool, clips) in own.Pools)
            SkillCatalog.RegisterMonsterClips(owner, own.Id, pool,
                [.. clips.Select(c => new SkillCatalog.MonsterClipContact(c.Animation, (uint)c.Index, c.LengthMs, c.ContactMs, null))]);
        if (global::Game.Monsters.Find(own.Id) is { Supported: true }) return true;
        mod.Log($"{own.Id} cannot be serialized: using a stock monster");
        return false;
    }

    static bool Object(string owner, AscOwnObject own)
    {
        ObjectTypes.RegisterOverlay(owner, new ObjectTypes.TypeOverlay(own.Path, own.Components,
            new StateMachineData([0], 0, ["phase"]), ObjectSize: own.ObjectSize, Blocking: false));
        return true;
    }
}
