namespace CtxDrop.UI;

internal sealed partial class MenuForm
{
    /// <summary>The sample step's first half: the first target runs alone through
    /// the normal pipeline (same output planning, same verification). Only a clean
    /// run with an output to show earns the sample step; anything else lands on
    /// the done notice exactly as a one-file run would, and the rest are not offered.</summary>
    async Task RunSampleAsync(DropAction a, List<InputItem> targets, IReadOnlyDictionary<string, string> values)
    {
        _sampleAction = a;
        _sampleValues = values;
        _sampleRest = targets.Skip(1).ToList();
        await RunJobsAsync(a, [targets[0]], values, finish: false);
        if (IsDisposed) return;
        var job = _jobs[0];
        if (job.Status != JobStatus.Done || job.Result?.Outputs is not { Count: > 0 } outputs)
        {
            ClearSample();
            EnterDone();
            return;
        }
        await EnterSampleAsync(a, targets[0], outputs[0], targets.Count);
    }

    /// <summary>The sample step itself: the produced image when it can be shown,
    /// a produced GIF in motion, a produced video playing, and the before/after
    /// facts either way. The facts come from the same probes the handlers use —
    /// the image header reader and the FFmpeg probe.</summary>
    async Task EnterSampleAsync(DropAction a, InputItem input, string output, int totalCount)
    {
        var kind = SampleFlow.KindFor(input.Kind, output);
        string facts;
        Image? pic = null;
        if (input.Kind == FileKind.Image)
        {
            facts = SampleFlow.ImageFacts(input.Name, Path.GetFileName(output),
                ImageOps.TryProbeSize(input.Path), input.Size,
                ImageOps.TryProbeSize(output), FileSize(output));
            try { pic = kind == SampleFlow.Kind.Gif ? ImageOps.LoadAnimated(output) : ImageOps.LoadGdi(output); }
            catch (Exception ex) { Log.Error("The sample image could not be shown", ex); }
        }
        else
        {
            if (kind == SampleFlow.Kind.Gif)
            {
                try { pic = ImageOps.LoadAnimated(output); }
                catch (Exception ex) { Log.Error("The sample GIF could not be shown", ex); }
            }
            var exe = _tools.Ffmpeg;
            var inDur = exe != null ? await Ffmpeg.ProbeDurationAsync(exe, input.Path, default) : null;
            var outDur = exe != null ? await Ffmpeg.ProbeDurationAsync(exe, output, default) : null;
            var inSize = exe != null ? await Ffmpeg.ProbeSizeAsync(exe, input.Path, default) : null;
            var outSize = exe != null ? await Ffmpeg.ProbeSizeAsync(exe, output, default) : null;
            // The probe reads a GIF's header too; the GIF on show is the backstop
            // for its dimensions when the probe could not read the output.
            outSize ??= pic != null ? (pic.Width, pic.Height) : null;
            facts = SampleFlow.VideoFacts(input.Name, Path.GetFileName(output),
                inDur, inSize, input.Size, outDur, outSize, FileSize(output));
        }
        if (IsDisposed || !TryEnter(Phase.Sample)) { pic?.Dispose(); return; }
        _bar.Visible = false;
        _title.Text = Loc.T("sample.heading", "Sample result");
        _sub.Text = Loc.ActionTitle(a, totalCount);
        _sampleOutput = output;
        _samplePic.Image = pic;
        _samplePic.Visible = pic != null;
        _sampleFacts.Dock = pic != null || kind == SampleFlow.Kind.Video ? DockStyle.Bottom : DockStyle.Fill;
        _sampleFacts.Text = facts;
        SetFooter("", (Loc.T("sample.runRest", "&Run the rest"), () => _ = RunRestAsync()),
                      (Loc.T("sample.stop", "Stop &here"), StopSample));
        Relayout();
        if (kind == SampleFlow.Kind.Video) await SetupVideoSampleAsync(output);
        if (!IsDisposed && _phase == Phase.Sample && _buttons.Controls.Count > 0)
        {
            _buttons.Controls[0].Focus();
            // The facts (sizes before and after) are a plain label the focus never reaches: say them once.
            if (_sampleFacts.Text.Length > 0 && _sampleFacts.IsHandleCreated)
                _sampleFacts.AccessibilityObject.RaiseAutomationNotification(System.Windows.Forms.Automation.AutomationNotificationKind.Other,
                    System.Windows.Forms.Automation.AutomationNotificationProcessing.ImportantMostRecent, _sampleFacts.Text);
        }
    }

    /// <summary>The video sample's playback: the real output file plays in the
    /// panel, with Play/Pause and Open in the bar under it. When this machine
    /// cannot play the file (a codec the MCI lacks, say), a frame taken from
    /// the output stands in, the bar keeps only Open, and Open plays the file
    /// in the default player instead.</summary>
    async Task SetupVideoSampleAsync(string output)
    {
        _sampleBar.Visible = true;
        _sampleVideo.Visible = true;
        _playBtn.Visible = true;
        _playBtn.Text = Loc.T("sample.play", "&Play");
        var player = new SamplePlayer(_sampleVideo);
        _player = player;
        if (player.TryOpen(output) && player.Play())
        {
            _playBtn.Text = Loc.T("sample.pause", "&Pause");
            _playTimer.Start();
            return;
        }
        // No playback on this machine: back to a still picture of the result.
        _player = null;
        player.Dispose();
        _playTimer.Stop();
        _playBtn.Visible = false;
        _sampleVideo.Visible = false;
        if (_tools.Ffmpeg is not { } exe) return;
        var tmp = ImageOps.TempFile(".png");
        try
        {
            await Ffmpeg.RunAsync(exe, FfArgs.Still(output, tmp, 0), null, default);
            if (IsDisposed || _phase != Phase.Sample) return;
            _samplePic.Image = ImageOps.LoadGdi(tmp);
            _samplePic.Visible = true;
        }
        catch (Exception ex) { Log.Error("The sample frame could not be shown", ex); }
        finally { ImageOps.TryDelete(tmp); }
    }

    void TogglePlay()
    {
        if (_player is not { } player) return;
        if (player.IsPlaying)
        {
            player.Pause();
            _playBtn.Text = Loc.T("sample.play", "&Play");
        }
        else if (player.Play())
            _playBtn.Text = Loc.T("sample.pause", "&Pause");
    }

    void OnPlayTick()
    {
        if (_player is { } player && player.SyncEnded())
            _playBtn.Text = Loc.T("sample.play", "&Play");
    }

    void OpenSample()
    {
        if (_sampleOutput is not { } output) return;
        try { ShellOps.OpenFile(output); }
        catch (Exception ex) { Log.Error("The sample output could not be opened", ex); }
    }

    /// <summary>"Run the rest": the remaining targets follow through the same
    /// pipeline, appended to the sample's job row, so the done notice covers
    /// the whole run.</summary>
    async Task RunRestAsync()
    {
        if (_phase != Phase.Sample || _sampleAction is not { } a
            || _sampleRest is not { } rest || _sampleValues is not { } values) return;
        ClearSample();
        await RunJobsAsync(a, rest, values, append: true);
    }

    /// <summary>"Stop here": the run ends with the sample as its only work. The
    /// done notice says so in plain words; the sample output stays.</summary>
    void StopSample()
    {
        if (_phase != Phase.Sample) return;
        _doneNote = Loc.N("sample.stopped", _sampleRest?.Count ?? 0,
            "The sample ran. The other file did not run.", "The sample ran. The other {0} files did not run.");
        ClearSample();
        EnterDone();
    }

    void ClearSample()
    {
        _playTimer.Stop();
        _player?.Dispose();
        _player = null;
        _sampleOutput = null;
        _sampleVideo.Visible = false;
        _sampleBar.Visible = false;
        _samplePic.Image?.Dispose();
        _samplePic.Image = null;
        _sampleAction = null;
        _sampleValues = null;
        _sampleRest = null;
    }

    static long FileSize(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }
}
