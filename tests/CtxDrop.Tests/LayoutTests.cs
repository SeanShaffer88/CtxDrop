using System.Text.Json;
using System.Text.RegularExpressions;
using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

/// <summary>
/// Layout on small and scaled screens: the Settings window caps itself at the
/// working area and scrolls its sections while Close stays pinned, the Manage
/// window fits the same screens, and the tile size's width and height boxes —
/// two fields under one visible label — carry distinct spoken names in every
/// language. Like KeyboardAccessTests, the checks read the UI source and the
/// locale files; the live window behavior is proven by the layout-proof
/// workflow's UI Automation run.
/// </summary>
public class LayoutTests
{
    static string SourceDir
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CtxDrop.slnx"))) dir = dir.Parent;
            return Path.Combine(dir!.FullName, "src", "CtxDrop");
        }
    }

    static string UiSource(string file) => File.ReadAllText(Path.Combine(SourceDir, "UI", file));

    static Dictionary<string, string> LoadFile(string code) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(SourceDir, "Localization", code + ".json")))!;

    public static IEnumerable<object[]> Languages()
    {
        yield return ["en"];
        foreach (var l in Loc.Languages.Where(l => l.Code != "en")) yield return [l.Code];
    }

    static Dictionary<string, string> Table(string code) =>
        code == "en" ? LocalizationTests.EnglishKeys().Simple : LoadFile(code);

    [Fact]
    public void Settings_sections_scroll_under_a_pinned_close_row()
    {
        var form = UiSource("SettingsForm.cs");
        // The sections sit in a scrolling panel; the button row is the root's
        // fixed second row, outside the scroll area, so Close never scrolls away.
        Assert.Contains("AutoScroll = true", form);
        Assert.Contains("_scroll.Controls.Add(_sections)", form);
        Assert.Contains("root.Controls.Add(_scroll, 0, 0)", form);
        Assert.Contains("root.Controls.Add(buttons, 0, 1)", form);
        // The window sizes itself to its content, capped at the working area —
        // it no longer grows past the screen, and it is not shrink-wrapped by
        // the old AutoSize, which had no cap at all.
        Assert.Contains("FitToWorkingArea", form);
        Assert.Contains("WorkingArea", form);
        Assert.DoesNotContain("GrowAndShrink", form);
        // Close stays the cancel button at the end of the tab order.
        Assert.Contains("CancelButton = close", form);
        Assert.Contains("TabIndex = 90", form);
    }

    [Fact]
    public void Settings_scroll_range_is_stated_not_inferred()
    {
        var form = UiSource("SettingsForm.cs");
        // The scroll range is the sections' preferred size, stated outright
        // as the panel's minimum scroll size: AutoScroll's inference from
        // an AutoSize TableLayoutPanel child's bounds left the range no
        // taller than the panel on the layout proof's small screen, and
        // the panel never scrolled.
        Assert.Contains("_scroll.AutoScrollMinSize", form);
        Assert.Contains("_sections.GetPreferredSize(Size.Empty)", form);
        // The range is restated when the sections change size and once the
        // window is up, so it cannot go stale after the layout settles.
        Assert.Contains("_sections.SizeChanged += (_, _) => RefreshScrollRange()", form);
        Assert.Contains("Shown += (_, _) => RefreshScrollRange()", form);
    }

    [Fact]
    public void Settings_inputs_carry_spoken_names()
    {
        var form = UiSource("SettingsForm.cs");
        // Every field whose visible label is shared or sits in another row
        // names itself for a screen reader.
        foreach (var field in new[] { "_sizeW", "_sizeH", "_opacity", "_language", "_hotkey" })
            Assert.Contains($"{field}.AccessibleName", form);
        // The parameter dialog names each input with its own parameter's label.
        Assert.Contains("input.AccessibleName = Loc.ParamLabel(p)", UiSource("ParamDialog.cs"));
    }

    [Fact]
    public void Settings_size_boxes_do_not_share_one_name()
    {
        var form = UiSource("SettingsForm.cs");
        Assert.Contains("_sizeW.AccessibleName = Loc.T(\"settings.sizeWidth\", \"Width\")", form);
        Assert.Contains("_sizeH.AccessibleName = Loc.T(\"settings.sizeHeight\", \"Height\")", form);
        // The old shared name is gone from both boxes (the visible row label
        // keeps the one "Size" caption; only the spoken names split).
        Assert.DoesNotContain("box.AccessibleName = PlainLabel(\"settings.size\"", form);
    }

    [Theory, MemberData(nameof(Languages))]
    public void Size_width_and_height_names_differ_in_every_language(string code)
    {
        var table = Table(code);
        var width = table["settings.sizeWidth"];
        var height = table["settings.sizeHeight"];
        Assert.False(string.IsNullOrWhiteSpace(width), $"{code}: settings.sizeWidth is empty");
        Assert.False(string.IsNullOrWhiteSpace(height), $"{code}: settings.sizeHeight is empty");
        Assert.False(string.Equals(width, height, StringComparison.OrdinalIgnoreCase),
            $"{code}: the width and height boxes share one spoken name: \"{width}\"");
    }

    [Fact]
    public void Manage_window_fits_and_stays_inside_a_small_screen()
    {
        var form = UiSource("ManageForm.cs");
        // On load the window pulls itself inside the working area.
        Assert.Contains("WorkingArea", form);
        Assert.Contains("Screen.FromRectangle(Bounds)", form);
        // Its minimum fits the small-screen case (1024x600 at 150% shows
        // about 682x400 logical pixels); the pages shrink their lists to fit.
        var min = Regex.Match(form, @"MinimumSize = new Size\((\d+), (\d+)\)");
        Assert.True(min.Success, "ManageForm sets no MinimumSize");
        Assert.True(int.Parse(min.Groups[1].Value) <= 682, "ManageForm minimum width exceeds a small screen");
        Assert.True(int.Parse(min.Groups[2].Value) <= 400, "ManageForm minimum height exceeds a small screen");
    }
}
