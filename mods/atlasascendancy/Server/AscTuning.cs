namespace LocalExile.Mods.AtlasAscendancy;

/// <summary>Every number of the v4 talents, and the stock art standing in for models the client does not have yet. The
/// numbers the client half shows are in <c>definitions.json</c>'s text lines; change both together.</summary>
public static class AscTuning
{
    // Route (the Cartographer's start)
    public const int RouteLength = 5;
    public const int RouteQuantityPerMap = 4;      // increased Quantity of Items
    public const int RouteRepeatLessItems = 20;    // less

    // Terra Incognita
    public const int TerraExtraMods = 2;
    public const int TerraQuantityPerMod = 3;

    // Fair Wind
    public const double FairWindSeconds = 180;
    public const int FairWindItems = 25;           // more while it blows, less after
    public const int FairWindLateSpeed = 15;       // monsters, once it has died down

    // Triangulation
    public const int Beacons = 3;
    public const double BeaconSeconds = 2;
    public const double BeaconRadius = 30;         // grid cells (10 per metre)
    public const double BeaconAwaySeconds = 0.5;   // a gap this long restarts the two seconds
    public const int BeaconItems = 10;             // more, per lit beacon
    public const int BeaconMonsterLife = 12, BeaconMonsterDamage = 8;

    // Point of No Return
    public const int NoReturnItems = 35;
    public const int NoReturnPortals = 1;
    /// <summary>MicrotransactionPortalVariations Index for the one-portal Maps. 169 is the stock Expedition logbook
    /// portal, standing in for the broken astrolabe.</summary>
    public const ushort NoReturnPortalVariation = 169;

    // Trade Winds and Ship's Log, with both neighbours taken
    public const int TradeWindsModThreshold = 4;
    public const double TradeWindsSecondsPerMod = 15;
    public const double ShipsLogSecondsPerBeacon = 30;
    /// <summary>The "Shrine" row of CoreLeagues in <c>map_disable_leagues</c> (row 1).</summary>
    public const int ShrineLeagueBit = 1 << 1;

    // Void Hunger (the Voidbound's start)
    public const int HungerMax = 10, HungerMaxInsatiable = 20;
    public const int HungerPerRare = 1, HungerPerUnique = 3;
    public const double HungerDecaySeconds = 8, HungerDecaySecondsInsatiable = 4;
    public const int HungerItems = 2;              // more, per charge
    public const int HungerDamageTaken = 2;        // more damage taken, per charge
    public const int NoRegenAbove = 10;            // Insatiable

    // Feast
    public const double FeastSeconds = 10, FeastLockSeconds = 20;
    public const int FeastItems = 50;
    public const int FeastMonsterSpeed = 25;

    // Only the Strong
    public const int StrongRareItems = 200;        // "three times as many"
    public const int StrongRareLife = 60, StrongRareDamage = 30;

    // Marked Prey
    public const double PackSeconds = 45;
    public const int PackMax = 8;
    public const double LeaderSeconds = 20;
    public const int LeaderHunger = 3, DevouredHunger = 5;
    public const int LeaderSlow = 25;              // the leader is a slow one
    public const int HoundsMin = 2, HoundsMax = 3;
    public const int PackNear = 60, PackFar = 120; // grid cells from the hunted player
    // Stock stand-ins: MonsterVarieties rows of the Atlas invaders' black star fodder.
    public const string LeaderVariety = "9538", HoundVariety = "9540", WatcherVariety = "9540";
    public const string LeaderName = "Void Devourer";

    // Numb
    public const int NumbLessRecovery = 4;         // per charge

    // Void Tears
    public const int TearChance = 20, TearMinHunger = 5, TearCost = 3;
    public const double TearSeconds = 8;
    public const double TearRadius = 35;
    public const int TearItems = 40;               // more
    public const int TearSlow = 40;
    public const int TearLifeLossPercentPerSecond = 6;

    // Stock effect objects standing in for the beacon and the black hole.
    public const string BeaconEffect = "Metadata/Effects/Spells/monsters_effects/harbinger_special_beam_cannon/marker.ao";
    public const string TearEffect = "Metadata/Effects/Spells/black_hole/void.ao";
}
