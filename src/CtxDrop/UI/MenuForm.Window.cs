namespace CtxDrop.UI;

internal sealed partial class MenuForm
{
    // ── Window behavior ──────────────────────────────────────────────────────────

    protected override void OnActivated(EventArgs e) { base.OnActivated(e); _activatedOnce = true; }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (_modal || _treeOpenCount > 0 || !_activatedOnce || !_settings.CloseOnFocusLoss) return;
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
                if (keyData == Keys.F1 && _treeOpenCount == 0) { ShowTask(KeyboardHelp.Create(), out _); return true; }
                if ((_filter.Focused||_treeMenu.ContainsFocus||_treeOpenCount>0)&&TreeKey(keyData)) return true;
                if(keyData==Keys.Escape){if(_filter.TextLength>0)_filter.Clear();else Close();return true;}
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
                    case Keys.Escape: Close(); return true;
                    case Keys.Enter when !_buttons.ContainsFocus&&!_fileBar.ContainsFocus: Close();return true;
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

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (_phase == Phase.Menu && !_modal && _treeOpenCount == 0 && !_filter.Focused && _treeMenu.ContainsFocus && !char.IsControl(e.KeyChar))
        {
            _filter.Focus(); _filter.SelectedText = e.KeyChar.ToString(); e.Handled = true;
        }
        base.OnKeyPress(e);
    }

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
            _glass.Dispose();
            _cts?.Dispose();
            _playTimer.Dispose();
            _player?.Dispose();
            _samplePic.Image?.Dispose();
            _tip.Dispose();
            _fTitle?.Dispose(); _fBody?.Dispose(); _fSmall?.Dispose(); _fSmallBold?.Dispose(); _fFilter?.Dispose();
        }
        base.Dispose(disposing);
    }
}
