using System.Globalization;
using LocalExile.Client.Sdk;
using LocalExile.Client.Sdk.Engine;

namespace LocalExile.Mods.AtlasAscendancy.Client;

/// <summary>What the panel shows: the latest definitions and state, whether an answer is awaited, the last answer,
/// whether actions wait a moment (<paramref name="Hold"/>: the state may be old, or an answer has just rebuilt the panel),
/// and whether the native wheel below the Atlas tree shows the passives (<paramref name="Wheel"/>: the panel then keeps
/// only the points, the change of ascendancy and how to use the wheel), and whether the game's own ascendancy button
/// opens that wheel (<paramref name="NativeButton"/>).</summary>
internal sealed record PanelData(AtlasAscDefinitions? Defs, AtlasAscState? State, bool Busy, string? Status, bool StatusIsError,
    bool Hold = false, bool Wheel = false, bool NativeButton = false);

/// <summary>What the panel's buttons ask the mod to do.</summary>
internal interface IAscCommands
{
    void Choose(string ascendancy);
    void Allocate(string node);
    void Refund(string node, string pay);
    void Switch(string ascendancy, string pay);

    /// <summary>Lets the player pick the ascendancy to change to in the game's own window; false when it cannot open.</summary>
    bool TryPickSwitchInGame();
    void ClosePanel();

    /// <summary>Draws the panel again on the next frame (after a change of view inside the panel).</summary>
    void Redraw();
}

/// <summary>
/// The Atlas Ascendancy panel: a generated <c>.ui</c> window inside the Atlas passive tree screen, below its header
/// toolbar. It is rebuilt whole on every change (a few dozen controls), so every view is a plain function of the data.
/// Views: locked (progress), choose (one card per ascendancy), confirm (first choice or change), and the chosen
/// ascendancy (its passives as a small tree, the selected passive's details and actions).
/// </summary>
internal sealed class AscPanel(IClientContext context, IAscCommands commands) : IDisposable
{
    const float Width = 800f;
    const float Pad = 24f;
    const float Inner = Width - 2 * Pad;
    // Below the AtlasTreeHeader toolbar (the host puts it at the Atlas panel's top-left + (340, 16), 34 high).
    const float OffsetX = 24f;
    const float OffsetY = 76f;
    const float ScreenBottom = 1590f;
    const float NodeHeight = 40f;
    const float NodeRow = 74f;
    const float ColumnGap = 16f;
    // Room for 23 button capitals ("Change Atlas Ascendancy", "Pay 40 Orbs of Unmaking").
    const float WideButton = 400f;
    const string EffectColour = "136, 136, 255";
    const string EffectTooltipColour = "rgb(136, 136, 255)";
    const string MutedTooltipColour = "rgb(183, 171, 152)";

    const string FooterMaps = "Affects Maps you open. Applied when a Map is opened; changes take effect on your next Map.";
    const string FooterParty = "In a party, only the Atlas Ascendancy of the player who opened the Map applies.";
    const string DormantText = "This passive is inactive: you have fewer Atlas Ascendancy Points than you spent. Refunding it is free.";

    enum View { Main, Pick, Confirm }

    View _view;
    bool _switching;
    // The confirmation follows a pick in the game's own window: it is shown where that window was.
    bool _pickedInGame;
    string? _target;
    string? _selected;
    string? _shownChoice;
    IUiWindow? _window;
    string? _signature;
    IDisposable? _file;
    List<IDisposable> _tooltips = [];
    long _seq;

    public bool IsShown => _window is not null;

    /// <summary>Builds the panel for <paramref name="data"/> and shows it over the Atlas passive tree.</summary>
    public void Render(PanelData data)
    {
        var state = data.State;
        if (state?.Choice != _shownChoice)
        {
            // Chosen or changed: back to the tree.
            _shownChoice = state?.Choice;
            _view = View.Main;
            _selected = null;
        }

        var ui = new UiLayout(Width);
        var defs = data.Defs;
        AscTree? tree = state?.Choice is { } choice && defs?.Ascendancies?.FirstOrDefault(a => a.Id == choice) is { } asc
            ? AscTree.Of(asc)
            : null;
        bool showTree = tree is not null && _view == View.Main;
        float y = Header(ui, showTree ? tree!.Ascendancy.Name : "Atlas Ascendancy");

        if (state is null)
            y = Line(ui, y, "Waiting for the server…", Colour.Muted);
        else if (state.Status is AtlasAscProtocol.StatusNoAtlas or AtlasAscProtocol.StatusUnreadable)
            y = ui.Text(Pad, y, Inner, StatusText(state.Status), colour: Colour.Warn) + 8f;
        else if (defs is null || defs.Hash != state.DefinitionsHash)
            y = Line(ui, y, "Loading the Atlas Ascendancies…", Colour.Muted);
        else
        {
            bool canAct = state.Status == AtlasAscProtocol.StatusOk && !data.Busy && !data.Hold;
            if (state.Status != AtlasAscProtocol.StatusOk)
                y = ui.Text(Pad, y, Inner, StatusText(state.Status), colour: Colour.Warn) + 8f;

            if (state.Choice is null && !state.Unlocked)
                y = Locked(ui, y, state, defs);
            else if (_view == View.Confirm && _target is not null)
                y = Confirm(ui, y, state, defs, canAct);
            else if (state.Choice is null || _view == View.Pick || tree is null)
                y = Pick(ui, y, state, defs, canAct, switching: state.Choice is not null);
            else
                y = Main(ui, y, state, defs, tree, canAct, data.Wheel, data.NativeButton);

            ui.Divider(Pad, y + 4f, Inner);
            y = ui.Text(Pad, y + 14f, Inner, FooterMaps, UiLayout.SmallFont, Colour.Dim, 22f);
            y = ui.Text(Pad, y, Inner, FooterParty, UiLayout.SmallFont, Colour.Dim, 22f);
        }

        if (data.Busy)
            y = ui.Text(Pad, y + 6f, Inner, "Waiting for the server…", colour: Colour.Muted);
        else if (!string.IsNullOrWhiteSpace(data.Status))
            y = ui.Text(Pad, y + 6f, Inner, data.Status, colour: data.StatusIsError ? Colour.Bad : Colour.Good);

        Show(ui, y + Pad, data.Busy || data.Hold);
    }

    /// <summary>The next <see cref="Render"/> asks to confirm (and pay for) the change to <paramref name="ascendancy"/>.</summary>
    public void ConfirmSwitch(string ascendancy)
    {
        _view = View.Confirm;
        _switching = _pickedInGame = true;
        _target = ascendancy;
    }

    /// <summary>The next <see cref="Render"/> lists the ascendancies to change to.</summary>
    public void PickSwitch() => _view = View.Pick;

    /// <summary>Removes the panel; the next <see cref="Render"/> starts at the tree view again.</summary>
    public void Hide()
    {
        _view = View.Main;
        _pickedInGame = false;
        _target = null;
        _selected = null;
        DisposeWindow();
    }

    public void Dispose() => Hide();

    // ---- views ----

    float Header(UiLayout ui, string title)
    {
        ui.Label(Pad, 18f, Inner - 140f, 42f, title, UiLayout.LargeCapsFont, Colour.Title);
        ui.Button(Width - Pad - 120f, 20f, 120f, 38f, "Close", commands.ClosePanel);
        ui.Divider(Pad, 66f, Inner);
        return 80f;
    }

    /// <summary>A line of text across the panel; wraps when it is too long, never shortened.</summary>
    static float Line(UiLayout ui, float y, string text, string colour = Colour.Text, string font = UiLayout.NormalFont) =>
        ui.Text(Pad, y, Inner, text, font, colour, 28f);

    static float Progress(UiLayout ui, float y, AtlasAscState state, AtlasAscDefinitions defs)
    {
        y = Line(ui, y, $"Atlas bonus objectives: {N(state.MapsDone)}/{N(state.MapsTotal)}",
            state.AtlasComplete ? Colour.Good : Colour.Text);
        y = Line(ui, y, $"Voidstones socketed: {N(state.Voidstones)}/4", state.Voidstones4 ? Colour.Good : Colour.Text);
        y = Line(ui, y, $"Atlas Ascendancy Points earned: {N(state.Earned)}/{N(defs.MaxPoints)}");
        return ui.Text(Pad, y, Inner,
            "Points come from completing every Atlas bonus objective and from socketing all four Voidstones.",
            UiLayout.SmallFont, Colour.Muted, 22f) + 6f;
    }

    static float Locked(UiLayout ui, float y, AtlasAscState state, AtlasAscDefinitions defs)
    {
        y = Line(ui, y, "Locked", Colour.Warn, UiLayout.NormalCapsFont);
        y = ui.Text(Pad, y, Inner,
            $"Complete every regular Atlas bonus objective to unlock ({N(state.MapsDone)}/{N(state.MapsTotal)}).") + 10f;
        return Progress(ui, y, state, defs);
    }

    float Pick(UiLayout ui, float y, AtlasAscState state, AtlasAscDefinitions defs, bool canAct, bool switching)
    {
        y = ui.Text(Pad, y, Inner,
            "Atlas Ascendancies change the Maps you open. Your character's Ascendancy and Bloodline are not affected.",
            colour: Colour.Muted) + 6f;
        if (switching)
            y = ui.Text(Pad, y, Inner, SwitchPrice(state, defs), colour: Colour.Text) + 6f;
        else if (state.Earned > 0)
            y = Line(ui, y, $"{N(state.Earned)} point(s) banked — choose an Atlas Ascendancy to use them.", Colour.Good);
        else
            y = Progress(ui, y, state, defs);

        foreach (var asc in defs.Ascendancies ?? [])
        {
            if (switching && asc.Id == state.Choice) continue;
            ui.Divider(Pad, y + 4f, Inner);
            y += 16f;
            ui.Label(Pad, y, Inner - 190f, 36f, asc.Name, UiLayout.NormalCapsFont, Colour.Title);
            string id = asc.Id;
            ui.Button(Width - Pad - 170f, y, 170f, 38f, switching ? "Change to" : "Choose", () =>
            {
                _target = id;
                _switching = switching;
                _pickedInGame = false;
                _view = View.Confirm;
                commands.Redraw();
            }, canAct, () => AscendancyTooltip(asc));
            y += 42f;
            y = ui.Text(Pad, y, Inner, asc.Description);
            string passives = string.Join(", ", (asc.Nodes ?? []).Where(n => !n.Start).Select(n => n.Name));
            y = ui.Text(Pad, y + 2f, Inner, $"Passives: {passives}", UiLayout.SmallFont, Colour.Muted, 22f) + 4f;
        }

        if (switching)
        {
            ui.Button(Pad, y + 10f, 170f, 38f, "Back", () =>
            {
                _view = View.Main;
                commands.Redraw();
            });
            return y + 56f;
        }
        return ui.Text(Pad, y + 8f, Inner, "You can choose at any time from the Atlas.", UiLayout.SmallFont, Colour.Dim, 22f);
    }

    float Confirm(UiLayout ui, float y, AtlasAscState state, AtlasAscDefinitions defs, bool canAct)
    {
        var asc = defs.Ascendancies?.FirstOrDefault(a => a.Id == _target);
        if (asc is null || (_switching && state.Choice is null) || asc.Id == state.Choice)
        {
            _view = state.Choice is null ? View.Pick : View.Main;
            commands.Redraw();
            return Line(ui, y, "That Atlas Ascendancy is no longer available.", Colour.Warn);
        }

        string id = asc.Id;
        Action back = () =>
        {
            _view = _pickedInGame ? View.Main : View.Pick;
            commands.Redraw();
        };

        if (!_switching)
        {
            y = Line(ui, y, $"Become the {ShortName(asc.Name)}?", Colour.Title, UiLayout.NormalCapsFont);
            y = ui.Text(Pad, y + 4f, Inner,
                "You can change your Atlas Ascendancy later. Your first change is free; after that it costs " +
                $"{SwitchCost(defs)}. All Atlas Ascendancy passives on every Atlas tree are refunded when you change.") + 14f;
            ui.Button(Pad, y, 220f, 40f, "Confirm", () => commands.Choose(id), canAct, () => AscendancyTooltip(asc));
            ui.Button(Pad + 236f, y, 170f, 40f, "Cancel", back);
            return y + 54f;
        }

        bool free = state.FreeRespec || state.Switches == 0;
        y = Line(ui, y, $"Change to {asc.Name}?", Colour.Title, UiLayout.NormalCapsFont);
        y = ui.Text(Pad, y + 4f, Inner,
            "Change your Atlas Ascendancy? All Atlas Ascendancy passives on Atlas trees I, II and III will be refunded. " +
            $"Cost: {(free ? "free" : SwitchCost(defs))}.") + 4f;
        if (!free && Wallet(state) is { } wallet)
            y = Line(ui, y, wallet, Colour.Muted, UiLayout.SmallFont);
        y += 10f;

        if (free)
        {
            ui.Button(Pad, y, 260f, 40f, "Change (free)", () => commands.Switch(id, AtlasAscProtocol.PayOrbs), canAct);
            ui.Button(Pad + 276f, y, 170f, 40f, "Cancel", back);
            return y + 54f;
        }

        int orbs = defs.Costs.SwitchOrbs;
        long gold = defs.Costs.SwitchGold;
        ui.Button(Pad, y, WideButton, 40f, $"Pay {N(orbs)} Orbs of Unmaking",
            () => commands.Switch(id, AtlasAscProtocol.PayOrbs), canAct && (state.Orbs < 0 || state.Orbs >= orbs));
        ui.Button(Pad + WideButton + 16f, y, Inner - WideButton - 16f, 40f, $"Pay {N(gold)} gold",
            () => commands.Switch(id, AtlasAscProtocol.PayGold), canAct && (state.Gold < 0 || state.Gold >= gold));
        y += 50f;
        ui.Button(Pad, y, 170f, 40f, "Cancel", back);
        return y + 54f;
    }

    float Main(UiLayout ui, float y, AtlasAscState state, AtlasAscDefinitions defs, AscTree tree, bool canAct, bool wheel,
        bool nativeButton)
    {
        int spent = AscTree.Spent(state);
        int left = Math.Max(0, state.Earned - spent);
        // Short enough for one line of the panel (about 50 characters).
        y = Line(ui, y, $"Points: {N(spent)}/{N(state.Earned)} spent" + (left > 0 ? $", {N(left)} to spend" : "") +
            $" (at most {N(defs.MaxPoints)})", left > 0 ? Colour.Good : Colour.Text);
        y = state.ActivePreset < 0
            ? Line(ui, y, "Active Atlas tree: unknown", Colour.Warn)
            : Line(ui, y, $"Active Atlas tree: {Roman(state.ActivePreset + 1)} — " +
                (state.PresetUnlocked ? "passives can be changed" : "locked: passives cannot be changed"),
                state.PresetUnlocked ? Colour.Text : Colour.Warn);
        if (Wallet(state) is { } wallet) y = Line(ui, y, wallet, Colour.Muted, UiLayout.SmallFont);
        if (state.FreeRespec) y = Line(ui, y, "Refunds and changes are free on this server.", Colour.Good, UiLayout.SmallFont);
        if (state.Dormant is { Count: > 0 } dormant)
            y = ui.Text(Pad, y, Inner,
                $"{N(dormant.Count)} passive(s) inactive: you have fewer Atlas Ascendancy Points than you spent. " +
                "Refunding an inactive passive is free.", UiLayout.SmallFont, Colour.Warn, 22f);

        if (wheel)
            y = WheelHint(ui, y + 8f, state, defs, nativeButton);
        else
        {
            y = Tree(ui, y + 12f, state, tree, canAct);
            ui.Divider(Pad, y + 4f, Inner);
            y = Details(ui, y + 16f, state, defs, tree, canAct);
        }

        ui.Divider(Pad, y + 4f, Inner);
        y += 16f;
        bool canSwitch = canAct && (defs.Ascendancies?.Count ?? 0) > 1;
        ui.Button(Pad, y, WideButton, 40f, "Change Atlas Ascendancy", () =>
        {
            if (commands.TryPickSwitchInGame()) return;
            _view = View.Pick;
            commands.Redraw();
        }, canSwitch);
        return ui.Text(Pad, y + 46f, Inner, SwitchPrice(state, defs), UiLayout.SmallFont, Colour.Muted, 22f) + 4f;
    }

    /// <summary>With the native wheel: how to allocate and refund there, and what a refund costs.</summary>
    static float WheelHint(UiLayout ui, float y, AtlasAscState state, AtlasAscDefinitions defs, bool nativeButton)
    {
        y = ui.Text(Pad, y, Inner,
            (nativeButton
                ? "Your Atlas Ascendancy passives are on the wheel below the Atlas tree: open it with the ascendancy " +
                  "button under the tree's centre. "
                : "Your Atlas Ascendancy passives are on the wheel below the Atlas tree. ") +
            "Click a highlighted passive to allocate it.", colour: Colour.Text) + 4f;
        var costs = defs.Costs;
        string points = costs.RefundRespecPoints <= 0
            ? "is free in the Atlas tree's refund mode"
            : $"costs {N(costs.RefundRespecPoints)} Atlas Refund Point(s) in the Atlas tree's refund mode";
        string gold = costs.RefundGold <= 0
            ? "free in its gold respec mode"
            : $"{N(costs.RefundGold)} gold in its gold respec mode";
        string price = state.FreeRespec
            ? "Refunds are free."
            : $"A refund {points}, or {gold}. Refunding an inactive passive is free.";
        return ui.Text(Pad, y, Inner,
            "To refund a passive, switch the Atlas tree to a refund mode and click it. " + price,
            UiLayout.SmallFont, Colour.Muted, 22f) + 6f;
    }

    /// <summary>The start on top, then one row per branch from the start outwards (a row has room for a whole passive
    /// name in the button's capitals; three branches side by side would not).</summary>
    float Tree(UiLayout ui, float y, AtlasAscState state, AscTree tree, bool canAct)
    {
        int depth = Math.Max(1, tree.Rows);
        float width = (Inner - (depth - 1) * ColumnGap) / depth;
        if (tree.Start is { } start)
        {
            float startWidth = Math.Min(width, WideButton);
            Node(ui, Pad + (Inner - startWidth) / 2f, y, startWidth, start, NodeState.Start, canAct);
            y += NodeRow;
        }

        foreach (var branch in tree.Columns)
        {
            for (int step = 0; step < branch.Count; step++)
            {
                var node = branch[step];
                Node(ui, Pad + step * (width + ColumnGap), y, width, node, AscTree.StateOf(node, state, tree), canAct);
            }
            y += NodeRow;
        }
        return y;
    }

    void Node(UiLayout ui, float x, float y, float width, AtlasAscNodeInfo node, NodeState nodeState, bool canAct)
    {
        string id = node.Id;
        // The selected passive is the one described below the tree (its name heads the details).
        ui.Button(x, y, width, NodeHeight, node.Name, () =>
        {
            _selected = id;
            if (nodeState == NodeState.Available && canAct) commands.Allocate(id);
            else commands.Redraw();
        }, tooltip: () => NodeTooltip(node, nodeState));
        ui.Label(x, y + NodeHeight, width, 24f, StateText(nodeState), UiLayout.SmallFont, StateColour(nodeState),
            Align.Centre);
    }

    float Details(UiLayout ui, float y, AtlasAscState state, AtlasAscDefinitions defs, AscTree tree, bool canAct)
    {
        if (tree.Node(_selected) is not { } node)
        {
            _selected = null;
            return ui.Text(Pad, y, Inner,
                "Select a passive to see what it does. Clicking an available passive allocates it.",
                colour: Colour.Muted) + 4f;
        }

        var nodeState = AscTree.StateOf(node, state, tree);
        ui.Label(Pad, y, Inner - 220f, 34f, node.Name, UiLayout.NormalCapsFont, Colour.Title);
        ui.Label(Width - Pad - 220f, y, 220f, 34f, StateText(nodeState), UiLayout.NormalFont, StateColour(nodeState),
            Align.Right);
        y += 38f;
        foreach (string line in node.Text ?? [])
            y = ui.Text(Pad, y, Inner, line, colour: EffectColour);
        if (nodeState == NodeState.Dormant)
            y = ui.Text(Pad, y + 4f, Inner, DormantText, UiLayout.SmallFont, Colour.Warn, 22f);
        y += 10f;

        string id = node.Id;
        switch (nodeState)
        {
            case NodeState.Start:
                return ui.Text(Pad, y, Inner, "The starting passive is always allocated.", UiLayout.SmallFont, Colour.Muted, 22f);
            case NodeState.Available:
                ui.Button(Pad, y, 220f, 40f, "Allocate", () => commands.Allocate(id), canAct);
                return y + 48f;
            case NodeState.Unavailable:
                return ui.Text(Pad, y, Inner, tree.WhyNot(node, state) ?? "", colour: Colour.Muted);
        }

        // Allocated or inactive: refund.
        if (!state.PresetUnlocked)
            return ui.Text(Pad, y, Inner, "The active Atlas tree is locked.", colour: Colour.Muted);
        if (!tree.RefundKeepsConnected(node, state))
            return ui.Text(Pad, y, Inner, "Refund the passives that depend on this one first.", colour: Colour.Bad);

        var costs = defs.Costs;
        if (state.FreeRespec || nodeState == NodeState.Dormant || costs.RefundRespecPoints <= 0)
        {
            ui.Button(Pad, y, 240f, 40f, "Refund (free)", () => commands.Refund(id, AtlasAscProtocol.PayRespec), canAct);
            return y + 48f;
        }

        bool enoughPoints = state.RespecPoints < 0 || state.RespecPoints >= costs.RefundRespecPoints;
        bool enoughGold = state.Gold < 0 || state.Gold >= costs.RefundGold;
        // "Refund Points" as the stock Atlas header names them ("5 Refund Points Left").
        ui.Button(Pad, y, WideButton, 40f, $"Refund: {N(costs.RefundRespecPoints)} Refund Points",
            () => commands.Refund(id, AtlasAscProtocol.PayRespec), canAct && enoughPoints);
        ui.Button(Pad + WideButton + 16f, y, Inner - WideButton - 16f, 40f,
            costs.RefundGold <= 0 ? "Refund: free" : $"Refund: {N(costs.RefundGold)} gold",
            () => commands.Refund(id, AtlasAscProtocol.PayGold), canAct && enoughGold);
        y += 48f;
        if (!enoughPoints)
            y = Line(ui, y, $"Not enough Atlas Refund Points (requires {N(costs.RefundRespecPoints)}).", Colour.Bad,
                UiLayout.SmallFont);
        return y;
    }

    // ---- texts ----

    static string StatusText(string status) => status switch
    {
        AtlasAscProtocol.StatusNoAtlas => "Unlock the Atlas of Worlds to use Atlas Ascendancy.",
        AtlasAscProtocol.StatusReadOnly =>
            "Your Atlas Ascendancy save comes from a newer version of the mod; it is read-only here.",
        AtlasAscProtocol.StatusUnreadable =>
            "Your Atlas Ascendancy save could not be read. Nothing can be changed until the server repairs it.",
        AtlasAscProtocol.StatusHardcoreDead => "A dead hardcore character cannot change the Atlas Ascendancy.",
        _ => $"Atlas Ascendancy is unavailable ({status}).",
    };

    static string StateText(NodeState state) => state switch
    {
        NodeState.Start => "Start",
        NodeState.Allocated => "Allocated",
        NodeState.Dormant => "Inactive",
        NodeState.Available => "Available",
        _ => "Unavailable",
    };

    static string StateColour(NodeState state) => state switch
    {
        NodeState.Start => Colour.Title,
        NodeState.Allocated => Colour.Good,
        NodeState.Dormant => Colour.Warn,
        NodeState.Available => Colour.Gold,
        _ => Colour.Dim,
    };

    static string SwitchCost(AtlasAscDefinitions defs) =>
        $"{N(defs.Costs.SwitchOrbs)} Orbs of Unmaking or {N(defs.Costs.SwitchGold)} gold";

    static string SwitchPrice(AtlasAscState state, AtlasAscDefinitions defs) =>
        state.FreeRespec ? "Changing is free on this server."
        : state.Switches == 0 ? "Your first change is free."
        : $"Changing costs {SwitchCost(defs)}.";

    /// <summary>The currencies the server could read ("-1" = unknown, left out).</summary>
    static string? Wallet(AtlasAscState state)
    {
        var parts = new List<string>(3);
        if (state.RespecPoints >= 0) parts.Add($"Refund Points: {N(state.RespecPoints)}");
        if (state.Gold >= 0) parts.Add($"Gold: {N(state.Gold)}");
        if (state.Orbs >= 0) parts.Add($"Orbs of Unmaking: {N(state.Orbs)}");
        // A visible separator: the wrapping text joins words with single spaces, so extra spaces would collapse.
        return parts.Count == 0 ? null : string.Join(" | ", parts);
    }

    static string ShortName(string name) =>
        name.StartsWith("The ", StringComparison.OrdinalIgnoreCase) ? name[4..] : name;

    static string Roman(int n) => n switch { 1 => "I", 2 => "II", 3 => "III", _ => N(n) };

    static string N(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    static TooltipContent NodeTooltip(AtlasAscNodeInfo node, NodeState state)
    {
        var effects = (node.Text ?? []).Select(t => new TooltipLine(t, EffectTooltipColour)).ToList();
        var notes = new List<TooltipLine> { new(StateText(state), MutedTooltipColour) };
        if (state == NodeState.Dormant) notes.Add(new TooltipLine(DormantText, MutedTooltipColour));
        notes.Add(new TooltipLine(FooterMaps, MutedTooltipColour));
        var sections = new List<TooltipSection>();
        if (effects.Count > 0) sections.Add(new TooltipSection(effects));
        sections.Add(new TooltipSection(notes));
        return new TooltipContent(node.Name, sections);
    }

    static TooltipContent AscendancyTooltip(AtlasAscAscendancyInfo asc)
    {
        var lines = new List<TooltipLine>();
        foreach (var node in asc.Nodes ?? [])
        {
            lines.Add(new TooltipLine(node.Start ? $"{node.Name} (start)" : node.Name));
            lines.AddRange((node.Text ?? []).Select(t => new TooltipLine(t, EffectTooltipColour)));
        }
        return TooltipContent.FromLines(asc.Name, lines);
    }

    // ---- window ----

    void Show(UiLayout ui, float height, bool waiting)
    {
        var game = context.Game;
        if (game.Screens.GetPanelControl(GamePanel.AtlasPassiveTree) is not { } parent)
        {
            DisposeWindow();
            return;
        }

        // The same panel as the one shown (a push that changed nothing, a click on the selected passive): keep it. The
        // host keeps every window, file and tooltip handle until the mod unloads, so rebuilding for nothing adds up.
        string signature = Signature(ui, height, waiting);
        if (_window is { IsOpen: true } current && signature == _signature)
        {
            Place(current, parent.Rect, height);
            return;
        }

        long seq = ++_seq;
        string path = $"Metadata/UI/Mods/AtlasAscendancy/Panel_{seq}.ui";
        IDisposable file = game.Files.RegisterVirtualTextFile(path, ui.Build($"atlasasc_panel_{seq}", height));
        var tooltips = new List<IDisposable>();
        IUiWindow? window = null;
        try
        {
            window = game.Ui.CreateWindowInto(parent, path, $"atlasascendancy.panel.{seq}");
            if (!window.IsOpen || window.NativeHandle == 0)
                throw new InvalidOperationException("The game did not create the Atlas Ascendancy panel.");
            window.SetSize(Width, height);
            foreach (var (id, text) in ui.Labels) window.Require<ILabel>(id).Text = text;
            foreach (var spec in ui.Buttons)
            {
                var button = window.Require<IButton>(spec.Id);
                button.Text = spec.Text;
                button.Enabled = spec.Enabled;
                bool enabled = spec.Enabled;
                var click = spec.OnClick;
                button.Clicked += () =>
                {
                    if (enabled) click();
                };
                if (spec.Tooltip is { } tooltip) tooltips.Add(game.Tooltips.AttachTooltip(button, tooltip));
            }
            window.UpdateLayout();
            Place(window, parent.Rect, height);
        }
        catch
        {
            foreach (var t in tooltips) t.Dispose();
            window?.Dispose();
            file.Dispose();
            throw;
        }

        DisposeWindow();
        _window = window;
        _signature = signature;
        _file = file;
        _tooltips = tooltips;
        var shown = window;
        window.Closed += () =>
        {
            // The game closed it (the Atlas screen or the HUD went away): forget it without touching it again.
            if (!ReferenceEquals(_window, shown)) return;
            _window = null;
            DisposeSideParts();
        };
    }

    void Place(IUiWindow window, UiRect panel, float height)
    {
        float x = panel.Width > 0 ? panel.X + OffsetX : OffsetX;
        float y = panel.Height > 0 ? panel.Y + OffsetY : OffsetY;
        if (_view == View.Confirm && _pickedInGame && ScreenWidth(panel) is var screen && screen > Width && panel.Height > height)
        {
            x = (screen - Width) / 2f;
            y = panel.Y + (panel.Height - height) / 2f;
        }
        if (y + height > ScreenBottom) y = Math.Max(8f, ScreenBottom - height);
        window.MoveTo(x, y);
    }

    /// <summary>The screen's width in UI units. The Atlas panel's rect does not tell it: that one is 2560 wide on every screen.</summary>
    float ScreenWidth(UiRect panel)
    {
        var camera = context.Game.Camera.GetState();
        return camera.TryScreenToUiPosition(camera.ViewportWidth, 0f, out float width, out _) && width > 0f ? width : panel.Width;
    }

    static string Signature(UiLayout ui, float height, bool waiting)
    {
        var text = new System.Text.StringBuilder(ui.Build("atlasasc_panel", height));
        text.Append('\n').Append(waiting);
        foreach (var (id, label) in ui.Labels) text.Append('\n').Append(id).Append('=').Append(label);
        foreach (var spec in ui.Buttons) text.Append('\n').Append(spec.Id).Append('=').Append(spec.Text).Append('|').Append(spec.Enabled);
        return text.ToString();
    }

    void DisposeWindow()
    {
        var window = _window;
        _window = null;
        _signature = null;
        DisposeSideParts();
        window?.Dispose();
    }

    void DisposeSideParts()
    {
        foreach (var t in _tooltips) t.Dispose();
        _tooltips = [];
        _file?.Dispose();
        _file = null;
    }
}
