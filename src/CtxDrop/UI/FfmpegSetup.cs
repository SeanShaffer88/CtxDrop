namespace CtxDrop.UI;

/// <summary>The FFmpeg-missing prompt and the download progress dialog, shared by the menu and the drop target.</summary>
internal static class FfmpegSetup
{
    static string SizeText => Fmt.Bytes(FfmpegInstaller.Pinned.Size);

    /// <summary>Explains why FFmpeg is needed and offers download / locate / winget. Returns the ffmpeg.exe path, or null.</summary>
    public static string? Prompt(IWin32Window owner, string? heading = null)
    {
        heading ??= Loc.T("ffmpeg.needed", "This action needs FFmpeg");
        var download = new TaskDialogCommandLinkButton(Loc.F("ffmpeg.download", "Download FFmpeg ({0})", SizeText),
            Loc.F("ffmpeg.downloadNote", "FFmpeg {0} from {1}, checked against a fixed SHA-256 and kept in CtxDrop's own folder.",
                FfmpegInstaller.Pinned.Version, FfmpegInstaller.SourceDescription));
        var locate = new TaskDialogCommandLinkButton(Loc.T("ffmpeg.locate", "Locate ffmpeg.exe…"), Loc.T("ffmpeg.locateNote", "Use a copy you already have."));
        var winget = new TaskDialogCommandLinkButton(Loc.T("ffmpeg.winget", "Copy winget command"), "winget install --id Gyan.FFmpeg -e");
        var page = new TaskDialogPage
        {
            Caption = "CtxDrop",
            Heading = heading,
            Text = Loc.T("ffmpeg.why", "Video, audio, WebP and HEIC/AVIF work runs through FFmpeg. It isn't bundled with CtxDrop because it's large and has its own (GPL) license."),
            Buttons = { download, locate, winget, TaskDialogButton.Cancel },
            Icon = TaskDialogIcon.Information,
            AllowCancel = true,
        };
        var clicked = TaskDialog.ShowDialog(owner, page);
        if (clicked == download) return Download(owner);
        if (clicked == locate) return Locate(owner);
        if (clicked == winget) ShellOps.CopyText("winget install --id Gyan.FFmpeg -e");
        return null;
    }

    /// <summary>Runs the download with a native progress dialog. Returns the installed path, or null if canceled/failed.</summary>
    public static string? Download(IWin32Window owner)
    {
        using var cts = new CancellationTokenSource();
        string? installed = null;
        Exception? error = null;

        var bar = new TaskDialogProgressBar { Minimum = 0, Maximum = 1000, State = TaskDialogProgressBarState.Marquee };
        var page = new TaskDialogPage
        {
            Caption = "CtxDrop",
            Heading = Loc.F("ffmpeg.downloading", "Downloading FFmpeg {0}", FfmpegInstaller.Pinned.Version),
            Text = Loc.F("ffmpeg.connecting", "Connecting to {0}…", FfmpegInstaller.SourceDescription),
            ProgressBar = bar,
            Buttons = { TaskDialogButton.Cancel },
            AllowCancel = true,
        };

        page.Created += async (_, _) =>
        {
            var progress = new Progress<(long Done, long Total)>(p =>
            {
                if (bar.State == TaskDialogProgressBarState.Marquee) bar.State = TaskDialogProgressBarState.Normal;
                bar.Value = (int)(1000.0 * p.Done / Math.Max(1, p.Total));
                page.Text = Loc.F("ffmpeg.progress", "{0} of {1}", Fmt.Bytes(p.Done), Fmt.Bytes(p.Total));
            });
            try
            {
                installed = await FfmpegInstaller.InstallAsync(FfmpegInstaller.Pinned, progress, cts.Token);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Log.Error("FFmpeg download", ex);
                error = ex;
            }
            if (!cts.IsCancellationRequested) page.BoundDialog?.Close();
        };

        TaskDialog.ShowDialog(owner, page);
        if (installed is null) cts.Cancel(); // closed or canceled before finishing

        if (error != null)
        {
            TaskDialog.ShowDialog(owner, new TaskDialogPage
            {
                Caption = "CtxDrop",
                Heading = Loc.T("ffmpeg.failed", "Couldn't set up FFmpeg"),
                Text = error is ToolException ? error.Message : error.Message + "\n\n" + Loc.T("ffmpeg.retry", "You can try again, or install it with:") + " winget install Gyan.FFmpeg",
                Icon = TaskDialogIcon.Error,
                Buttons = { TaskDialogButton.OK },
            });
        }
        return installed;
    }

    public static string? Locate(IWin32Window owner)
    {
        using var ofd = new OpenFileDialog { Title = Loc.T("ffmpeg.locate", "Locate ffmpeg.exe…").TrimEnd('…'), Filter = "ffmpeg.exe|ffmpeg.exe|Programs (*.exe)|*.exe", CheckFileExists = true };
        if (ofd.ShowDialog(owner) != DialogResult.OK) return null;
        if (!FfmpegLocator.Validate(ofd.FileName))
        {
            TaskDialog.ShowDialog(owner, new TaskDialogPage
            {
                Caption = "CtxDrop", Heading = Loc.T("ffmpeg.notWorking", "That isn't a working FFmpeg"),
                Text = Loc.F("ffmpeg.notWorkingText", "{0} didn't respond like ffmpeg.exe.", ofd.FileName), Icon = TaskDialogIcon.Warning, Buttons = { TaskDialogButton.OK },
            });
            return null;
        }
        var path = ofd.FileName;
        SettingsNotice.Remember(owner, s => s.FfmpegPath = path);
        return path;
    }
}
