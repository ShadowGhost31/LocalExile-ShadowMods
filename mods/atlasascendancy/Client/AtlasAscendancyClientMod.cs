using LocalExile.Client.Sdk;
using LocalExile.Client.Sdk.Engine;

namespace LocalExile.Mods.AtlasAscendancy.Client;

/// <summary>
/// LECE client half of <c>atlasascendancy</c>: an "Atlas Ascendancy" button in the Atlas passive tree's header toolbar
/// (<see cref="ScreenSlot.AtlasTreeHeader"/>) that opens a panel to choose an Atlas Ascendancy, allocate and refund its
/// passives and change it. On a LECE host with native Atlas ascendancy wheels (and the client data that adds the
/// ascendancies), the chosen ascendancy's passives are on a stock-style wheel below the Atlas tree instead (allocate by
/// clicking, refund in the Atlas tree's refund modes) and the panel keeps the points and the change of ascendancy.
/// Where the host also draws the game's ascendancy button, points box and choice window, nothing of the panel is left:
/// the game's button opens the wheel, the box shows the points left, and the header button opens the game's choice
/// window; a change is then confirmed, with its price, in the game's confirmation window.
/// Every click is a request to the server half (the mod's channel), which checks it, saves and answers with the new
/// state; the client only mirrors the server's rules to draw what can be clicked. The button appears only once the
/// server has answered, so a server without the server half shows nothing. Without this half the server's /atlasasc
/// chat command does the same.
/// </summary>
public sealed class AtlasAscendancyClientMod : IClientMod, IAscCommands, IWheelOwner
{
    const string ButtonId = "atlasascendancy.open";
    const string ButtonTooltip = "Choose or change your Atlas Ascendancy.";
    const string ToastTitle = "Atlas Ascendancy";
    const string NoAnswer = "The server did not answer. Try again.";
    const string Refused = "The server refused the change.";
    static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(5);
    const long RequestSpacingMs = 250;
    // The server answers "busy" to a change within 100 ms of the previous one.
    const long ChangeSpacingMs = 150;
    // After an answer the panel is rebuilt where the player just clicked (Allocate becomes Refund, Confirm becomes the
    // tree): actions stay off for a moment so a double click does not become a second, different change.
    static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(400);
    static readonly TimeSpan AreaRetryTime = TimeSpan.FromSeconds(2);

    IClientContext? _context;
    AscPanel? _panel;
    IAscWheels? _wheels;
    IAscChooser? _chooser;
    AscConfirm? _confirm;
    // The change the game's confirmation window asks about.
    (string From, string To)? _asked;
    // The header button was pressed while the state was old: open the choice window once the server has answered.
    bool _pickWhenFresh;
    AtlasAscDefinitions? _defs;
    AtlasAscState? _state;
    // A timeout lets the old panel draw again, but must not make an old state eligible for an automatic prompt.
    bool _choiceFresh;
    bool _choicePrompted;
    // The game's choice window is open for these definitions; and, when it is for a change, from this ascendancy.
    string? _offeredHash;
    string? _offeredFrom;
    // The highest Rev applied since the connection (or character) changed: an older state is dropped.
    long? _revFloor;
    ISlotAttachment? _button;
    string? _buttonText;
    bool _buttonFailed;
    bool _wantOpen;
    bool _panelFailed;
    bool _busy;
    // The change awaiting its answer came from the native tree UI: the answer is shown as a toast.
    bool _busyFromNative;
    string? _status;
    bool _statusIsError;
    string? _refetchedFor;
    long _lastRequest = -RequestSpacingMs;
    long _lastChange = -ChangeSpacingMs;
    IDisposable? _timeout;
    IDisposable? _redraw;
    IDisposable? _refetch;
    IDisposable? _rerequest;
    IDisposable? _settle;
    IDisposable? _staleTimeout;
    // The state may be old (another character, another Atlas tree, another connection) until the server answers.
    bool _stale;
    bool _unloading;
    // The Void Hunger vessel; null where the host cannot have it.
    AscVessel? _vessel;
    IDisposable? _areaAsk;
    int _statesSeen;

    public void Load(IClientContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        _unloading = false;
        _panel = new AscPanel(context, this);
        _wheels = CreateWheels(context);
        _chooser = CreateChooser(context);
        _confirm = new AscConfirm(context);
        if (_wheels is not null) _wheels.Visible = _wantOpen;
        context.TrackDisposable(context.Net.On<AtlasAscDefinitions>(defs => OnGameThread(() => OnDefinitions(defs))));
        context.TrackDisposable(context.Net.On<AtlasAscState>(state => OnGameThread(() => OnState(state))));
        context.TrackDisposable(context.Net.On<AtlasAscReply>(reply => OnGameThread(() => OnReply(reply))));
        context.Game.Screens.ScreenChanged += OnScreenChanged;
        context.Game.Screens.PreGameScreenChanged += OnPreGameScreenChanged;
        context.Game.Lifecycle.Disconnected += OnDisconnected;
        _vessel = CreateVessel(context);
        // A reload while in game: ask now, so the button is ready when the Atlas opens.
        if (context.Game.Screens.IsInGame) Request();
        context.Logger.Info("Atlas Ascendancy client loaded (button on the Atlas passive tree header).");
    }

    public void Unload()
    {
        _unloading = true;
        if (_context is { } ctx)
        {
            ctx.Game.Screens.ScreenChanged -= OnScreenChanged;
            ctx.Game.Screens.PreGameScreenChanged -= OnPreGameScreenChanged;
            ctx.Game.Lifecycle.Disconnected -= OnDisconnected;
        }
        _wheels?.Dispose();
        _wheels = null;
        _chooser?.Dispose();
        _chooser = null;
        _confirm?.Dispose();
        _confirm = null;
        _asked = null;
        _pickWhenFresh = false;
        _offeredHash = _offeredFrom = null;
        _choiceFresh = _choicePrompted = false;
        _timeout?.Dispose();
        _timeout = null;
        _redraw?.Dispose();
        _redraw = null;
        _refetch?.Dispose();
        _refetch = null;
        _rerequest?.Dispose();
        _rerequest = null;
        _settle?.Dispose();
        _settle = null;
        _staleTimeout?.Dispose();
        _staleTimeout = null;
        _vessel?.Dispose();
        _vessel = null;
        _areaAsk?.Dispose();
        _areaAsk = null;
        _panel?.Dispose();
        _panel = null;
        _button?.Dispose();
        _button = null;
        _buttonText = null;
        _defs = null;
        _state = null;
        _context = null;
    }

    IAscWheels? CreateWheels(IClientContext ctx)
    {
        try
        {
            return WheelProbe.Create(ctx, this);
        }
        catch (Exception ex) when (ex is MissingMemberException or TypeLoadException)
        {
            // An older LECE host: no IGameServices.AtlasAscendancy (or its types). The panel does everything.
            ctx.Logger.Info("Atlas Ascendancy: this LECE host has no native Atlas ascendancy wheels; the panel shows the passives.");
            return null;
        }
#pragma warning disable CA1031 // The wheel is an extra: a failing host must not stop the panel from loading.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            ctx.Logger.Error($"Atlas Ascendancy: cannot use the native Atlas ascendancy wheels ({ex.Message}); the panel shows the passives.");
            return null;
        }
    }

    // ---- the Void Hunger vessel ----

    AscVessel? CreateVessel(IClientContext ctx)
    {
        try
        {
            return VesselProbe.Create(ctx, OnAreaEntered);
        }
        catch (Exception ex) when (ex is MissingMemberException or TypeLoadException)
        {
            ctx.Logger.Warn("Atlas Ascendancy: this LECE host cannot draw the Void Hunger vessel; everything else works.");
            return null;
        }
#pragma warning disable CA1031 // The vessel is decoration: a failing host must not stop the mod from loading.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            ctx.Logger.Warn($"Atlas Ascendancy: cannot set up the Void Hunger vessel ({ex.Message}); everything else works.");
            return null;
        }
    }

    /// <summary>A new area is a new connection: the server sends the vessel only after we have spoken on it.</summary>
    void OnAreaEntered()
    {
        if (_context is not { } ctx) return;
        _areaAsk?.Dispose();
        int seen = _statesSeen;
        _areaAsk = ctx.Scheduler.RunAfter(TimeSpan.FromMilliseconds(RequestSpacingMs), () =>
        {
            if (_unloading) return;
            Request();
            // A request the server dropped is not answered: ask once more.
            _areaAsk = ctx.Scheduler.RunAfter(AreaRetryTime, () =>
            {
                _areaAsk = null;
                if (!_unloading && _statesSeen == seen) Request();
            });
        });
    }

    // ---- the game's choice window (the first choice, and picking the ascendancy to change to) ----

    static IAscChooser? CreateChooser(IClientContext context)
    {
        try
        {
            return ChooserProbe.Create(context);
        }
        catch (Exception ex) when (ex is MissingMemberException or TypeLoadException)
        {
            return null; // An older host has no chooser types; the panel still offers the choice.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            context.Logger.Warn($"Atlas Ascendancy: cannot use the native chooser ({ex.Message}); use the panel.");
            return null;
        }
    }

    /// <summary><paramref name="from"/>: the ascendancy to change, null for the first choice.</summary>
    bool CanOfferChoice(string hash, string? from) =>
        !_unloading && _choiceFresh && !_stale
        && _state is { Status: AtlasAscProtocol.StatusOk } state && state.Choice == from
        && (from is not null || state.Unlocked)
        && state.DefinitionsHash == hash && _defs?.Hash == hash
        && _context?.Game.Screens.IsPanelOpen(GamePanel.AtlasPassiveTree) == true;

    void UpdateChooser()
    {
        if (_offeredHash is { } hash && !CanOfferChoice(hash, _offeredFrom)) CloseChooser();
        UpdateQuestion();
        if (_pickWhenFresh && _choiceFresh)
        {
            _pickWhenFresh = false;
            if (NativeOnly) PickInGame();
        }
        if (!_choicePrompted && _panel is { IsShown: false }) TryOpenChooser(from: null);
    }

    /// <summary>The game's own windows cover everything the panel does, so the panel stays away.</summary>
    bool NativeOnly =>
        _chooser is { IsAvailable: true } && _wheels is { NativeUi: true } wheels
        && _state is { Status: AtlasAscProtocol.StatusOk } state && (state.Choice is null || wheels.IsShowing);

    /// <summary>The header button without the panel: opens the game's choice window, or says why there is none.</summary>
    void PickInGame()
    {
        if (_state is not { } state) return;
        if (state.Choice is null && !state.Unlocked)
            Notify("noop", "Complete every regular Atlas bonus objective to unlock " +
                $"({AscPanel.N(state.MapsDone)}/{AscPanel.N(state.MapsTotal)}).");
        else if (!_choiceFresh)
        {
            _pickWhenFresh = true;
            Request();
        }
        else if (!TryOpenChooser(state.Choice) && !_busy)
            SetOpen(true);
    }

    bool TryOpenChooser(string? from)
    {
        if (_busy || _chooser is not { } chooser || _defs is not { Hash: { Length: > 0 } hash,
                Ascendancies: { Count: >= 1 and <= 3 } choices } || !CanOfferChoice(hash, from))
            return false;

        var ids = choices.Select(choice => choice?.Id ?? "").ToArray();
        if (ids.Any(string.IsNullOrWhiteSpace) || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length) return false;
        // The window has no room for a price: a change is only picked there and confirmed afterwards.
        string text = from is null
            ? "Choose your Atlas Ascendancy. Its passives change the Maps you open."
            : $"You are {AscendancyName(from)}. Choose a new Atlas Ascendancy. You will confirm the price before it changes.";
        if (!chooser.TryShow(ids, text, id => OnChosen(hash, from, id), OnChooserClosed)) return false;

        _offeredHash = hash;
        _offeredFrom = from;
        if (from is null)
        {
            _choicePrompted = true;
            _wantOpen = false;
        }
        return true;
    }

    void OnChosen(string hash, string? from, string id)
    {
        if (!CanOfferChoice(hash, from)) return;
        if (from is null)
        {
            // The choice request stays separate from paid switching, even if newer state arrives while the
            // native window is closing. The server alone decides whether the initial choice is still allowed.
            if (!Act(new AtlasAscChoose(id), fromNative: true))
                Notify(AtlasAscProtocol.CodeBusy, "The choice was not sent. Open Atlas Ascendancy to try again.");
            return;
        }

        // Nothing is sent yet: the price comes first.
        _offeredHash = _offeredFrom = null;
        if (id == from) Notify("noop", $"{AscendancyName(id)} is already your Atlas Ascendancy.");
        else AskSwitch(from, id);
        Redraw();
    }

    /// <summary>Asks to confirm (and pay for) the change in the game's confirmation window, else in the panel.</summary>
    void AskSwitch(string from, string to)
    {
        _asked = (from, to);
        if (Question(to) is { } question && _confirm?.TryShow(question, button => OnSwitchAnswer(to, button)) == true) return;
        _asked = null;
        _panel?.ConfirmSwitch(to);
        _wantOpen = true;
    }

    ConfirmQuestion? Question(string to)
    {
        if (_state is not { } state || _defs is not { } defs) return null;
        string title = $"Change to {AscendancyName(to)}?";
        const string refunded = "All Atlas Ascendancy passives on Atlas trees I, II and III will be refunded.";
        if (state.FreeRespec || state.Switches == 0)
            return new ConfirmQuestion(title, refunded + " This change is free.", new ConfirmButton("Change"));

        string wallet = state.Gold >= 0 && state.Orbs >= 0
            ? $" You have {AscPanel.N(state.Gold)} gold and {AscPanel.N(state.Orbs)} Orbs of Unmaking."
            : "";
        return new ConfirmQuestion(title, $"{refunded} This costs {AscPanel.SwitchCost(defs)}.{wallet}",
            new ConfirmButton($"{AscPanel.N(defs.Costs.SwitchGold)} Gold", state.Gold < 0 || state.Gold >= defs.Costs.SwitchGold),
            new ConfirmButton($"{AscPanel.N(defs.Costs.SwitchOrbs)} Orbs", state.Orbs < 0 || state.Orbs >= defs.Costs.SwitchOrbs));
    }

    void OnSwitchAnswer(string to, int? button)
    {
        _asked = null;
        Redraw();
        if (button is null) return;
        // A free change has one button; the server ignores how it is paid.
        bool gold = button == 0 && _state is { FreeRespec: false, Switches: > 0 };
        if (!Act(new AtlasAscSwitch(to, gold ? AtlasAscProtocol.PayGold : AtlasAscProtocol.PayOrbs, Confirm: true), fromNative: true))
            Notify(AtlasAscProtocol.CodeBusy, "The change was not sent. Try again.");
    }

    /// <summary>Keeps the open question true to the state: closes it when it no longer applies.</summary>
    void UpdateQuestion()
    {
        if (_asked is not { } asked) return;
        if (_confirm is not { IsOpen: true } confirm)
        {
            _asked = null;
            return;
        }
        if (_state is { Status: AtlasAscProtocol.StatusOk } state && state.Choice == asked.From
            && _defs?.Hash == state.DefinitionsHash && Question(asked.To) is { } question
            && _context?.Game.Screens.IsPanelOpen(GamePanel.AtlasPassiveTree) == true)
            confirm.Update(question);
        else
            CloseQuestion();
    }

    void CloseQuestion()
    {
        _asked = null;
        _confirm?.Close();
    }

    void OnChooserClosed(bool failed)
    {
        bool switching = _offeredFrom is not null;
        _offeredHash = _offeredFrom = null;
        if (!switching) return;
        if (failed) _panel?.PickSwitch();
        Redraw();
    }

    string AscendancyName(string id) => _defs?.Ascendancies?.FirstOrDefault(asc => asc?.Id == id)?.Name ?? id;

    void CloseChooser()
    {
        _offeredHash = _offeredFrom = null;
        _chooser?.Close();
    }

    void ResetChoicePrompt()
    {
        _choiceFresh = _choicePrompted = _pickWhenFresh = false;
        CloseChooser();
        CloseQuestion();
    }

    // ---- server messages ----

    void OnDefinitions(AtlasAscDefinitions? defs)
    {
        if (defs?.Hash is null) return;
        _defs = defs;
        UpdateWheels();
        UpdateChooser();
        if (_state is not null) Draw();
    }

    void OnState(AtlasAscState? state)
    {
        if (state is null || _context is not { } ctx) return;
        _statesSeen++;
        // "internal" and "busy" answers carry no state (older servers sent them as states), and a state older than the
        // one held (by Rev) is dropped: keep the one we have, use only the answer.
        bool carriesState = state.Code is not (AtlasAscProtocol.CodeInternal or AtlasAscProtocol.CodeBusy)
            && WheelModel.AcceptsState(_revFloor, state);
        if (carriesState)
        {
            // A newer state that answers nothing came from a change made elsewhere (a chat command, points earned): the
            // last answer shown no longer describes what is drawn.
            if (state.Code is null && !_busy && _state is { } held && held.Rev != state.Rev) _status = null;
            _state = state;
            _revFloor = WheelModel.FloorAfter(_revFloor, state);
            _choiceFresh = true;
            _stale = false;
            _staleTimeout?.Dispose();
            _staleTimeout = null;
        }
        if (state.Code is not null) Answered(state.Code, state.Message);

        // The server sends definitions before the state whenever our hash differs; ask once more if they got lost
        // (a little later: the server drops a request within 100 ms of the previous one).
        if (state.DefinitionsHash is { Length: > 0 } hash && _defs?.Hash != hash && _refetchedFor != hash)
        {
            _refetchedFor = hash;
            _refetch?.Dispose();
            _refetch = ctx.Scheduler.RunAfter(TimeSpan.FromMilliseconds(RequestSpacingMs), () =>
            {
                _refetch = null;
                if (!_unloading && _defs?.Hash != hash) _context?.Net.Send(new AtlasAscRequest(null));
            });
        }

        UpdateButton();
        UpdateWheels();
        UpdateChooser();
        Draw();
    }

    void OnReply(AtlasAscReply? reply)
    {
        if (reply?.Code is null || _context is not { } ctx) return;
        Answered(reply.Code, reply.Message);
        // A change was done but its state could not be sent: what is drawn is old, so no change goes out until the
        // state arrives; ask for it (after the server's spacing).
        if (reply.Code == "ok")
        {
            MarkStale();
            _rerequest?.Dispose();
            _rerequest = ctx.Scheduler.RunAfter(TimeSpan.FromMilliseconds(RequestSpacingMs), () =>
            {
                _rerequest = null;
                // A change in flight brings its own state; a request now would only be answered "busy".
                if (!_unloading && !_busy) Request();
            });
        }
        Draw();
    }

    /// <summary>The answer to our change (or a refusal): the next click may go, after a moment.</summary>
    void Answered(string code, string? message)
    {
        if (_context is not { } ctx) return;
        bool fromNative = _busy && _busyFromNative;
        _busy = false;
        _busyFromNative = false;
        _timeout?.Dispose();
        _timeout = null;
        _status = message;
        _statusIsError = code is not ("ok" or "noop");
        if (fromNative) Notify(code, message);
        _settle?.Dispose();
        _settle = ctx.Scheduler.RunAfter(SettleTime, () =>
        {
            _settle = null;
            Draw();
        });
    }

    /// <summary>Tells the player the answer to a native UI action: a toast, else a local chat line.</summary>
    void Notify(string code, string? message)
    {
        if (_context is not { } ctx) return;
        bool good = code is "ok" or "noop";
        string? text = string.IsNullOrWhiteSpace(message) ? good ? null : Refused : message;
        if (text is null) return;
        var severity = code switch
        {
            "ok" => ToastSeverity.Success,
            "noop" => ToastSeverity.Info,
            AtlasAscProtocol.CodeInternal => ToastSeverity.Error,
            _ => ToastSeverity.Warning,
        };
        try
        {
            ctx.Game.Toasts.Show(ToastTitle, text, severity, TimeSpan.FromSeconds(good ? 3 : 6));
        }
#pragma warning disable CA1031 // A failed toast falls back to a chat line; it must not take the click handling down.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            ctx.Logger.Warn($"Atlas Ascendancy: cannot show a toast ({ex.Message}).");
            try
            {
                ctx.Game.Chat.AddLocalMessage(text, ToastTitle, good ? 0xFF88CC88u : 0xFFFF8866u);
            }
#pragma warning disable CA1031
            catch (Exception chatEx)
#pragma warning restore CA1031
            {
                ctx.Logger.Warn($"Atlas Ascendancy: cannot show a chat line ({chatEx.Message}): {text}");
            }
        }
    }

    // ---- connection ----

    void OnDisconnected(string? _) => OnGameThread(ConnectionChanged);

    void OnPreGameScreenChanged(PreGameScreenChangedEventArgs e)
    {
        // Character select or login: the next state may be another character's or league's.
        if (e.Previous == PreGameScreen.InGame && e.Current != PreGameScreen.InGame) OnGameThread(ConnectionChanged);
    }

    void ConnectionChanged()
    {
        // The contract: drop the cache when the connection changes. The state stays drawn until the next one, but no
        // change goes out before it (the Rev order starts again).
        _revFloor = null;
        _stale = true;
        _staleTimeout?.Dispose();
        _staleTimeout = null;
        ResetChoicePrompt();
        CancelBusy();
        Draw();
    }

    void IWheelOwner.OnWheelSessionEnded()
    {
        // Disconnect or character change: the host cleared the wheel; it is shown again once the new state arrives.
        _state = null;
        _revFloor = null;
        _stale = false;
        ResetChoicePrompt();
        CancelBusy();
        UpdateWheels();
        if (_context?.Game.Screens.IsPanelOpen(GamePanel.AtlasPassiveTree) == true) Request();
        Draw();
    }

    void CancelBusy()
    {
        _busy = false;
        _busyFromNative = false;
        _status = null;
        _timeout?.Dispose();
        _timeout = null;
        _rerequest?.Dispose();
        _rerequest = null;
    }

    // ---- wheel ----

    void UpdateWheels()
    {
        if (_unloading || _wheels is null || _context is not { } ctx) return;
        try
        {
            _wheels.Update(_defs, _state);
        }
#pragma warning disable CA1031 // The wheel is an extra: on any failure drop it and let the panel show the passives.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            ctx.Logger.Error($"Atlas Ascendancy: the native wheel failed; the panel shows the passives: {ex}");
            var wheels = _wheels;
            _wheels = null;
            try
            {
                wheels.Dispose();
            }
#pragma warning disable CA1031
            catch (Exception disposeEx)
#pragma warning restore CA1031
            {
                ctx.Logger.Warn($"Atlas Ascendancy: cannot dispose the native wheel ({disposeEx.Message}).");
            }
        }
    }

    void IWheelOwner.OnWheelAction(WheelAction action)
    {
        if (_state?.Status != AtlasAscProtocol.StatusOk) return;
        if (action.Pay is null)
            Act(new AtlasAscAllocate(action.Node), fromNative: true);
        else
            Act(new AtlasAscRefund(action.Node, action.Pay), fromNative: true);
    }

    void IWheelOwner.OnWheelChanged()
    {
        // The stock points box may have come or gone: the header button shows the points only without it.
        UpdateButton();
        UpdateChooser();
        Redraw();
    }

    void IWheelOwner.OnWheelAttached()
    {
        // The Atlas opened with the wheel: make sure what it draws is current.
        if (_state is null || _stale) Request();
    }

    // ---- screen and header button ----

    void OnScreenChanged(ScreenChangedEventArgs e)
    {
        if (e.Panel != GamePanel.AtlasPassiveTree) return;
        OnGameThread(() =>
        {
            if (e.IsOpen)
            {
                if (!_busy) Request();
                UpdateChooser();
            }
            else
            {
                _pickWhenFresh = false;
                CloseChooser();
                CloseQuestion();
            }
            Draw();
        });
    }

    void UpdateButton()
    {
        if (_context is not { } ctx || _state is not { } state || _buttonFailed) return;
        // With the stock points box in the Atlas header (and the stock button on the wheel) the points are there.
        string text = state.Choice is null || (_wheels is { NativeUi: true, IsShowing: true })
            ? "Atlas Ascendancy"
            : $"Atlas Ascendancy ({AscTree.Spent(state)}/{state.Earned})";
        if (_button is not null && text == _buttonText) return;

        // A slot button's text is fixed when it is registered: register it again with the new text.
        _button?.Dispose();
        _button = null;
        try
        {
            _button = ctx.Game.Screens.RegisterSlotButton(ScreenSlot.AtlasTreeHeader, ButtonId, text, Toggle,
                new SlotAttachmentOptions(Order: 50, Width: Math.Max(200f, 24f + 11.5f * text.Length), Height: 34f,
                    Spacing: 6f, Tooltip: ButtonTooltip));
            _buttonText = text;
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException)
        {
            _buttonFailed = true;
            ctx.Logger.Warn($"Atlas Ascendancy: cannot add the Atlas tree header button ({ex.Message}). Use /atlasasc.");
            // Without the button nothing could show the wheel: show it always.
            if (_wheels is not null) _wheels.Visible = true;
        }
    }

    /// <summary>The header button opens or closes the game's choice window; on hosts without the game's windows, the
    /// panel and, with it, the native wheel.</summary>
    void Toggle()
    {
        if (_panel is null) return;
        if (!_panel.IsShown && NativeOnly)
        {
            bool open = _offeredHash is not null || _confirm is { IsOpen: true };
            CloseChooser();
            CloseQuestion();
            if (!open) PickInGame();
            return;
        }
        if (!_panel.IsShown && TryOpenChooser(from: null)) return;
        SetOpen(!_panel.IsShown);
    }

    void SetOpen(bool open)
    {
        if (_offeredFrom is not null) CloseChooser();
        CloseQuestion();
        _wantOpen = open;
        _panelFailed = false;
        if (_wheels is not null) _wheels.Visible = open;
        if (open) Request();
        Draw();
    }

    // ---- panel ----

    void Draw()
    {
        if (_unloading || _context is not { } ctx || _panel is null) return;
        // While the game's windows ask about a change, the panel makes room for them.
        if (!_wantOpen || _panelFailed || _offeredFrom is not null || _confirm is { IsOpen: true } || !ctx.Game.Screens.IsPanelOpen(GamePanel.AtlasPassiveTree))
        {
            _panel.Hide();
            return;
        }

        try
        {
            _panel.Render(new PanelData(_defs, _state, _busy, _status, _statusIsError, Hold: _stale || _settle is not null,
                Wheel: _wheels?.IsShowing == true, NativeButton: _wheels is { NativeUi: true, IsShowing: true }));
        }
#pragma warning disable CA1031 // A broken panel must not take the game down; the chat command still works.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _panelFailed = true;
            _panel.Hide();
            ctx.Logger.Error($"Atlas Ascendancy: cannot show the panel: {ex}");
        }
    }

    void IAscCommands.Choose(string ascendancy) => Act(new AtlasAscChoose(ascendancy));

    void IAscCommands.Allocate(string node) => Act(new AtlasAscAllocate(node));

    void IAscCommands.Refund(string node, string pay) => Act(new AtlasAscRefund(node, pay));

    void IAscCommands.Switch(string ascendancy, string pay) => Act(new AtlasAscSwitch(ascendancy, pay, Confirm: true));

    bool IAscCommands.TryPickSwitchInGame()
    {
        if (_state?.Choice is not { } current || !TryOpenChooser(current)) return false;
        Redraw();
        return true;
    }

    void IAscCommands.ClosePanel()
    {
        _wantOpen = false;
        if (_wheels is not null) _wheels.Visible = false;
        Redraw();
    }

    void IAscCommands.Redraw() => Redraw();

    void Redraw()
    {
        // Called from the panel's own buttons: rebuild on the next frame, not inside the click of a control that the
        // rebuild destroys.
        if (_unloading || _context is not { } ctx) return;
        _redraw?.Dispose();
        _redraw = ctx.Scheduler.RunAfter(TimeSpan.Zero, () =>
        {
            _redraw = null;
            Draw();
        });
    }

    /// <summary>Sends one change and waits for its answer; the server takes one at a time and drops extra clicks. A
    /// native action skips the panel's settle time but keeps the server's spacing between changes.</summary>
    bool Act<T>(T message, bool fromNative = false)
    {
        if (_busy || _stale || (_settle is not null && !fromNative) || _unloading || _context is not { } ctx) return false;
        long now = Environment.TickCount64;
        if (now - _lastChange < ChangeSpacingMs) return false;
        _lastChange = now;
        ctx.Net.Send(message);
        _busy = true;
        _busyFromNative = fromNative;
        _status = null;
        _timeout?.Dispose();
        _timeout = ctx.Scheduler.RunAfter(AnswerTimeout, () =>
        {
            _timeout = null;
            if (!_busy || _unloading) return;
            if (_busyFromNative) Notify(AtlasAscProtocol.CodeInternal, NoAnswer);
            _busy = false;
            _busyFromNative = false;
            _status = NoAnswer;
            _statusIsError = true;
            // The server may have made the change anyway: ask what it holds now.
            Request();
            Draw();
        });
        Redraw();
        return true;
    }

    void Request()
    {
        if (_context is not { } ctx) return;
        // Opening the Atlas and a click can ask within a few milliseconds; the server drops requests closer than 100 ms.
        long now = Environment.TickCount64;
        if (now - _lastRequest < RequestSpacingMs) return;
        _lastRequest = now;

        // Until the answer, what the panel shows may belong to another character or Atlas tree: no actions.
        MarkStale();
        ctx.Net.Send(new AtlasAscRequest(_defs?.Hash));
    }

    /// <summary>What is drawn may be old until the next state: no change goes out (for at most the answer timeout).</summary>
    void MarkStale()
    {
        if (_context is not { } ctx) return;
        _stale = true;
        _choiceFresh = false;
        CloseChooser();
        _staleTimeout?.Dispose();
        _staleTimeout = ctx.Scheduler.RunAfter(AnswerTimeout, () =>
        {
            _staleTimeout = null;
            if (!_stale || _unloading) return;
            _stale = false;
            if (_pickWhenFresh)
            {
                _pickWhenFresh = false;
                Notify(AtlasAscProtocol.CodeInternal, NoAnswer);
            }
            Draw();
        });
    }

    void OnGameThread(Action action)
    {
        if (_unloading || _context is not { } ctx) return;
        if (ctx.Scheduler.IsOnGameThread)
        {
            action();
            return;
        }
        ctx.Scheduler.RunOnGameThread(() =>
        {
            if (!_unloading) action();
        });
    }
}
