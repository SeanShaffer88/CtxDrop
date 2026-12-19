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

    static string UiSource(string file) => SourceText.Read(Path.Combine(SourceDir, "UI", file));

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
    public void Settings_pages_keep_navigation_and_close_outside_the_content_host()
    {
        var form = UiSource("SettingsForm.cs");
        Assert.Contains("AutoScroll = false", form);
        Assert.DoesNotContain("AutoScroll = true", form);
        Assert.Contains("root.Controls.Add(BuildSettingsSearchBox(), 0, 0)", form);
        Assert.Contains("root.Controls.Add(_navigation, 0, 1)", form);
        Assert.Contains("root.Controls.Add(contentHost, 1, 1)", form);
        Assert.Contains("root.Controls.Add(buttons, 0, 2)", form);
        Assert.Contains("FitNavigationToWorkingArea", form);
        Assert.Contains("WorkingArea", form);
        Assert.Contains("CancelButton = close", form);
        Assert.Contains("TabIndex = 90", form);
    }

    [Fact]
    public void Settings_measures_pages_and_preserves_every_group_on_reachable_subpages()
    {
        var form = UiSource("SettingsForm.cs");
        Assert.Contains("GetPreferredSize(new Size(width, 0))", form);
        Assert.Contains("PartitionSettingsGroups", form);
        Assert.Contains("_pageTabs.Visible = _slices.Count > 1", form);
        Assert.Contains("group.Content.Visible = false", form);
        Assert.Contains("RestoreTransientPreview()", form);
        Assert.DoesNotContain("AutoScrollMinSize", form);
    }
    [Fact]
    public void Settings_inputs_carry_spoken_names()
    {
        var form = UiSource("SettingsForm.cs");
        // Every field whose visible label is shared or sits in another row
        // names itself for a screen reader.
        foreach (var field in new[] { "_sizeW", "_sizeH", "_opacity", "_language", "_hotkey", "_settingsSearch", "_settingsMatches" })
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
