using LocalExile.Client.Sdk;
using LocalExile.Client.Sdk.Engine;

namespace LocalExile.Mods.AtlasAscendancy.Client;

/// <summary>What the confirmation asks. <see cref="Second"/> null leaves only one button beside Cancel.</summary>
internal sealed record ConfirmQuestion(string Title, string Message, ConfirmButton First, ConfirmButton? Second = null);

internal sealed record ConfirmButton(string Text, bool Enabled = true);

/// <summary>
/// The game's own confirmation window (its stock layout, read from the game's files) over the Atlas passive tree. One
/// question at a time; it closes when it is answered, and its owner closes it when the question no longer applies.
/// </summary>
internal sealed class AscConfirm(IClientContext context) : IDisposable
{
    const string Layout = "Metadata/UI/InGameState/ConfirmationWindow.ui";
    const string WindowId = "atlasascendancy.confirm";

    IUiWindow? _window;
    IButton? _first;
    IButton? _second;
    ConfirmQuestion? _question;
    IDisposable? _next;
    bool _answered;

    public bool IsOpen => _window is { IsOpen: true };

    /// <summary>Shows <paramref name="question"/>; <paramref name="answer"/> gets 0 or 1 for the button pressed, null
    /// for Cancel. False when the game's window cannot be shown.</summary>
    public bool TryShow(ConfirmQuestion question, Action<int?> answer)
    {
        Close();
        var game = context.Game;
        if (game.Screens.GetPanelControl(GamePanel.AtlasPassiveTree) is not { } parent) return false;
        IUiWindow? window = null;
        try
        {
            window = game.Ui.CreateWindowInto(parent, Layout, WindowId);
            if (!window.IsOpen || window.NativeHandle == 0)
                throw new InvalidOperationException("the game did not create it");
            _first = window.Require<IButton>("action_button");
            _second = window.Require<IButton>("action_two_button");
            var cancel = window.Require<IButton>("cancel_button");
            _window = window;
            _answered = false;
            _first.Clicked += () => Answer(() => answer(0), _question?.First.Enabled == true);
            _second.Clicked += () => Answer(() => answer(1), _question?.Second?.Enabled == true);
            cancel.Clicked += () => Answer(() => answer(null), true);
            cancel.Text = "Cancel";
            cancel.Visible = true;
            var shown = window;
            window.Closed += () =>
            {
                // The game closed it (the Atlas screen or the HUD went away): forget it without touching it again.
                if (ReferenceEquals(_window, shown)) Forget();
            };
            Update(question);
            // The layout sizes itself to the message: centre it again once that has settled.
            _next = context.Scheduler.RunAfter(TimeSpan.Zero, Centre);
            return true;
        }
#pragma warning disable CA1031 // Any failure leaves the question to the mod's panel.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            context.Logger.Warn($"Atlas Ascendancy: cannot show the game's confirmation window ({ex.Message}); the panel asks instead.");
            Forget();
            window?.Dispose();
            return false;
        }
    }

    /// <summary>Changes the open question's texts and buttons (the player's gold or orbs changed).</summary>
    public void Update(ConfirmQuestion question)
    {
        if (_window is not { } window || question == _question) return;
        _question = question;
        window.Require<ILabel>("title_label").Text = question.Title;
        window.Require<ILabel>("message_label").Text = question.Message;
        Set(_first!, question.First);
        Set(_second!, question.Second);
        Centre();
    }

    public void Close()
    {
        var window = _window;
        Forget();
        window?.Dispose();
    }

    public void Dispose() => Close();

    static void Set(IButton button, ConfirmButton? spec)
    {
        button.Visible = spec is not null;
        if (spec is null) return;
        button.Text = spec.Text;
        button.Enabled = spec.Enabled;
    }

    /// <summary>Closes on the next frame, not inside the click of a button that closing destroys.</summary>
    void Answer(Action then, bool enabled)
    {
        if (!enabled || _answered || _window is null) return;
        _answered = true;
        _next?.Dispose();
        _next = context.Scheduler.RunAfter(TimeSpan.Zero, () =>
        {
            Close();
            then();
        });
    }

    void Forget()
    {
        _window = null;
        _first = _second = null;
        _question = null;
        _next?.Dispose();
        _next = null;
    }

    void Centre()
    {
        if (_window is not { } window || context.Game.Screens.GetPanelControl(GamePanel.AtlasPassiveTree) is not { } parent) return;
        window.UpdateLayout();
        UiRect size = window.Rect, panel = parent.Rect;
        if (size.Width <= 0f || size.Height <= 0f || panel.Height <= 0f) return;
        window.MoveTo((ScreenWidth(panel) - size.Width) / 2f, panel.Y + (panel.Height - size.Height) / 2f);
    }

    /// <summary>The screen's width in UI units. The Atlas panel's rect does not tell it: that one is 2560 wide on every screen.</summary>
    float ScreenWidth(UiRect panel)
    {
        var camera = context.Game.Camera.GetState();
        return camera.TryScreenToUiPosition(camera.ViewportWidth, 0f, out float width, out _) && width > 0f ? width : panel.Width;
    }
}
