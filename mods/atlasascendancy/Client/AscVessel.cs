using System.Diagnostics;
using LocalExile.Client.Sdk;
using LocalExile.Client.Sdk.Engine;

namespace LocalExile.Mods.AtlasAscendancy.Client;

/// <summary>Keeps the vessel's SDK types out of the mod class, so an older host can load the rest.</summary>
internal static class VesselProbe
{
    public static AscVessel Create(IClientContext context, Action areaEntered) => AscVessel.Start(context, areaEntered);
}

/// <summary>
/// The Void Hunger vessel over the mana globe, fed by <see cref="AtlasAscHunger"/>. It is drawn on the overlay's screen
/// draw list, which takes no input, and is left out while a game window covers its place, because the overlay is above
/// all of the game's UI. It shows only after a message of the current area.
/// </summary>
sealed class AscVessel : IDisposable
{
    /// <summary>The windows that reach the bottom right corner, or take the whole screen.</summary>
    const GamePanel Covering = GamePanel.Inventory | GamePanel.RightSide | GamePanel.PassiveTree
        | GamePanel.AtlasPassiveTree | GamePanel.EscapeMenu | GamePanel.DeathScreen | GamePanel.TradeMarket
        | GamePanel.CurrencyExchange | GamePanel.Cosmetics | GamePanel.MapDevice | GamePanel.MercenaryEncounter;

    static readonly TimeSpan BackendWait = TimeSpan.FromSeconds(10);

    readonly IClientContext _context;
    readonly Action _areaEntered;
    readonly IOverlayService _overlay;
    readonly IScreensService _screens;
    readonly IInputService _input;
    readonly VesselLevel _level = new();
    readonly VesselQuad[] _quads = new VesselQuad[VesselScene.MaxQuads];
    // By texture set (small, large) and VesselTexture.
    readonly OverlayTextureHandle[][] _textures = [new OverlayTextureHandle[5], new OverlayTextureHandle[5]];
    readonly bool[] _loaded = new bool[2];
    IDisposable? _renderer, _backendCheck;
    string _label = "";
    // The window's size in mouse pixels for a display size, so the camera is not read every frame.
    float _displayWidth, _displayHeight, _windowWidth, _windowHeight;
    bool _shown, _failed, _warned, _disposed;

    public static AscVessel Start(IClientContext context, Action areaEntered)
    {
        var vessel = new AscVessel(context, areaEntered);
        try
        {
            vessel.Subscribe();
        }
        catch
        {
            vessel.Dispose();
            throw;
        }
        return vessel;
    }

    AscVessel(IClientContext context, Action areaEntered)
    {
        _context = context;
        _areaEntered = areaEntered;
        _overlay = context.Game.Overlay;
        _screens = context.Game.Screens;
        _input = context.Game.Input;
    }

    void Subscribe()
    {
        _renderer = _overlay.RegisterRenderer("void-hunger", Draw, drawWhenHidden: true);
        _context.TrackDisposable(_context.Net.On<AtlasAscHunger>(OnMessage));
        _context.Game.Lifecycle.AreaEntered += OnAreaEntered;
        _context.Game.Lifecycle.AreaLeft += OnAreaLeft;
        _context.Game.Lifecycle.Disconnected += OnDisconnected;
        _screens.PreGameScreenChanged += OnPreGameScreenChanged;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Hide();
        _context.Game.Lifecycle.AreaEntered -= OnAreaEntered;
        _context.Game.Lifecycle.AreaLeft -= OnAreaLeft;
        _context.Game.Lifecycle.Disconnected -= OnDisconnected;
        _screens.PreGameScreenChanged -= OnPreGameScreenChanged;
        _renderer?.Dispose();
        _backendCheck?.Dispose();
        ForgetTextures();
    }

    // The overlay keeps a game texture by its path; a reloaded mod reads its files again.
    void ForgetTextures()
    {
        try
        {
            for (int set = 0; set < _loaded.Length; set++)
            {
                if (!_loaded[set]) continue;
                int tier = set == 0 ? VesselArt.SmallCanvas : VesselArt.LargeCanvas;
                foreach (var texture in Enum.GetValues<VesselTexture>())
                    _overlay.InvalidateGameTextureCache(VesselArt.Path(texture, tier));
                _loaded[set] = false;
            }
        }
#pragma warning disable CA1031 // Unloading must finish.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _context.Logger.Warn($"Atlas Ascendancy: cannot release the vessel textures ({ex.Message}).");
        }
    }

    void Hide()
    {
        _shown = false;
        _level.Reset();
    }

    void OnAreaEntered(AreaEventArgs _)
    {
        Hide();
        _areaEntered();
    }

    void OnAreaLeft(string _) => Hide();

    void OnDisconnected(string? _) => Hide();

    void OnPreGameScreenChanged(PreGameScreenChangedEventArgs e)
    {
        if (e.Current != PreGameScreen.InGame) Hide();
    }

    void OnMessage(AtlasAscHunger? message)
    {
        if (message is null || _disposed) return;
        if (_context.Scheduler.IsOnGameThread) OnHunger(message);
        else _context.Scheduler.RunOnGameThread(() => OnHunger(message));
    }

    void OnHunger(AtlasAscHunger message)
    {
        if (_disposed || _failed) return;
        _level.Set(message.Current, message.Max, message.Feast, message.FeastSeconds, Now());
        _label = $"Void Hunger {message.Current} / {message.Max}";
        _shown = true;
        _displayWidth = 0;      // read the window size again
        if (!_overlay.IsAvailable && !_warned)
        {
            // The overlay may still be starting; it needs DX12 or Vulkan.
            _backendCheck ??= _context.Scheduler.RunAfter(BackendWait, () =>
            {
                _backendCheck = null;
                if (!_disposed && !_overlay.IsAvailable)
                    Warn("the overlay is unavailable (it needs the DirectX 12 or Vulkan renderer)");
            });
        }
    }

    void Warn(string why)
    {
        if (_warned) return;
        _warned = true;
        _context.Logger.Warn($"Atlas Ascendancy: the Void Hunger vessel is not drawn: {why}.");
    }

    static double Now() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    void Draw(IOverlayDraw ui)
    {
        if (!_shown || _failed || _disposed) return;
        try
        {
            if (!_screens.IsInGame || (_screens.ActivePanels & Covering) != 0) return;
            var state = ui.State;
            float width = state.DisplayWidth, height = state.DisplayHeight;
            if (width <= 0 || height <= 0) return;
            var canvas = VesselLayout.Canvas(width, height);
            int tier = VesselArt.Tier(canvas.Width);
            int set = tier == VesselArt.SmallCanvas ? 0 : 1;
            if (!_loaded[set] && !Load(tier, set)) return;

            double now = Now();
            int count = VesselScene.Build(_quads, tier, canvas, _level.At(now), now);
            ui.BeginScreenDraw(OverlayDrawLayer.Background);
            var textures = _textures[set];
            for (int i = 0; i < count; i++)
            {
                ref readonly var q = ref _quads[i];
                ui.DrawImage(textures[(int)q.Texture], q.X0, q.Y0, q.X1, q.Y1, q.Tint, q.U0, q.V0, q.U1, q.V1);
            }
            if (Hovered(VesselLayout.Visible(canvas), width, height)) DrawLabel(ui, canvas, width, height);
            ui.EndScreenDraw();
        }
#pragma warning disable CA1031 // The vessel is decoration: it must not log every frame or disturb the rest of the mod.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _failed = true;
            Warn($"drawing it failed ({ex.GetType().Name}: {ex.Message})");
        }
    }

    bool Load(int tier, int set)
    {
        for (int i = 0; i < _textures[set].Length; i++)
        {
            string path = VesselArt.Path((VesselTexture)i, tier);
            var handle = _overlay.LoadGameTexture(path);
            if (!handle.IsValid)
            {
                _failed = true;
                Warn($"cannot load {path}");
                return false;
            }
            _textures[set][i] = handle;
        }
        _loaded[set] = true;
        return true;
    }

    // Only the pointer's position is read; clicks and keys go to the game untouched.
    bool Hovered(in VesselRect box, float width, float height)
    {
        if (width != _displayWidth || height != _displayHeight)
        {
            (_displayWidth, _displayHeight) = (width, height);
            var camera = _context.Game.Camera.GetState();
            (_windowWidth, _windowHeight) = camera is { ViewportWidth: > 0, ViewportHeight: > 0 }
                ? (camera.ViewportWidth, camera.ViewportHeight) : (width, height);
        }
        var (x, y) = _input.MousePosition;
        return box.Contains(x * width / _windowWidth, y * height / _windowHeight);
    }

    void DrawLabel(IOverlayDraw ui, in VesselRect canvas, float width, float height)
    {
        float scale = MathF.Max(1, height / 900 * 1.15f);
        var size = ui.CalcTextSize(_label);
        float textWidth = size.X * scale, textHeight = size.Y * scale, pad = 5 * scale;
        var box = VesselLayout.Visible(canvas);
        float x = MathF.Round(Math.Clamp((box.X0 + box.X1 - textWidth) / 2, pad, Math.Max(pad, width - textWidth - pad)));
        float y = MathF.Round(box.Y0 - textHeight - 2 * pad);
        ui.DrawRect(x - pad, y - pad, x + textWidth + pad, y + textHeight + pad, 0xEE140A0Eu, filled: true, rounding: 3);
        ui.DrawRect(x - pad, y - pad, x + textWidth + pad, y + textHeight + pad, 0xFF8A3F7Au, filled: false, rounding: 3);
        ui.DrawText(x, y, 0xFFFFE6F4u, _label, scale);
    }
}
