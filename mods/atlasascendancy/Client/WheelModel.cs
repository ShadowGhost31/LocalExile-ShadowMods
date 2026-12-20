namespace LocalExile.Mods.AtlasAscendancy.Client;

/// <summary>A change asked for by a click on the native wheel: allocate <see cref="Node"/> (<see cref="Pay"/> null) or
/// refund it paying with <see cref="Pay"/> (<see cref="AtlasAscProtocol.PayRespec"/> or
/// <see cref="AtlasAscProtocol.PayGold"/>).</summary>
internal sealed record WheelAction(string Node, string? Pay);

/// <summary>What the native wheel draws, as the mod's node Ids (the PassiveSkills row Ids of the client data).
/// <see cref="Allocated"/> holds the start: the host never adds it.</summary>
internal sealed record WheelSets(IReadOnlyList<string> Allocated, IReadOnlyList<string> Allocatable,
    IReadOnlyList<string> Refundable)
{
    public static WheelSets Empty { get; } = new([], [], []);

    public bool SameAs(WheelSets other) =>
        Allocated.SequenceEqual(other.Allocated, StringComparer.Ordinal)
        && Allocatable.SequenceEqual(other.Allocatable, StringComparer.Ordinal)
        && Refundable.SequenceEqual(other.Refundable, StringComparer.Ordinal);
}

/// <summary>
/// The wheel's rules, without SDK types: which ascendancy is drawn, its three node sets from the server's state (the
/// same rules as the panel, <see cref="AscTree"/>; the server checks every request again), which request a click
/// means, and which states to apply.
/// </summary>
internal static class WheelModel
{
    /// <summary>The Atlas tree view's click modes (<c>AtlasTreeClickMode</c>).</summary>
    public const byte ModeAllocate = 0, ModeRefund = 1, ModeGoldRespec = 2;

    /// <summary>The ascendancy to draw: the chosen one, once the definitions match the state; null hides the wheel.
    /// Only an <c>ok</c> state is drawn (a read-only or unreadable Atlas shows the panel's message instead).</summary>
    public static AtlasAscAscendancyInfo? Shown(AtlasAscDefinitions? defs, AtlasAscState? state)
    {
        if (defs is null || state is null || state.Status != AtlasAscProtocol.StatusOk) return null;
        if (state.Choice is not { } choice || defs.Hash != state.DefinitionsHash) return null;
        return defs.Ascendancies?.FirstOrDefault(a => a.Id == choice);
    }

    /// <summary>The three sets for <paramref name="tree"/> (the chosen ascendancy) and <paramref name="state"/>, in the
    /// definitions' order. Allocated: the start and every allocated passive (an inactive one too: it is still taken).
    /// Allocatable: linked to the start or an active allocated passive, a point left, the Atlas tree unlocked.
    /// Refundable: allocated, not the start, the Atlas tree unlocked, and the rest still connected to the start.</summary>
    public static WheelSets Sets(AscTree tree, AtlasAscState state)
    {
        bool ok = state.Status == AtlasAscProtocol.StatusOk;
        HashSet<string> taken = new(state.Allocated ?? [], StringComparer.Ordinal);
        List<string> allocated = [], allocatable = [], refundable = [];
        foreach (var node in tree.Nodes)
        {
            if (node.Start)
            {
                allocated.Add(node.Id);
                continue;
            }
            if (taken.Contains(node.Id))
            {
                allocated.Add(node.Id);
                if (ok && state.PresetUnlocked && tree.RefundKeepsConnected(node, state)) refundable.Add(node.Id);
            }
            else if (ok && tree.CanAllocate(node, state))
                allocatable.Add(node.Id);
        }
        return new WheelSets(allocated, allocatable, refundable);
    }

    /// <summary>The request a click asks for, in the stock Atlas tree's model: allocate in the normal mode, refund in a
    /// refund mode (Atlas Refund Points, or gold); null for anything else (the start, an allocated node in the normal
    /// mode, an unallocated one in a refund mode, an unknown mode).</summary>
    public static WheelAction? Decide(AtlasAscNodeInfo node, bool wasAllocated, byte mode)
    {
        if (node.Start) return null;
        return (mode, wasAllocated) switch
        {
            (ModeAllocate, false) => new WheelAction(node.Id, null),
            (ModeRefund, true) => new WheelAction(node.Id, AtlasAscProtocol.PayRespec),
            (ModeGoldRespec, true) => new WheelAction(node.Id, AtlasAscProtocol.PayGold),
            _ => null,
        };
    }

    /// <summary>Whether to apply <paramref name="incoming"/> over the held state (contract: apply when its Rev is not
    /// below the held one). <paramref name="revFloor"/> is the highest Rev applied since the connection (or character)
    /// changed, null when none. Rev 0 (a state that is not <c>ok</c>, or a save never written: a new league, an owner
    /// reset) starts the order again and is always applied.</summary>
    public static bool AcceptsState(long? revFloor, AtlasAscState incoming) =>
        revFloor is not { } floor || incoming.Status != AtlasAscProtocol.StatusOk || incoming.Rev <= 0
        || incoming.Rev >= floor;

    /// <summary>The new floor after applying <paramref name="applied"/>: an ok state raises it, Rev 0 or any other
    /// status clears it.</summary>
    public static long? FloorAfter(long? revFloor, AtlasAscState applied) =>
        applied.Status != AtlasAscProtocol.StatusOk || applied.Rev <= 0 ? null : Math.Max(revFloor ?? 0, applied.Rev);

    /// <summary>
    /// Checks the client data's wheel nodes (row Id, is-start) against the definitions of <paramref name="tree"/>.
    /// <paramref name="fatal"/> lists what makes the wheel unusable (a passive of the definitions without a row, or the
    /// start rows disagreeing): the mod then falls back to its panel. <paramref name="warnings"/> lists rows the
    /// definitions do not know (ignored, never clicked through).
    /// </summary>
    public static void CheckRows(AscTree tree, IEnumerable<(string RowId, bool IsStart)> rows, out List<string> fatal,
        out List<string> warnings)
    {
        fatal = [];
        warnings = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (var (rowId, isStart) in rows)
        {
            seen.Add(rowId);
            if (tree.Node(rowId) is not { } node)
                warnings.Add($"client row '{rowId}' is not a passive of {tree.Ascendancy.Id}");
            else if (node.Start != isStart)
                fatal.Add($"'{rowId}' is {(node.Start ? "" : "not ")}the start in the definitions but " +
                    $"{(isStart ? "" : "not ")}in the client data");
        }
        foreach (var node in tree.Nodes)
            if (!seen.Contains(node.Id))
                fatal.Add($"passive '{node.Id}' of {tree.Ascendancy.Id} has no client row");
    }
}
