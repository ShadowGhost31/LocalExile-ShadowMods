using LocalExile.Client.Sdk;
using LocalExile.Client.Sdk.Engine;

namespace LocalExile.Mods.AtlasAscendancy.Client;

/// <summary>
/// LECE client half of <c>atlasascendancy</c>: an "Atlas Ascendancy" button in the Atlas passive tree's header toolbar
/// (<see cref="ScreenSlot.AtlasTreeHeader"/>) that opens a panel to choose an Atlas Ascendancy, allocate and refund its
/// passives and change it. Every click is a request to the server half (the mod's channel), which checks it, saves and
/// answers with the new state; the panel only mirrors the server's rules to enable its buttons. The button appears only
/// once the server has answered, so a server without the server half shows nothing. Without this half the server's
/// /atlasasc chat command does the same.
/// </summary>
public sealed class AtlasAscendancyClientMod : IClientMod, IAscCommands
{
    const string ButtonId = "atlasascendancy.open";
    const string ButtonTooltip = "Open or close the Atlas Ascendancy panel.";
    const string NoAnswer = "The server did not answer. Try again.";
    static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(5);
    const long RequestSpacingMs = 250;
    // After an answer the panel is rebuilt where the player just clicked (Allocate becomes Refund, Confirm becomes the
    // tree): actions stay off for a moment so a double click does not become a second, different change.
    static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(400);

    IClientContext? _context;
    AscPanel? _panel;
    AtlasAscDefinitions? _defs;
    AtlasAscState? _state;
    ISlotAttachment? _button;
    string? _buttonText;
    bool _buttonFailed;
    bool _wantOpen;
    bool _panelFailed;
    bool _busy;
    string? _status;
    bool _statusIsError;
    string? _refetchedFor;
    long _lastRequest = -RequestSpacingMs;
    IDisposable? _timeout;
    IDisposable? _redraw;
    IDisposable? _refetch;
    IDisposable? _settle;
    IDisposable? _staleTimeout;
    // The state may be old (another character, another Atlas tree) until the server answers the last request.
    bool _stale;
    bool _unloading;

    public void Load(IClientContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        _unloading = false;
        _panel = new AscPanel(context, this);
        context.TrackDisposable(context.Net.On<AtlasAscDefinitions>(defs => OnGameThread(() => OnDefinitions(defs))));
        context.TrackDisposable(context.Net.On<AtlasAscState>(state => OnGameThread(() => OnState(state))));
        context.Game.Screens.ScreenChanged += OnScreenChanged;
        // A reload while in game: ask now, so the button is ready when the Atlas opens.
        if (context.Game.Screens.IsInGame) Request();
        context.Logger.Info("Atlas Ascendancy client loaded (button on the Atlas passive tree header).");
    }

    public void Unload()
    {
        _unloading = true;
        if (_context is { } ctx) ctx.Game.Screens.ScreenChanged -= OnScreenChanged;
        _timeout?.Dispose();
        _timeout = null;
        _redraw?.Dispose();
        _redraw = null;
        _refetch?.Dispose();
        _refetch = null;
        _settle?.Dispose();
        _settle = null;
        _staleTimeout?.Dispose();
        _staleTimeout = null;
        _panel?.Dispose();
        _panel = null;
        _button?.Dispose();
        _button = null;
        _buttonText = null;
        _defs = null;
        _state = null;
        _context = null;
    }

    // ---- server messages ----

    void OnDefinitions(AtlasAscDefinitions? defs)
    {
        if (defs?.Hash is null) return;
        _defs = defs;
        if (_state is not null) Draw();
    }

    void OnState(AtlasAscState? state)
    {
        if (state is null || _context is not { } ctx) return;
        // "internal" and "busy" answers carry no state: keep the one we have, show only the message.
        bool carriesState = state.Code is not (AtlasAscProtocol.CodeInternal or AtlasAscProtocol.CodeBusy);
        if (carriesState)
        {
            _state = state;
            _stale = false;
            _staleTimeout?.Dispose();
            _staleTimeout = null;
        }
        if (state.Code is not null)
        {
            // The answer to our change (or a refusal): the next click may go, after a moment.
            _busy = false;
            _timeout?.Dispose();
            _timeout = null;
            _status = state.Message;
            _statusIsError = state.Code is not ("ok" or "noop");
            _settle?.Dispose();
            _settle = ctx.Scheduler.RunAfter(SettleTime, () =>
            {
                _settle = null;
                Draw();
            });
        }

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
        Draw();
    }

    // ---- screen and header button ----

    void OnScreenChanged(ScreenChangedEventArgs e)
    {
        if (e.Panel != GamePanel.AtlasPassiveTree) return;
        OnGameThread(() =>
        {
            if (e.IsOpen) Request();
            Draw();
        });
    }

    void UpdateButton()
    {
        if (_context is not { } ctx || _state is not { } state || _buttonFailed) return;
        string text = state.Choice is null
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
        }
    }

    void Toggle()
    {
        if (_panel is null) return;
        _wantOpen = !_panel.IsShown;
        _panelFailed = false;
        if (_wantOpen) Request();
        Draw();
    }

    // ---- panel ----

    void Draw()
    {
        if (_unloading || _context is not { } ctx || _panel is null) return;
        if (!_wantOpen || _panelFailed || !ctx.Game.Screens.IsPanelOpen(GamePanel.AtlasPassiveTree))
        {
            _panel.Hide();
            return;
        }

        try
        {
            _panel.Render(new PanelData(_defs, _state, _busy, _status, _statusIsError, Hold: _stale || _settle is not null));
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

    void IAscCommands.ClosePanel()
    {
        _wantOpen = false;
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

    /// <summary>Sends one change and waits for its answer; the server takes one at a time and drops extra clicks.</summary>
    void Act<T>(T message)
    {
        if (_busy || _stale || _settle is not null || _unloading || _context is not { } ctx) return;
        ctx.Net.Send(message);
        _busy = true;
        _status = null;
        _timeout?.Dispose();
        _timeout = ctx.Scheduler.RunAfter(AnswerTimeout, () =>
        {
            _timeout = null;
            if (!_busy || _unloading) return;
            _busy = false;
            _status = NoAnswer;
            _statusIsError = true;
            Draw();
        });
        Redraw();
    }

    void Request()
    {
        if (_context is not { } ctx) return;
        // Opening the Atlas and a click can ask within a few milliseconds; the server drops requests closer than 100 ms.
        long now = Environment.TickCount64;
        if (now - _lastRequest < RequestSpacingMs) return;
        _lastRequest = now;
        ctx.Net.Send(new AtlasAscRequest(_defs?.Hash));

        // Until the answer, what the panel shows may belong to another character or Atlas tree: no actions.
        _stale = true;
        _staleTimeout?.Dispose();
        _staleTimeout = ctx.Scheduler.RunAfter(AnswerTimeout, () =>
        {
            _staleTimeout = null;
            if (!_stale || _unloading) return;
            _stale = false;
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
