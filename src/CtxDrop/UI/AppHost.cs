namespace CtxDrop.UI;

/// <summary>
/// Owns the process's windows. Every launch path — argv, a forwarded second launch, a drop
/// on the floating target — ends in <see cref="Open"/> → <see cref="OpenMenu"/>.
/// The process exits when its last window closes.
/// </summary>
internal sealed class AppHost : ApplicationContext
{
    readonly Control _ui = new();
    readonly List<Form> _forms = [];
    DropTargetForm? _target;
    volatile bool _exiting;

    public JobRunner Runner { get; }

    public AppHost()
    {
        _ui.CreateControl();
        _ = _ui.Handle; // marshaling target for requests from the instance pipe
        var (settings, _) = SettingsStore.Load();
        Runner = new JobRunner(settings.MaxParallelJobs);
    }

    public void Open(IReadOnlyList<string> args)
    {
        var plan = LaunchPlan.From(args);
        if (plan.Mode == LaunchMode.Menu) OpenMenu(plan.Paths, null);
        else ShowDropTarget();
    }

    public void OpenMenu(IReadOnlyList<string> paths, Rectangle? anchor)
    {
        var menu = new MenuForm(this, paths, anchor);
        Track(menu);
        menu.ShowNear();
    }

    public void ShowDropTarget()
    {
        if (_target is { IsDisposed: false })
        {
            _target.Show();
            _target.BringToFront();
            return;
        }
        _target = new DropTargetForm(this);
        Track(_target);
        _target.Show();
    }

    /// <summary>Exit from the drop target: close everything; running menus ask before stopping work.</summary>
    public void ExitApp()
    {
        foreach (var f in _forms.ToList())
        {
            if (f is MenuForm m) m.CloseForExit();
            else f.Close();
        }
    }

    /// <summary>Called on the pipe thread when a second launch forwards its arguments.</summary>
    public bool OpenFromRemote(string[] args)
    {
        if (_exiting) return false;
        try
        {
            return (bool)_ui.Invoke(new Func<bool>(() =>
            {
                if (_exiting) return false;
                Open(args);
                return true;
            }));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            return false;
        }
    }

    void Track(Form f)
    {
        _forms.Add(f);
        f.FormClosed += (_, _) =>
        {
            _forms.Remove(f);
            if (_forms.Count == 0)
            {
                _exiting = true;
                ExitThread();
            }
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _ui.Dispose();
        base.Dispose(disposing);
    }
}
