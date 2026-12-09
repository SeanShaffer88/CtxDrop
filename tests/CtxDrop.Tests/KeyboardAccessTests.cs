using System.Text.Json;
using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

/// <summary>
/// Keyboard access: the drop target's menu, the Settings window's sections, the Backups
/// window buttons, the action row's right-click menu, and the Watch folder dialog
/// carry one mnemonic each, unique within the menu, section or dialog that shows them, in
/// every language. The theme buttons are in the Tab order, the drop target
/// opens its menu from the keyboard, and the Backups list and report have spoken names.
/// The checks read the locale files and the UI source, the same way LocalizationTests
/// scans the source, because the forms themselves need a Windows desktop to run.
/// </summary>
public class KeyboardAccessTests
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

    // Slots: items that replace each other in one menu slot (Lock/Unlock, the two FFmpeg
    // states) form one slot; a letter may repeat inside a slot but never across slots.
    static readonly string[][][] Groups =
    [
        [ // the drop target's menu, top level: work only, plus the two window doors
            ["target.lock", "target.unlock"], ["target.choose"], ["target.paste"], ["button.manage"],
            ["target.settingsOpen"], ["target.exit"],
        ],
        [ // the Settings window: the appearance labels and switches (the theme and
          // style names themselves are a radio group each; the themes carry no &)
            ["target.theme"], ["target.style"], ["target.opacity"], ["target.language"], ["target.onTop"], ["target.snap"],
            ["target.showLabel"],
        ],
        [ // the Settings window: the box design radio group
            ["style.tile"], ["style.edge"], ["style.minimal"],
        ],
        [ // the Settings window: the integration buttons and the hotkey label
          // (the chord names and Off are combo items; combo items show no mnemonic)
            ["target.sendTo"], ["target.desktop"], ["target.hotkey"], ["target.ffmpegMissing", "target.ffmpegFound"],
            ["target.ai"], ["target.aiClaudeCode"], ["target.aiJson"], ["target.aiCodex"], ["target.aiGuide"], ["target.useTray"],
        ],
        [ // the Settings window: the logs and files buttons
            ["target.log"], ["target.settings"],
        ],
        [ // the Backups window buttons
            ["backups.restore"], ["backups.delete"], ["backups.close"],
        ],
        [ // the action row's right-click menu in the menu window
            ["menu.addFavorite", "menu.removeFavorite"], ["menu.hide", "menu.unhide"], ["menu.showHidden"],
        ],
        [ // the Watch folder dialog: the rule list buttons and the rule editor
            ["watch.add"], ["watch.remove"], ["watch.enable"], ["watch.folder"], ["watch.browse"],
            ["watch.action"], ["watch.preset"], ["watch.save"], ["watch.cancel"],
        ],
    ];

    static char? Mnemonic(string text)
    {
        for (int i = 0; i + 1 < text.Length; i++)
            if (text[i] == '&' && text[i + 1] != '&') return char.ToLowerInvariant(text[i + 1]);
        return null;
    }

    [Theory, MemberData(nameof(Languages))]
    public void Menu_mnemonics_exist_and_never_clash(string code)
    {
        var table = Table(code);
        foreach (var group in Groups)
        {
            var seen = new Dictionary<char, string>();
            foreach (var slot in group)
            {
                foreach (var key in slot)
                {
                    var text = table[key];
                    Assert.True(text.Count(c => c == '&') == 1, $"{code}:{key} needs exactly one mnemonic marker: \"{text}\"");
                    var letter = Mnemonic(text);
                    Assert.True(letter != null, $"{code}:{key} has no mnemonic letter: \"{text}\"");
                    if (seen.TryGetValue(letter!.Value, out var other))
                        Assert.True(slot.Contains(other), $"{code}: mnemonic '{letter}' clashes between {other} and {key}");
                    else seen[letter.Value] = key;
                }
            }
        }
    }

    static string UiSource(string file) => File.ReadAllText(Path.Combine(SourceDir, "UI", file));

    [Fact]
    public void Theme_buttons_are_in_the_tab_order_with_a_focus_cue()
    {
        var theme = UiSource("Theme.cs");
        Assert.Contains("TabStop = true", theme);
        Assert.Contains("GotFocus", theme); // the accent border that shows keyboard focus
    }

    [Fact]
    public void Drop_target_opens_its_menu_from_the_keyboard()
    {
        var form = UiSource("DropTargetForm.cs");
        Assert.Contains("Keys.Enter", form);
        Assert.Contains("Keys.Apps", form);
        Assert.Contains("_menu.Show", form);
        // The picker is the host's one flow, not a second dialog built in the form.
        Assert.Contains("_host.ChooseFiles(this, Bounds)", form);
        Assert.DoesNotContain("new OpenFileDialog", form);
    }

    [Fact]
    public void Drop_box_options_are_wired()
    {
        var form = UiSource("DropTargetForm.cs");
        var settings = UiSource("SettingsForm.cs");
        // Always on top is a switch in the Settings window; the box's setter persists it.
        Assert.Contains("SetTopMost(", settings);
        Assert.Contains("s.DropTarget.AlwaysOnTop", form);
        // The style picker reads the persisted style and applies a picked one at once.
        Assert.Contains("Loc.T(\"target.style\"", settings);
        Assert.Contains("DropBoxStyle.Names", settings);
        Assert.Contains("s.DropTarget.Style", form);
        // Resize rides the hit test, is gated on the position lock, and persists the size.
        Assert.Contains("WmNcHitTest", form);
        Assert.Contains("_locked", form);
        Assert.Contains("s.DropTarget.Width", form);
        Assert.Contains("s.DropTarget.Height", form);
    }

    [Fact]
    public void Global_hotkey_is_wired()
    {
        var form = UiSource("SettingsForm.cs");
        // The Settings window offers the fixed chords and Off, and hands picks to the host.
        Assert.Contains("Loc.T(\"target.hotkey\"", form);
        Assert.Contains("HotkeyChord.Choices", form);
        Assert.Contains("_host.SetHotkey", form);
        Assert.Contains("Loc.T(\"target.hotkeyInUse\"", form);
        // The host owns the registration and the show/hide toggle.
        var host = UiSource("AppHost.cs");
        Assert.Contains("GlobalHotkey", host);
        Assert.Contains("ToggleDropTarget", host);
        // The saved value is normalized through the chord rules on load.
        var settings = File.ReadAllText(Path.Combine(SourceDir, "Core", "Settings.cs"));
        Assert.Contains("HotkeyChord.Normalize", settings);
    }

    [Fact]
    public void Watch_rules_are_wired()
    {
        var host = UiSource("AppHost.cs");
        // One service per enabled rule, applied from the saved list after the dialog saves.
        Assert.Contains("EnabledRules", host);
        Assert.Contains("ApplyWatchSettings", host);
        Assert.Contains("WatchServiceFor", host);
        // The dialog edits a list of rules, not the one saved rule.
        var form = UiSource("WatchForm.cs");
        Assert.Contains("watch.add", form);
        Assert.Contains("watch.remove", form);
        Assert.Contains("s.WatchRules", form);
        // The single-rule config migrates into the list on load and is never written back.
        var settings = File.ReadAllText(Path.Combine(SourceDir, "Core", "Settings.cs"));
        Assert.Contains("WatchRules", settings);
        Assert.Contains("Watch = null", settings);
    }

    [Fact]
    public void Favorites_and_recent_sections_are_wired()
    {
        var form = UiSource("MenuForm.cs");
        // Favorites lead the list under their own header; recents follow; dead ids prune at load.
        Assert.Contains("Loc.T(\"menu.favorites\"", form);
        Assert.Contains("_settings.RecentActions", form);
        Assert.Contains("ActionLists.Prune", form);
        // Every job run records itself as recent in the one runner all surfaces share.
        var jobs = File.ReadAllText(Path.Combine(SourceDir, "Core", "Jobs.cs"));
        Assert.Contains("ActionLists.RecordRun", jobs);
    }

    [Fact]
    public void Backups_window_names_its_controls_and_orders_its_tabs()
    {
        var form = UiSource("BackupsForm.cs");
        Assert.Contains("_list.AccessibleName", form);
        Assert.Contains("_report.AccessibleName", form);
        Assert.Contains("backups.close", form);
        Assert.Contains("_list.TabIndex = 1", form);
        Assert.Contains("_report.TabIndex = 3", form);
        Assert.Contains("_restore.TabIndex = 0", form);
        Assert.Contains("_delete.TabIndex = 1", form);
    }

    [Fact]
    public void Dialogs_assign_tab_indexes_in_reading_order()
    {
        Assert.Contains("TabIndex", UiSource("ParamDialog.cs"));
        Assert.Contains("TabIndex", UiSource("MenuForm.cs"));
        Assert.Contains("_presets.TabIndex = 0", UiSource("ParamDialog.cs"));
        Assert.Contains("ok.TabIndex = 0", UiSource("ParamDialog.cs"));
    }
}
