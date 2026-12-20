using System.Runtime.CompilerServices;
using LocalExile.Client.Sdk;

namespace LocalExile.Mods.AtlasAscendancy.Client;

/// <summary>The native Atlas ascendancy wheels, as the mod sees them (no SDK wheel types, so that the mod class loads on
/// a host without them).</summary>
internal interface IAscWheels : IDisposable
{
    /// <summary>Whether the host can show native wheels now.</summary>
    bool IsAvailable { get; }

    /// <summary>Whether the chosen ascendancy's wheel holds the shown slot with data that matches the definitions: the
    /// panel then leaves its passives to the wheel.</summary>
    bool IsShowing { get; }

    /// <summary>Whether the host draws the stock ascendancy button on the wheel and the points box in the Atlas header:
    /// the player then opens and closes the wheel with that button, and <see cref="Visible"/> is not used.</summary>
    bool NativeUi { get; }

    /// <summary>Whether the wheel is drawn while the Atlas passive tree is open, when there is no stock button
    /// (<see cref="NativeUi"/> false): the mod's header button sets it.</summary>
    bool Visible { get; set; }

    /// <summary>Shows the chosen ascendancy's wheel for <paramref name="state"/>, or hides it (none chosen, the state is
    /// not <c>ok</c>, the definitions do not match). Game thread.</summary>
    void Update(AtlasAscDefinitions? defs, AtlasAscState? state);
}

/// <summary>What the wheels tell the mod (on the game thread).</summary>
internal interface IWheelOwner
{
    /// <summary>The player clicked a wheel passive in a way that asks for a change.</summary>
    void OnWheelAction(WheelAction action);

    /// <summary><see cref="IAscWheels.IsAvailable"/> or <see cref="IAscWheels.IsShowing"/> may have changed.</summary>
    void OnWheelChanged();

    /// <summary>The shown wheel was attached to an Atlas passive tree view.</summary>
    void OnWheelAttached();

    /// <summary>Disconnect or character change: the host cleared the wheel; show it again with the new state.</summary>
    void OnWheelSessionEnded();
}

/// <summary>Creates the wheels. Kept apart and never inlined: on a host without <c>IGameServices.AtlasAscendancy</c>
/// the call fails here (<see cref="MissingMethodException"/> or <see cref="TypeLoadException"/>), so the caller can
/// catch it once and fall back to the panel.</summary>
internal static class WheelProbe
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IAscWheels Create(IClientContext context, IWheelOwner owner) => AscWheels.Create(context, owner);
}

/// <summary>SDK members added after the first wheel release (the stock button and the points box). Kept apart and never
/// inlined: on a host without them only the call fails (<see cref="MissingMemberException"/>), inside the caller's
/// guard, and the mod keeps its own button and points text.</summary>
internal static class NativeUiProbe
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool Supported(IAtlasAscendancyService service) => service.SupportsNativeUi;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static AtlasAscendancyDefinition WithButton(AtlasAscendancyDefinition definition) =>
        definition with { ShowButton = true };

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static AtlasAscendancyWheelState WithPoints(AtlasAscendancyWheelState state, int? pointsLeft) =>
        state with { PointsLeft = pointsLeft };

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void OnVisibleChanged(IAtlasAscendancyWheel wheel, Action<bool> handler, bool add)
    {
        if (add) wheel.VisibleChanged += handler;
        else wheel.VisibleChanged -= handler;
    }
}

/// <summary>
/// One native wheel per ascendancy of the definitions (the client data has an Ascendancy row with the ascendancy's Id
/// and PassiveSkills rows with the passives' Ids). Shows the chosen one with the three sets
/// (<see cref="WheelModel.Sets"/>) and turns clicks into requests (<see cref="WheelModel.Decide"/>). The tag of a drawn
/// state is a local draw number, raised whenever what is drawn changes (also when the active Atlas tree changes, which
/// does not raise the server's Rev): a click on an older drawing is dropped.
/// </summary>
internal sealed class AscWheels : IAscWheels
{
    // Wheel centre in Atlas graph units below the root: clear of the root's compass art and the "maps completed" label
    // under it, and still reachable by panning at every zoom (3.29.3d).
    const float WheelCentreY = 1500f;

    sealed class Entry(AtlasAscAscendancyInfo asc, IAtlasAscendancyWheel handle)
    {
        public AscTree Tree { get; } = AscTree.Of(asc);
        public IAtlasAscendancyWheel Handle { get; } = handle;
        public Action<AtlasAscendancyNodeClick>? OnClick { get; set; }
        public Action? OnAttached { get; set; }
        public Action<AtlasAscendancyDetachReason>? OnDetached { get; set; }
        public Action<bool>? OnVisibleChanged { get; set; }

        /// <summary>Row Id to graph id, once the host resolved the nodes and they matched the definitions.</summary>
        public Dictionary<string, ushort>? Graph { get; set; }

        /// <summary>The client data does not fit the definitions (or the host refused it): the panel takes over.</summary>
        public bool Failed { get; set; }

        public string Id => Tree.Ascendancy.Id;
    }

    readonly IClientContext _context;
    readonly IWheelOwner _owner;
    readonly IAtlasAscendancyService _service;
    readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    readonly HashSet<string> _logged = new(StringComparer.Ordinal);
    AtlasAscDefinitions? _defs;
    AtlasAscState? _state;
    string? _registeredHash;
    Entry? _shown;
    WheelSets? _drawn;
    bool _drawnResolved;
    long _tag;
    // Without the stock button: the mod's header button opens the wheel.
    bool _panelVisible = true;
    // With the stock button: the player opens the wheel with it; it starts closed, as the character tree's does.
    bool _buttonVisible;
    // The registered wheels have the stock button and the points box.
    bool _registeredNative;
    int? _drawnPoints;
    // The host predates SupportsNativeUi.
    bool _oldHost;
    bool _disposed;

    AscWheels(IClientContext context, IWheelOwner owner, IAtlasAscendancyService service)
    {
        _context = context;
        _owner = owner;
        _service = service;
        Host(() => _service.AvailabilityChanged += OnAvailabilityChanged, "subscribe");
        context.Logger.Info(IsAvailable
            ? "Atlas Ascendancy: native Atlas ascendancy wheels are available."
            : $"Atlas Ascendancy: native Atlas ascendancy wheels are not available " +
                $"({Host(() => _service.Reason, AtlasAscendancyUnavailable.NotSupported, "reason")}); the panel shows the passives.");
    }

    public static AscWheels Create(IClientContext context, IWheelOwner owner) =>
        new(context, owner, context.Game.AtlasAscendancy ?? NullAtlasAscendancyService.Instance);

    public bool IsAvailable => !_disposed && Host(() => _service.IsAvailable, false, "available");

    // Only once the host resolved the wheel's nodes: until then (or if it never does) the panel lists the passives.
    public bool IsShowing => !_disposed && _shown is { Failed: false, Graph: not null };

    public bool NativeUi
    {
        get
        {
            if (_disposed || _oldHost || !IsAvailable) return false;
            try
            {
                return NativeUiProbe.Supported(_service);
            }
            catch (MissingMemberException)
            {
                _oldHost = true;
                return false;
            }
#pragma warning disable CA1031 // The stock button is an extra; without it the mod's own button opens the wheel.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogOnce("host:native ui", $"Atlas Ascendancy: the wheel host failed (native ui): {ex.Message}");
                return false;
            }
        }
    }

    public bool Visible
    {
        get => _panelVisible;
        set
        {
            _panelVisible = value;
            if (_registeredNative) return;
            foreach (var entry in _entries.Values) Host(() => entry.Handle.Visible = value, "visible");
        }
    }

    bool EffectiveVisible => _registeredNative ? _buttonVisible : _panelVisible;

    public void Update(AtlasAscDefinitions? defs, AtlasAscState? state)
    {
        if (_disposed) return;
        _defs = defs;
        _state = state;
        if (!IsAvailable)
        {
            HideShown();
            return;
        }

        Register(defs);
        var asc = WheelModel.Shown(defs, state);
        Entry? target = asc is not null && _entries.TryGetValue(asc.Id, out var entry) && !entry.Failed ? entry : null;
        if (target != _shown) HideShown();
        if (target is not null && state is not null) Draw(target, state);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Host(() => _service.AvailabilityChanged -= OnAvailabilityChanged, "unsubscribe");
        DisposeEntries();
    }

    // ---- registration ----

    void Register(AtlasAscDefinitions? defs)
    {
        bool native = NativeUi;
        if (defs?.Hash is not { } hash || (hash == _registeredHash && native == _registeredNative)) return;
        DisposeEntries();
        _registeredHash = hash;
        _registeredNative = native;
        foreach (var asc in defs.Ascendancies ?? [])
        {
            if (string.IsNullOrWhiteSpace(asc?.Id) || _entries.ContainsKey(asc.Id)) continue;
            IAtlasAscendancyWheel handle;
            try
            {
                var definition = new AtlasAscendancyDefinition(asc.Id, CentreY: WheelCentreY);
                handle = _service.Register(native ? NativeUiProbe.WithButton(definition) : definition);
            }
#pragma warning disable CA1031 // A wheel that cannot be registered leaves its passives to the panel.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogOnce($"register:{asc.Id}", $"Atlas Ascendancy: cannot register the wheel of {asc.Id} ({ex.Message}).");
                continue;
            }

            var entry = new Entry(asc, handle);
            entry.OnClick = click => OnClick(entry, click);
            entry.OnAttached = () => OnAttached(entry);
            entry.OnDetached = reason => OnDetached(entry, reason);
            handle.NodeClicked += entry.OnClick;
            handle.Attached += entry.OnAttached;
            handle.Detached += entry.OnDetached;
            if (native)
            {
                Action<bool> onVisible = visible => OnVisibleChanged(entry, visible);
                if (Host(() =>
                    {
                        NativeUiProbe.OnVisibleChanged(handle, onVisible, add: true);
                        return true;
                    }, false, "visible event"))
                    entry.OnVisibleChanged = onVisible;
            }
            Host(() => handle.Visible = EffectiveVisible, "visible");
            _entries[asc.Id] = entry;
        }
    }

    void DisposeEntries()
    {
        foreach (var entry in _entries.Values)
        {
            var handle = entry.Handle;
            handle.NodeClicked -= entry.OnClick;
            handle.Attached -= entry.OnAttached;
            handle.Detached -= entry.OnDetached;
            if (entry.OnVisibleChanged is { } onVisible)
                Host(() => NativeUiProbe.OnVisibleChanged(handle, onVisible, add: false), "visible event");
            Host(handle.Dispose, "dispose");
        }
        _entries.Clear();
        _registeredHash = null;
        _registeredNative = false;
        _shown = null;
        _drawn = null;
        _drawnPoints = null;
    }

    // ---- drawing ----

    void Draw(Entry entry, AtlasAscState state)
    {
        bool wasShowing = IsShowing;
        Resolve(entry);
        if (entry.Failed)
        {
            HideShown();
            return;
        }

        var sets = WheelModel.Sets(entry.Tree, state);
        bool resolved = entry.Graph is not null;
        // The header box shows the points left to spend; at 0 it is hidden, as the character tree's box is.
        int left = Math.Max(0, state.Earned - AscTree.Spent(state));
        int? pointsLeft = _registeredNative && left > 0 ? left : null;
        if (_shown == entry && _drawn is not null && _drawn.SameAs(sets) && _drawnResolved == resolved
            && _drawnPoints == pointsLeft && Host(() => entry.Handle.IsShown, false, "shown"))
            return;

        // Before the host resolved the nodes the graph ids are unknown: claim the slot with an empty state (so the
        // host attaches the wheel), then draw the sets on Attached.
        long tag = ++_tag;
        var plain = resolved
            ? new AtlasAscendancyWheelState(GraphIds(entry, sets.Allocated), GraphIds(entry, sets.Allocatable),
                GraphIds(entry, sets.Refundable), tag)
            : new AtlasAscendancyWheelState([], [], [], tag);
        var wheelState = _registeredNative
            ? Host(() => NativeUiProbe.WithPoints(plain, pointsLeft), plain, "points")
            : plain;
        // Another ascendancy's wheel (a change of ascendancy): it opens as the previous one was.
        if (_shown != entry) Host(() => entry.Handle.Visible = EffectiveVisible, "visible");
        // Set before Show: a host that raises Attached or Detached inside Show still finds the wheel it is about.
        _shown = entry;
        _drawn = sets;
        _drawnPoints = pointsLeft;
        _drawnResolved = resolved;
        bool shown = Host(() => entry.Handle.Show(wheelState), false, "show");
        if (!shown)
        {
            LogOnce($"show:{entry.Id}", $"Atlas Ascendancy: cannot show the wheel of {entry.Id} " +
                $"({Host(() => entry.Handle.LastError, null, "error") ?? "no reason given"}); the panel shows the passives.");
            if (_shown == entry) _shown = null;
            _drawn = null;
        }
        else
        {
            _logged.Remove($"show:{entry.Id}");
        }
        if (wasShowing != IsShowing || !shown) _owner.OnWheelChanged();
    }

    static ushort[] GraphIds(Entry entry, IReadOnlyList<string> ids)
    {
        var graph = entry.Graph!;
        var result = new List<ushort>(ids.Count);
        foreach (string id in ids)
            if (graph.TryGetValue(id, out ushort graphId)) result.Add(graphId);
        return [.. result];
    }

    /// <summary>Maps the host's resolved nodes once (and checks them against the definitions).</summary>
    void Resolve(Entry entry)
    {
        if (entry.Graph is not null || entry.Failed) return;
        var nodes = Host(() => entry.Handle.Nodes, null, "nodes");
        if (nodes is not { Count: > 0 }) return;

        WheelModel.CheckRows(entry.Tree, nodes.Select(n => (n.RowId, n.IsStart)), out var fatal, out var warnings);
        foreach (string warning in warnings)
            LogOnce($"row:{entry.Id}:{warning}", $"Atlas Ascendancy: {warning}; it is ignored.");
        if (fatal.Count > 0)
        {
            entry.Failed = true;
            _context.Logger.Error($"Atlas Ascendancy: the client data of {entry.Id} does not match the server's " +
                $"definitions ({string.Join("; ", fatal)}); the panel shows the passives.");
            return;
        }

        var graph = new Dictionary<string, ushort>(StringComparer.Ordinal);
        foreach (var node in nodes) graph.TryAdd(node.RowId, node.GraphId);
        entry.Graph = graph;
    }

    void HideShown()
    {
        if (_shown is not { } entry) return;
        _shown = null;
        _drawn = null;
        _drawnPoints = null;
        Host(entry.Handle.Hide, "hide");
        _owner.OnWheelChanged();
    }

    // ---- host events (game thread) ----

    void OnClick(Entry entry, AtlasAscendancyNodeClick? click)
    {
        if (_disposed || click?.Node is not { } clicked || entry != _shown || entry.Failed) return;
        // Drawn before the last Show: what the player saw is no longer what the server said.
        if (click.Tag != _tag) return;
        if (entry.Tree.Node(clicked.RowId) is not { } node)
        {
            LogOnce($"click:{entry.Id}:{clicked.RowId}",
                $"Atlas Ascendancy: a click on '{clicked.RowId}', not a passive of {entry.Id}, was ignored.");
            return;
        }
        if (WheelModel.Decide(node, click.WasAllocated, (byte)click.Mode) is { } action) _owner.OnWheelAction(action);
    }

    void OnAttached(Entry entry)
    {
        if (_disposed || entry != _shown) return;
        bool wasShowing = IsShowing;
        bool wasResolved = entry.Graph is not null;
        Resolve(entry);
        if (entry.Failed)
            HideShown();
        else if (!wasResolved && entry.Graph is not null && _state is not null)
            Draw(entry, _state);
        // The nodes are known now: the panel leaves the passives to the wheel.
        if (!entry.Failed && wasShowing != IsShowing) _owner.OnWheelChanged();
        _owner.OnWheelAttached();
    }

    void OnDetached(Entry entry, AtlasAscendancyDetachReason reason)
    {
        if (_disposed) return;
        switch (reason)
        {
            case AtlasAscendancyDetachReason.Hidden:
            case AtlasAscendancyDetachReason.ViewDestroyed:
                // Ours, or the Atlas closed: the host attaches the shown wheel again with its state.
                return;
            case AtlasAscendancyDetachReason.SessionEnded:
                // A new session starts with the wheel closed, as the host's button does.
                _buttonVisible = false;
                if (entry == _shown) Forget();
                _owner.OnWheelSessionEnded();
                return;
            case AtlasAscendancyDetachReason.InvalidDefinition:
                entry.Failed = true;
                _context.Logger.Error($"Atlas Ascendancy: the client data has no usable wheel for {entry.Id} " +
                    $"({Host(() => entry.Handle.LastError, null, "error") ?? "no reason given"}); the panel shows the passives.");
                if (entry == _shown) Forget();
                _owner.OnWheelChanged();
                return;
            default:
                // Unavailable (AvailabilityChanged follows), or a reason this build does not know.
                if (entry == _shown) Forget();
                _owner.OnWheelChanged();
                return;
        }
    }

    /// <summary>The player opened or closed the wheel with the stock ascendancy button.</summary>
    void OnVisibleChanged(Entry entry, bool visible)
    {
        if (_disposed || !_registeredNative || entry != _shown) return;
        _buttonVisible = visible;
        _context.Logger.Debug($"Atlas Ascendancy: the stock button {(visible ? "opened" : "closed")} the wheel.");
    }

    void OnAvailabilityChanged()
    {
        if (_disposed) return;
        if (IsAvailable)
        {
            _context.Logger.Info("Atlas Ascendancy: native Atlas ascendancy wheels became available.");
            Update(_defs, _state);
        }
        else
        {
            _context.Logger.Info($"Atlas Ascendancy: native Atlas ascendancy wheels became unavailable " +
                $"({Host(() => _service.Reason, AtlasAscendancyUnavailable.NotSupported, "reason")}); the panel shows the passives.");
            DisposeEntries();
        }
        _owner.OnWheelChanged();
    }

    /// <summary>The host dropped the shown slot itself: show again on the next state.</summary>
    void Forget()
    {
        _shown = null;
        _drawn = null;
        _drawnPoints = null;
    }

    // ---- host calls: a faulty host must not take the mod down ----

    T Host<T>(Func<T> call, T fallback, string what)
    {
        try
        {
            return call();
        }
#pragma warning disable CA1031 // The wheel is an extra; on any host failure the panel still works.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogOnce($"host:{what}", $"Atlas Ascendancy: the wheel host failed ({what}): {ex.Message}");
            return fallback;
        }
    }

    void Host(Action call, string what) => Host(() =>
    {
        call();
        return true;
    }, false, what);

    void LogOnce(string key, string message)
    {
        if (_logged.Add(key)) _context.Logger.Warn(message);
    }
}
