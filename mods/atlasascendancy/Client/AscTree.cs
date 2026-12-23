namespace LocalExile.Mods.AtlasAscendancy.Client;

/// <summary>How a node looks in the panel.</summary>
internal enum NodeState { Start, Allocated, Dormant, Available, Unavailable }

/// <summary>
/// One ascendancy laid out as a small tree (the start on top, one column per branch, taken from the links, so the panel
/// does not assume three branches of two), and the server's rules the panel mirrors to enable its buttons. The server
/// stays authoritative: it checks every request again.
/// </summary>
internal sealed class AscTree
{
    readonly Dictionary<string, AtlasAscNodeInfo> _byId = new(StringComparer.Ordinal);

    public AtlasAscAscendancyInfo Ascendancy { get; }
    public AtlasAscNodeInfo? Start { get; }

    /// <summary>Every passive once (the first of a repeated Id), in the order of the definitions.</summary>
    public IReadOnlyList<AtlasAscNodeInfo> Nodes { get; }
    public IReadOnlyList<IReadOnlyList<AtlasAscNodeInfo>> Columns { get; }
    public int Rows => Columns.Count == 0 ? 0 : Columns.Max(c => c.Count);

    AscTree(AtlasAscAscendancyInfo asc)
    {
        Ascendancy = asc;
        foreach (var node in asc.Nodes ?? []) _byId.TryAdd(node.Id, node);
        var nodes = _byId.Values.ToList();
        Nodes = nodes;
        Start = nodes.FirstOrDefault(n => n.Start);

        // Links both ways, in the order of the definitions.
        var adjacent = nodes.ToDictionary(n => n.Id, _ => new List<string>(), StringComparer.Ordinal);
        foreach (var node in nodes)
            foreach (string link in node.Links ?? [])
            {
                if (!_byId.ContainsKey(link) || link == node.Id) continue;
                if (!adjacent[node.Id].Contains(link)) adjacent[node.Id].Add(link);
                if (!adjacent[link].Contains(node.Id)) adjacent[link].Add(node.Id);
            }

        var columns = new List<IReadOnlyList<AtlasAscNodeInfo>>();
        HashSet<string> seen = new(StringComparer.Ordinal);
        if (Start is not null)
        {
            seen.Add(Start.Id);
            // Each neighbour of the start opens a branch; a branch holds what is reached from it first. The branches
            // grow together one step at a time, so that in a ring no branch takes over the others.
            var queue = new Queue<(string Id, List<AtlasAscNodeInfo> Column)>();
            foreach (string root in adjacent[Start.Id])
            {
                if (!seen.Add(root)) continue;
                var column = new List<AtlasAscNodeInfo>();
                columns.Add(column);
                queue.Enqueue((root, column));
            }

            while (queue.TryDequeue(out var step))
            {
                step.Column.Add(_byId[step.Id]);
                foreach (string next in adjacent[step.Id])
                    if (seen.Add(next)) queue.Enqueue((next, step.Column));
            }
        }
        // Nodes not connected to the start (bad data): shown in a last column, never allocatable.
        var rest = nodes.Where(n => !seen.Contains(n.Id) && n != Start).ToList();
        if (rest.Count > 0) columns.Add(rest);
        Columns = columns;
    }

    public static AscTree Of(AtlasAscAscendancyInfo asc) => new(asc);

    public AtlasAscNodeInfo? Node(string? id) => id is not null && _byId.TryGetValue(id, out var node) ? node : null;

    public static NodeState StateOf(AtlasAscNodeInfo node, AtlasAscState state, AscTree tree)
    {
        if (node.Start) return NodeState.Start;
        if (state.Dormant?.Contains(node.Id) == true) return NodeState.Dormant;
        if (state.Allocated?.Contains(node.Id) == true) return NodeState.Allocated;
        return tree.CanAllocate(node, state) ? NodeState.Available : NodeState.Unavailable;
    }

    /// <summary>The server's allocation rule: linked to the start or to an allocated node, a point left, the active
    /// Atlas tree unlocked.</summary>
    public bool CanAllocate(AtlasAscNodeInfo node, AtlasAscState state) =>
        !node.Start && state.PresetUnlocked && Spent(state) < state.Earned && IsLinkedToTaken(node, state);

    /// <summary>Why <paramref name="node"/> cannot be allocated now (null when it can).</summary>
    public string? WhyNot(AtlasAscNodeInfo node, AtlasAscState state)
    {
        if (node.Start) return null;
        if (!state.PresetUnlocked) return "The active Atlas tree is locked.";
        if (!IsLinkedToTaken(node, state)) return "Allocate a connected passive first.";
        if (Spent(state) >= state.Earned) return "No Atlas Ascendancy Points left.";
        return null;
    }

    /// <summary>The server's refund rule: what stays allocated must still connect to the start.</summary>
    public bool RefundKeepsConnected(AtlasAscNodeInfo node, AtlasAscState state)
    {
        if (Start is null) return true;
        var rest = (state.Allocated ?? []).Where(id => id != node.Id).Select(Node).OfType<AtlasAscNodeInfo>().ToList();
        HashSet<string> reached = new(StringComparer.Ordinal) { Start.Id };
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach (var n in rest)
                if (!reached.Contains(n.Id) && (n.Links ?? []).Any(reached.Contains)) { reached.Add(n.Id); grew = true; }
        }
        return rest.All(n => reached.Contains(n.Id));
    }

    public static int Spent(AtlasAscState state) => state.Allocated?.Count ?? 0;

    // Like the server: only active passives count (an inactive one does not open its neighbours).
    bool IsLinkedToTaken(AtlasAscNodeInfo node, AtlasAscState state) =>
        (node.Links ?? []).Any(id => id == Start?.Id
            || (state.Allocated?.Contains(id) == true && state.Dormant?.Contains(id) != true));
}
