using System.Windows.Forms;
using CtxDrop.UI;

namespace CtxDrop.Tests;

/// <summary>
/// Screen reader and high-contrast behaviour of the newer windows: the Windows high-contrast theme reaches
/// the "Same as Windows" palette, the progress line reads as a progress bar with its percentage, the
/// Manage window's tabs read as tabs with the selected one marked, and the controls with no visible label
/// carry a spoken name.
/// </summary>
public class AccessibilityTests
{
    static string UiSource(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CtxDrop.slnx"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "src", "CtxDrop", "UI", file));
    }

    [Fact]
    public void High_contrast_turns_the_system_theme_into_the_windows_colors()
    {
        var hc = Theme.For("system", highContrast: true);
        Assert.Equal(Theme.FromSystemColors(), hc);
        var c = SystemColors.WindowText;
        Assert.Equal((c.R << 16) | (c.G << 8) | c.B, hc.Text);
    }

    [Fact]
    public void A_theme_picked_by_name_stays_under_high_contrast()
    {
        Assert.Equal(Theme.For("dark", false), Theme.For("dark", true));
        Assert.Equal(Theme.For("neon", false), Theme.For("neon", true));
    }

    [Fact]
    public void The_progress_line_reads_as_a_progress_bar_with_a_percentage()
    {
        using var bar = new ThinBar { Value = 0.426 };
        var acc = bar.AccessibilityObject;
        Assert.Equal(AccessibleRole.ProgressBar, acc.Role);
        Assert.Equal("43%", acc.Value);
        Assert.False(bar.TabStop);
        Assert.False(string.IsNullOrWhiteSpace(acc.Name));
    }

    [Fact]
    public void Manage_tabs_read_as_tabs_and_mark_the_selected_one()
    {
        using var tab = new ManageForm.PageTab { Text = "Chains" };
        var acc = tab.AccessibilityObject;
        Assert.Equal(AccessibleRole.PageTab, acc.Role);
        Assert.False(acc.State.HasFlag(AccessibleStates.Selected));
        tab.Selected = true;
        Assert.True(acc.State.HasFlag(AccessibleStates.Selected));
        Assert.True(acc.State.HasFlag(AccessibleStates.Selectable));
    }

    [Fact]
    public void Unlabelled_menu_controls_have_spoken_names()
    {
        var menu = UiSource("MenuForm.cs");
        foreach (var control in new[] { "_filter", "_list", "_samplePic", "_sampleVideo" })
            Assert.Contains(control + ".AccessibleName =", menu);
        // Arrow keys move the selection while the search box keeps the focus: the new row is announced.
        Assert.Contains("RaiseAutomationNotification", menu);
    }

    [Fact]
    public void Settings_preview_is_a_graphic_the_tab_key_skips()
    {
        var settings = UiSource("SettingsForm.cs");
        Assert.Contains("AccessibleRole = AccessibleRole.Graphic", settings);
        Assert.Contains("TabStop = false", settings);
    }
}
