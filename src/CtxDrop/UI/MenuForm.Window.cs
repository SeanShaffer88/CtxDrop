namespace CtxDrop.UI;

internal sealed partial class MenuForm
{
    // ── Window behavior ──────────────────────────────────────────────────────────

    protected override void OnActivated(EventArgs e) { base.OnActivated(e); _activatedOnce = true; }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (_modal || !_activatedOnce || !_settings.CloseOnFocusLoss) return;
        if (_phase is Phase.Menu or Phase.Done)
            BeginInvoke(() => { if (!_modal && !IsDisposed && !ContainsFocus && Form.ActiveForm != this) Close(); });
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_phase == Phase.Running && e.CloseReason != CloseReason.WindowsShutDown)
        {
            e.Cancel = true;
            if (RequestCancel()) _closeWhenStopped = true;
            else e.Cancel = true;
            return;
        }
        if (_phase == Phase.Running) _cts?.Cancel();
        base.OnFormClosing(e);
    }

    /// <summary>For Exit from the drop target: stop work (asking first) and close.</summary>
    public void CloseForExit()
    {
        if (_phase == Phase.Running) { if (RequestCancel()) _closeWhenStopped = true; return; }
        Close();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_modal) return base.ProcessCmdKey(ref msg, keyData);
        switch (_phase)
        {
            case Phase.Menu:
                switch (keyData)
                {
                    case Keys.Up: MoveSelection(-1); return true;
                    case Keys.Down: MoveSelection(1); return true;
                    case Keys.PageUp: MoveSelection(-6); return true;
                    case Keys.PageDown: MoveSelection(6); return true;
                    case Keys.Enter when _filter.Focused || _list.Focused:
                        if (_list.SelectedItem is Row r) Execute(r);
                        return true;
                    case Keys.Escape:
                        if (_filter.TextLength > 0) _filter.Clear();
                        else if (!_startView) { _startView = true; RebuildRows(); }
                        else Close();
                        return true;
                }
                if ((_filter.Focused || _list.Focused) && _filter.TextLength == 0 && ShortcutDigit(keyData) is int n)
                {
                    var row = _list.Items.OfType<Row>().FirstOrDefault(x => x.Shortcut == n);
                    if (row != null) Execute(row);
                    return true;
                }
                break;
            case Phase.Running:
                if (keyData == Keys.Escape) { RequestCancel(); return true; }
                break;
            case Phase.Sample:
                // Esc stops after the sample, like the Stop here button; Enter is
                // left to the focused footer button.
                if (keyData == Keys.Escape) { StopSample(); return true; }
                break;
            case Phase.Done:
            case Phase.Loading:
                switch (keyData)
                {
                    case Keys.Escape or Keys.Enter: Close(); return true;
                    case Keys.O when _phase == Phase.Done: OpenOutputs(); return true;
                    case Keys.C when _phase == Phase.Done: CopyOutputs(); return true;
                }
                break;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    static int? ShortcutDigit(Keys k) => k switch
    {
        >= Keys.D1 and <= Keys.D9 => k - Keys.D0,
        >= Keys.NumPad1 and <= Keys.NumPad9 => k - Keys.NumPad0,
        _ => null,
    };

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Relayout();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Padding.All > 0)
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cts?.Dispose();
            _playTimer.Dispose();
            _player?.Dispose();
            _samplePic.Image?.Dispose();
            _tip.Dispose();
            _fTitle?.Dispose(); _fBody?.Dispose(); _fSmall?.Dispose(); _fSmallBold?.Dispose();
        }
        base.Dispose(disposing);
    }
}
