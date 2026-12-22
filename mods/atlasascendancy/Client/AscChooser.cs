using System.Runtime.CompilerServices;
using LocalExile.Client.Sdk;

namespace LocalExile.Mods.AtlasAscendancy.Client;

// Keep the new SDK types out of the mod entry point so an older host can still load the panel.
internal interface IAscChooser : IDisposable
{
    /// <summary>Whether the host can show the window now (and has not failed at it).</summary>
    bool IsAvailable { get; }

    /// <summary>Opens the game's choice window. <paramref name="closed"/> runs when it closed by itself, after a
    /// confirm too, with true when the host could not show it; never after <see cref="Close"/>.</summary>
    bool TryShow(IReadOnlyList<string> ids, string description, Action<string> confirm, Action<bool> closed);
    void Close();
}

internal static class ChooserProbe
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IAscChooser Create(IClientContext context)
    {
        var service = context.Game.AtlasAscendancy ?? NullAtlasAscendancyService.Instance;
        // A wheel-only SDK can construct the adapter without resolving its chooser types. Probe the new member
        // here, inside the caller's guard, before publishing an adapter whose other methods would fail to JIT.
        _ = SupportsChooser(service);
        return new AscChooser(context, service);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool SupportsChooser(IAtlasAscendancyService service) => service.SupportsNativeChooser;
}

internal sealed class AscChooser(IClientContext context, IAtlasAscendancyService service) : IAscChooser
{
    IAtlasAscendancyChooser? _handle;
    Action<AtlasAscendancyChoice>? _confirmed;
    Action<AtlasAscendancyChooserCloseReason>? _closed;
    IReadOnlyList<string>? _invalidIds;
    bool _failed;

    public bool IsAvailable
    {
        get
        {
            if (_failed) return false;
            try
            {
                return service.SupportsNativeChooser;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _failed = true;
                return false;
            }
        }
    }

    public bool TryShow(IReadOnlyList<string> ids, string description, Action<string> confirm, Action<bool> closed)
    {
        if (_failed || (_invalidIds is { } invalid && ids.SequenceEqual(invalid, StringComparer.Ordinal))) return false;
        try
        {
            if (!service.SupportsNativeChooser)
            {
                Close();
                return false;
            }
            if (_handle is { IsActive: true }) return true;
            Close();
            var handle = service.ShowChooser(new AtlasAscendancyChooserRequest(ids) { Description = description });
            _handle = handle;
            if (!handle.IsActive)
            {
                context.Logger.Debug($"Atlas Ascendancy: the native chooser declined the request ({handle.LastError}).");
                Close();
                return false;
            }

            bool sent = false;
            _confirmed = choice =>
            {
                if (sent || !ReferenceEquals(_handle, handle) || choice is null ||
                    !ids.Contains(choice.AscendancyId, StringComparer.Ordinal))
                    return;
                sent = true;
                confirm(choice.AscendancyId);
            };
            _closed = reason =>
            {
                if (!ReferenceEquals(_handle, handle)) return;
                if (reason == AtlasAscendancyChooserCloseReason.InvalidRequest) _invalidIds = ids;
                bool failed = reason is AtlasAscendancyChooserCloseReason.Unavailable or AtlasAscendancyChooserCloseReason.InvalidRequest;
                if (failed) context.Logger.Debug($"Atlas Ascendancy: the native chooser closed ({reason}: {handle.LastError}).");
                Close();
                closed(failed);
            };
            handle.Confirmed += _confirmed;
            handle.Closed += _closed;
            return true;
        }
        catch (Exception ex) when (ex is MissingMemberException or TypeLoadException)
        {
            _failed = true;
            Close();
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failed = true;
            context.Logger.Warn($"Atlas Ascendancy: cannot open the native chooser ({ex.Message}); use the panel.");
            Close();
            return false;
        }
    }

    public void Close()
    {
        if (_handle is not { } handle) return;
        _handle = null;
        var confirmed = _confirmed;
        var closed = _closed;
        _confirmed = null;
        _closed = null;
        try
        {
            try
            {
                handle.Confirmed -= confirmed;
                handle.Closed -= closed;
            }
            finally
            {
                handle.Dispose();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failed = true;
            context.Logger.Warn($"Atlas Ascendancy: cannot close the native chooser ({ex.Message}).");
        }
    }

    public void Dispose() => Close();
}
