using System.Text.Json;
using System.Text.Json.Serialization;

namespace LocalExile.Mods.AtlasAscendancy;

/// <summary>What a talent owner keeps between Maps: the Route, and Endless Hunger's charges. Per account and league,
/// apart from the allocations (<see cref="AscState"/>) so play never contends with the panel.</summary>
public sealed record AscCarry(IReadOnlyList<string> Route, int Charges)
{
    public static readonly AscCarry Empty = new([], 0);

    public bool Equals(AscCarry? other) => other is not null && Charges == other.Charges && Route.SequenceEqual(other.Route, StringComparer.Ordinal);
    public override int GetHashCode() => HashCode.Combine(Charges, Route.Count);
}

/// <summary>The saved form (<c>AccountData["atlasascendancy.carry"]</c>): versioned JSON.</summary>
public static class AscCarryStore
{
    public const string Key = "atlasascendancy.carry";
    public const int Version = 1;

    /// <summary>The saved value. <c>Writable</c> is false for a newer or unreadable one: it reads as nothing and is never
    /// written over.</summary>
    public static (AscCarry Carry, bool Writable) Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return (AscCarry.Empty, true);
        try
        {
            var file = JsonSerializer.Deserialize(json, AscCarryJson.Default.CarryFile);
            if (file is null || file.V != Version || file.Charges < 0 || file.Charges > AscTuning.HungerMaxInsatiable)
                return (AscCarry.Empty, false);
            var route = (file.Route ?? []).Where(m => !string.IsNullOrEmpty(m)).TakeLast(AscTuning.RouteLength).ToList();
            return (new AscCarry(route, file.Charges), true);
        }
        catch (JsonException)
        {
            return (AscCarry.Empty, false);
        }
    }

    public static string Write(AscCarry carry) =>
        JsonSerializer.Serialize(new CarryFile(Version, carry.Route.ToList(), carry.Charges), AscCarryJson.Default.CarryFile);

    /// <summary>The value after <paramref name="change"/>, for <c>ISavedData.Change</c>: null (keep) when the saved one
    /// cannot be written over or nothing changes.</summary>
    public static string? Changed(string? current, Func<AscCarry, AscCarry> change)
    {
        var (carry, writable) = Read(current);
        if (!writable) return null;
        var next = change(carry);
        return next.Equals(carry) ? null : Write(next);
    }

    internal sealed record CarryFile(int V, List<string>? Route, int Charges);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AscCarryStore.CarryFile))]
internal sealed partial class AscCarryJson : JsonSerializerContext;
