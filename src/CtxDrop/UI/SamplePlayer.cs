namespace CtxDrop.UI;

/// <summary>
/// Plays one video file inside a host panel through the Windows MCI (winmm) —
/// the platform API, so no playback package is needed. The video window is a
/// child of the host panel and is stretched to the panel's client area.
/// Any failure — no codec for the file, an MCI error — makes
/// <see cref="TryOpen"/> or <see cref="Play"/> return false, and the caller
/// falls back to a still frame. Dispose stops and closes the device: nothing
/// outlives the sample step that created the player.
/// </summary>
internal sealed class SamplePlayer : IDisposable
{
    static int _nextId;
    readonly string _alias = "ctxdropsample" + Interlocked.Increment(ref _nextId);
    readonly Control _host;
    bool _open, _playing, _disposed;

    public SamplePlayer(Control host) => _host = host;

    public bool IsPlaying => _playing;

    /// <summary>Opens the file as a child of the host panel. False when the
    /// machine cannot play it; the device is left closed either way it fails.</summary>
    public bool TryOpen(string path)
    {
        if (_disposed || _open) return false;
        // MCI command strings take the path in quotes; a Windows path never
        // contains a quote, so the quoting cannot break out.
        var cmd = $"open \"{path}\" type mpegvideo alias {_alias} parent {_host.Handle.ToInt64()} style child";
        if (Native.SendMci(cmd) != 0) return false;
        _open = true;
        FitWindow();
        return true;
    }

    /// <summary>Starts or resumes playback. A clip that ran to its end is
    /// rewound first, so Play after the end plays it again.</summary>
    public bool Play()
    {
        if (!_open) return false;
        if (Native.QueryMci($"status {_alias} mode") == "stopped")
            Native.SendMci($"seek {_alias} to start");
        if (Native.SendMci($"play {_alias}") != 0) return false;
        _playing = true;
        return true;
    }

    public void Pause()
    {
        if (_open && Native.SendMci($"pause {_alias}") == 0) _playing = false;
    }

    /// <summary>Folds the natural end of the clip into the playing flag: true
    /// when the clip had been playing and is now stopped, so the caller can
    /// reset its Play/Pause label.</summary>
    public bool SyncEnded()
    {
        if (!_open || !_playing) return false;
        if (Native.QueryMci($"status {_alias} mode") != "stopped") return false;
        _playing = false;
        return true;
    }

    /// <summary>Keeps the video window filling the host panel.</summary>
    public void FitWindow()
    {
        if (!_open) return;
        var r = _host.ClientRectangle;
        if (r.Width > 0 && r.Height > 0)
            Native.SendMci($"put {_alias} window client at 0 0 {r.Width} {r.Height}");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!_open) return;
        Native.SendMci($"stop {_alias}");
        Native.SendMci($"close {_alias}");
        _open = false;
        _playing = false;
    }
}
