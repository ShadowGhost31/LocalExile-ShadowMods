namespace LocalExile.Mods.AtlasAscendancy;

/// <summary>One clip of an own monster's attack pool, as its <c>.act</c> lists it.</summary>
public readonly record struct AscClip(string Animation, int Index, int LengthMs, int ContactMs);

/// <summary>An own monster of the client data: its row's patch key, its Id and the clip timing of its rig.</summary>
public sealed record AscOwnMonster(string Key, string Id, int TakeHit, double TakeHitSeconds, int Emerge, double EmergeSeconds,
    IReadOnlyList<(string Pool, AscClip[] Clips)> Pools);

/// <summary>An own world object with phases: its row's patch key, path and server-read components.</summary>
public sealed record AscOwnObject(string Key, string Path, string[] Components, int ObjectSize);

/// <summary>The models the client half brings (their rows are in <c>client-assets/patches</c>).</summary>
public static class AscOwnContent
{
    public const string MonsterTable = "MonsterVarieties", ObjectTable = "MiscObjects",
        PortalTable = "MicrotransactionPortalVariations";
    public const string PortalKey = "AtlasAsc_OneWayPortal";
    /// <summary>The <c>Index</c> column of the portal row, which the portal packet carries (not its row number).</summary>
    public const ushort PortalVariation = 316;
    public const int CorpseUnblockMs = 150;

    const string Monsters = "Metadata/Monsters/Mods/atlasascendancy/", Effects = "Metadata/Effects/Mods/atlasascendancy/";

    static readonly AscClip DevourerAttack = new("attack", 2, 1200, 520), Devour = new("devour", 4, 2400, 1000),
        Slam = new("slam", 3, 1600, 780), HoundAttack = new("attack", 2, 900, 400), Claw = new("claw", 3, 1000, 480),
        WatcherAttack = new("attack", 2, 1000, 460), Cast = new("cast", 3, 1400, 800);

    public static readonly AscOwnMonster Devourer = new("AtlasAsc_VoidDevourer", Monsters + "VoidDevourer", 5, 0.5, 7, 1.8,
    [
        ("Melee", [DevourerAttack]), ("SpellProjectile", [Devour]), ("SpellProjectileFire", [Devour]),
        ("SpellAreaOfEffect", [Slam]), ("SpellAreaOfEffectFire", [Slam]), ("DodgeForward", [Slam]),
    ]);

    public static readonly AscOwnMonster Hound = new("AtlasAsc_VoidHound", Monsters + "VoidHound", 4, 0.4, 6, 1.0,
    [
        ("Melee", [HoundAttack, Claw]), ("SpellProjectile", [HoundAttack]), ("SpellProjectileFire", [HoundAttack]),
        ("SpellAreaOfEffect", [Claw]), ("SpellAreaOfEffectFire", [Claw]), ("DodgeForward", [Claw]),
    ]);

    public static readonly AscOwnMonster Watcher = new("AtlasAsc_VoidWatcher", Monsters + "VoidWatcher", 4, 0.4, 6, 1.2,
    [
        ("Melee", [WatcherAttack]), ("SpellProjectile", [Cast]), ("SpellProjectileFire", [Cast]),
        ("SpellAreaOfEffect", [Cast]), ("SpellAreaOfEffectFire", [Cast]),
    ]);

    public static readonly AscOwnObject Tear = new("AtlasAsc_VoidTear", Effects + "VoidTear",
        ["Positioned", "BaseEvents", "Animated", "StateMachine"], 0);

    public static readonly AscOwnObject Beacon = new("AtlasAsc_SurveyBeacon", Effects + "SurveyBeacon",
        ["Positioned", "BaseEvents", "Animated", "MinimapIcon", "StateMachine"], 1);
}

/// <summary>Which of the own models the running server has. Each key is checked on its own; what is missing is played
/// by stock content, so the server half works without the client data.</summary>
public sealed record AscContent(bool Devourer, bool Hound, bool Watcher, bool Portal, bool Tear, bool Beacon)
{
    public static readonly AscContent Stock = new(false, false, false, false, false, false);

    /// <param name="present">Whether the merged content has the row of this table and patch key.</param>
    public static AscContent Find(Func<string, string, bool> present) => new(
        present(AscOwnContent.MonsterTable, AscOwnContent.Devourer.Key),
        present(AscOwnContent.MonsterTable, AscOwnContent.Hound.Key),
        present(AscOwnContent.MonsterTable, AscOwnContent.Watcher.Key),
        present(AscOwnContent.PortalTable, AscOwnContent.PortalKey),
        present(AscOwnContent.ObjectTable, AscOwnContent.Tear.Key),
        present(AscOwnContent.ObjectTable, AscOwnContent.Beacon.Key));

    public string LeaderQuery => Devourer ? AscOwnContent.Devourer.Id : AscTuning.LeaderVariety;
    public string HoundQuery => Hound ? AscOwnContent.Hound.Id : AscTuning.HoundVariety;
    public string WatcherQuery => Watcher ? AscOwnContent.Watcher.Id : AscTuning.WatcherVariety;
    public ushort PortalVariation => Portal ? AscOwnContent.PortalVariation : AscTuning.NoReturnPortalVariation;

    public override string ToString() =>
        $"own content: devourer {Devourer}, hound {Hound}, watcher {Watcher}, portal {Portal}, tear {Tear}, beacon {Beacon}";
}
