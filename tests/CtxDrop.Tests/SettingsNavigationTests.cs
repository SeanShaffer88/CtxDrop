using CtxDrop.UI;

namespace CtxDrop.Tests;

public sealed class SettingsNavigationTests
{
    [Theory]
    [InlineData(96, 800, 540)]
    [InlineData(144, 800, 540)]
    [InlineData(192, 960, 520)]
    public void Simulated_scaled_window_bounds_stay_inside_the_work_area(int dpi, int width, int height)
    {
        // Coordinate policy only; this does not simulate a physical DPI change.
        int Scale(int value) => value * dpi / 96;
        var area = new Rectangle(-Scale(width), Scale(40), Scale(width), Scale(height));
        var fitted = SettingsForm.FitNavigationBounds(area, new Size(Scale(784), Scale(500)), new Point(5000, -5000));
        Assert.True(area.Contains(fitted));
        Assert.Equal(Math.Min(Scale(784), area.Width), fitted.Width);
        Assert.Equal(Math.Min(Scale(500), area.Height), fitted.Height);
    }

    [Fact]
    public void Settings_search_matches_accent_case_and_terms_across_the_breadcrumb()
    {
        string[] row = ["Enable file-click shortcut"];
        Assert.True(SettingsForm.SettingsSearchScore("fíle-click shortcuts", row, "Mouse", "Shortcuts") > 0);
        Assert.True(SettingsForm.SettingsSearchScore("file-click", row, "Mouse", "Shortcuts")
            > SettingsForm.SettingsSearchScore("file-click", ["Other row"], "file-click", "Shortcuts"));
        Assert.Equal(0, SettingsForm.SettingsSearchScore("missing shortcuts", row, "Mouse", "Shortcuts"));
        Assert.Equal(0, SettingsForm.SettingsSearchScore("  ", row, "Mouse", "Shortcuts"));
    }

    [Fact]
    public void Compact_subpages_keep_all_measured_groups_in_order_without_overflow()
    {
        // Real font/control preferred sizes feed the same layout partition used
        // by the form; no AppHost, settings, hooks or UI input are started.
        var systemFont = SystemFonts.MessageBoxFont ?? SystemFonts.DefaultFont;
        using var font = new Font(systemFont.FontFamily, systemFont.Size + 3);
        using var label = new Label { AutoSize = true, Font = font, MaximumSize = new Size(320, 0),
            Text = "A longer localized status remains readable and wraps onto additional lines when space is limited." };
        using var action = new Button { AutoSize = true, Font = font, Text = "Copy MCP config (Claude Desktop, Cursor…)" };
        int[] heights = [120, label.GetPreferredSize(new Size(320, 0)).Height + 42,
            action.GetPreferredSize(Size.Empty).Height * 4 + 20, 50];
        const int available = 250, gap = 8;
        var pages = SettingsForm.PartitionSettingsGroups(heights, available, gap, false);
        Assert.True(pages.Count > 1);
        Assert.Equal(Enumerable.Range(0, heights.Length), pages.SelectMany(page => page));
        foreach (var page in pages)
            Assert.True(page.Sum(index => heights[index]) + (page.Length - 1) * gap <= available);
    }

    [Fact]
    public void Explicit_shortcut_subpages_remain_distinct_even_when_they_fit()
    {
        var pages = SettingsForm.PartitionSettingsGroups([50, 50], 500, 8, true);
        Assert.Equal(2, pages.Count);
        Assert.Equal([0], pages[0]); Assert.Equal([1], pages[1]);
    }
}
