using System.Text.Json;
using System.Text.RegularExpressions;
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
            ["settings.tileTheme"], ["settings.popupTheme"], ["target.style"], ["settings.size"], ["target.opacity"], ["target.language"],
            ["target.onTop"], ["target.snap"], ["target.showLabel"],
        ],
        [ // the Settings window: the box design radio group
            ["style.tile"], ["style.edge"], ["style.minimal"],
        ],
        [ // the Settings window: the accent radio group
            ["settings.accentMatch"], ["settings.accentCustom"],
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
        [ // the Recent runs page buttons in the Manage window
            ["recent.open"], ["recent.retry"], ["recent.close"],
        ],
        [ // the action row's right-click menu in the menu window
            ["menu.addFavorite", "menu.removeFavorite"], ["menu.hide", "menu.unhide"], ["menu.showHidden"],
        ],
        [ // the Watch folder dialog: the rule list buttons and the rule editor
            ["watch.add"], ["watch.remove"], ["watch.enable"], ["watch.folder"], ["watch.browse"],
            ["watch.action"], ["watch.preset"], ["watch.save"], ["watch.cancel"],
        ],
        [ // the menu window's sample step: run the rest, or stop after the sample;
          // a video sample adds its Play/Pause pair (one slot: they trade places)
          // and the Open button beside them
            ["sample.runRest"], ["sample.stop"], ["sample.play", "sample.pause"], ["sample.open"],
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

    static string UiSource(string file) => SourceText.Read(Path.Combine(SourceDir, "UI", file));

    [Theory]
    [InlineData("MenuForm.cs", "review.heading")]
    [InlineData("MenuForm.cs", "done.undoHeading")]
    [InlineData("BackupsForm.cs", "backups.confirmDelete")]
    [InlineData("BackupsForm.cs", "backups.confirmRestore")]
    public void Existing_file_change_confirmations_use_the_safe_dialog(string file, string headingKey)
    {
        Assert.Matches(
            "FileChangeConfirmation\\.Create\\s*\\(\\s*Loc\\.T\\(\"" + Regex.Escape(headingKey) + "\"",
            UiSource(file));
    }

    [Fact]
    public void File_change_task_dialog_defaults_to_its_cancel_button()
    {
        var confirm = new System.Windows.Forms.TaskDialogButton("Change files");
        var page = UI.FileChangeConfirmation.Create("Change files?", "Details", confirm);

        Assert.Equal(2, page.Buttons.Count);
        Assert.Same(confirm, page.Buttons[0]);
        Assert.Same(page.Buttons[1], page.DefaultButton);
    }

    [Fact]
    public void Keyboard_help_is_read_only_and_dismissible()
    {
        var page = UI.KeyboardHelp.Create();
        Assert.Equal(Loc.T("keyboard.help", "Keyboard shortcuts"), page.Heading);
        Assert.Contains("Ctrl+V", page.Text);
        Assert.Contains("Tab", page.Text);
        Assert.Contains(TaskDialogButton.Close, page.Buttons);
        Assert.Single(page.Buttons);
        Assert.True(page.AllowCancel);
        Assert.Same(page.Buttons[0], page.DefaultButton);
    }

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
    public void Tile_theme_and_accent_are_wired()
    {
        var settings = UiSource("SettingsForm.cs");
        var form = UiSource("DropTargetForm.cs");
        // The window offers two theme pickers: the tile's (graphite first) and the popup's.
        Assert.Contains("settings.tileTheme", settings);
        Assert.Contains("settings.popupTheme", settings);
        Assert.Contains("PreviewTileTheme", settings);
        Assert.Contains("SetTileTheme", settings);
        // The box persists the tile theme apart from the popup theme, and its face
        // paints from the tile palette, not the applied one.
        Assert.Contains("s.TileTheme", form);
        Assert.Contains("Theme.For(_tileTheme)", form);
        // The accent row hands its pick to the box, which saves it and sets the
        // override on Theme; the app sets the saved override at startup.
        Assert.Contains("settings.accentMatch", settings);
        Assert.Contains("settings.accentCustom", settings);
        Assert.Contains("s.Accent", form);
        Assert.Contains("SetAccentOverride", form);
        Assert.Contains("SetAccentOverride", UiSource("Theme.cs"));
        Assert.Contains("SetAccentOverride(startSettings.Accent)", File.ReadAllText(Path.Combine(SourceDir, "Program.cs")));
        // The preview strip paints both states through TileFace, from the one color math.
        Assert.Contains("TileFace.Paint", settings);
        Assert.Contains("FaceColorsFor", settings);
        Assert.Contains("settings.previewIdle", settings);
        Assert.Contains("settings.previewReady", settings);
    }

    [Fact]
    public void Tile_theme_ids_cover_the_picker()
    {
        // Every id the tile picker offers — graphite plus each app theme in
        // Theme.Names — is a value Settings.Normalize keeps; the two lists
        // (Settings.cs and Theme.cs) cannot drift apart silently.
        var theme = UiSource("Theme.cs");
        var ids = Regex.Matches(theme, "\\(\"(\\w+)\",\\s*\"").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(8, ids.Count); // system, Windows glass and the six named designs in Names
        foreach (var id in ids.Append("graphite"))
        {
            var s = new Settings { TileTheme = id };
            s.Normalize();
            Assert.Equal(id, s.TileTheme);
        }
    }

    [Fact]
    public void Settings_and_manage_windows_paint_their_trees()
    {
        // One painter walks each window's whole control tree: stock controls do
        // not follow a form's colors (white lists, unreadable group captions),
        // so every one of these windows must go through it, and the lists in
        // the Manage window's editors must draw their own rows from the palette.
        var theme = UiSource("Theme.cs");
        Assert.Contains("PaintTree", theme);
        Assert.Contains("OwnerDrawFixed", theme);
        foreach (var file in new[] { "SettingsForm.cs", "ManageForm.cs", "ChainsForm.cs", "WatchForm.cs", "BackupsForm.cs" })
            Assert.Contains("PaintTree", UiSource(file));
        foreach (var file in new[] { "ChainsForm.cs", "WatchForm.cs", "BackupsForm.cs" })
            Assert.Contains("OwnerDrawList", UiSource(file));
        // The Settings window's popup-theme preview repaints the whole tree,
        // not just the form's own background.
        Assert.Contains("Theme.PaintTree(this, palette)", UiSource("SettingsForm.cs"));
    }

    [Fact]
    public void Manage_window_uses_top_tabs()
    {
        var form = UiSource("ManageForm.cs");
        // Four tabs across the top — chains, watch folders, undo backups,
        // recent runs — and no page list on the left any more.
        Assert.Contains("chains.title", form);
        Assert.Contains("manage.watch", form);
        Assert.Contains("backups.title", form);
        Assert.Contains("manage.recent", form);
        Assert.DoesNotContain("ListBox", form);
    }

    [Fact]
    public void Recent_runs_page_reads_the_journal_and_offers_a_retry()
    {
        var form = UiSource("RecentRunsForm.cs");
        // The page is a history view over the run journal: it lists the
        // recorded runs, opens a run's outputs, and hands a retry of the
        // failed files to its host as a ready-made pending run.
        Assert.Contains("RunHistory.Load", form);
        Assert.Contains("PaintTree", form);
        Assert.Contains("OwnerDrawList", form);
        Assert.Contains("RetryRequested", form);
        Assert.Contains("RunFileState.Failed", form);
        var manage = UiSource("ManageForm.cs");
        Assert.Contains("RecentRunsForm", manage);
        Assert.Contains("RetrySeed", manage);
    }

    [Fact]
    public void The_job_pipeline_journals_every_run_and_resume_reads_it()
    {
        // Every surface runs through the one JobRunner, so the journal hooks
        // live there: a job records its start and its verified result.
        var jobs = File.ReadAllText(Path.Combine(SourceDir, "Core", "Jobs.cs"));
        Assert.Contains("RunHistory.JobStarted", jobs);
        Assert.Contains("RunHistory.JobFinished", jobs);
        // The resume prompt decides from the journal: done files skip,
        // changed files are named, uncertain files wait for a yes.
        var menu = UiSource("MenuForm.cs");
        Assert.Contains("ResumePlanner.Plan", menu);
        Assert.Contains("resume.resumeRetry", menu);
    }

    [Fact]
    public void Chains_page_numbers_its_steps_and_offers_a_create_button()
    {
        var form = UiSource("ChainsForm.cs");
        // The step rows carry their order as a number; the step data does not change.
        Assert.Contains("{i + 1}. ", form);
        // No chain picked: one centered Create a chain offer, in the accent
        // (the primary tag the tree painter reads), instead of blank panes.
        Assert.Contains("chains.create", form);
        Assert.Contains("Tag = \"primary\"", form);
        Assert.Contains("RefreshEmptyState", form);
    }

    [Fact]
    public void Settings_window_probes_ffmpeg_after_first_paint()
    {
        var settings = UiSource("SettingsForm.cs");
        // The FFmpeg probe — a settings load, nine path checks, and a walk of
        // every PATH folder — never runs while the window opens. The first
        // open defers it until the window is up and shows a looking-for line
        // meanwhile; later opens read the kept result; only a setup or
        // locate run probes again.
        Assert.Contains("target.ffmpegChecking", settings);
        Assert.Contains("Shown +=", settings);
        Assert.Contains("BeginInvoke(() => RefreshFfmpeg())", settings);
        Assert.Contains("_ffmpegProbed", settings);
        Assert.Contains("RefreshFfmpeg(reprobe: true)", settings);
        // The constructor holds no bare probe call: the only RefreshFfmpeg
        // calls in it ride the Shown deferral and the click handler.
        var ctor = settings[..settings.IndexOf("static TableLayoutPanel RadioGrid", StringComparison.Ordinal)];
        Assert.DoesNotContain("\n        RefreshFfmpeg();", ctor);
    }

    [Fact]
    public void Chains_empty_state_replaces_the_editor_instead_of_covering_it()
    {
        var form = UiSource("ChainsForm.cs");
        // The Create a chain offer and the editor are both docked to fill;
        // shown together, the editor paints over the offer and the button
        // never appears. The page shows exactly one of them at a time.
        Assert.Contains("_empty.Visible = empty", form);
        Assert.Contains("_editor.Visible = !empty", form);
        Assert.DoesNotContain("BringToFront", form);
    }

    [Fact]
    public void Themed_lists_and_text_inputs_have_no_light_border()
    {
        var theme = UiSource("Theme.cs");
        // The stock border of a list box, a text box and a number spinner is
        // drawn in a fixed light color; the tree painter removes it so the
        // surface color carries the edge in every window it paints.
        Assert.Contains("case ListBox", theme);
        Assert.Contains("case TextBoxBase", theme);
        Assert.Contains("case NumericUpDown", theme);
        Assert.Contains("BorderStyle = BorderStyle.None", theme);
    }

    [Fact]
    public void Settings_window_has_a_size_control_and_a_no_log_line()
    {
        var settings = UiSource("SettingsForm.cs");
        // The tile size is edited in the window, through the box's own setter —
        // the same clamp and save the drag resize makes.
        Assert.Contains("settings.size", settings);
        Assert.Contains("SetTileSize", settings);
        Assert.Contains("LogicalSize", settings);
        // No log file yet is stated in plain words, not left as a dead button.
        Assert.Contains("settings.noLog", settings);
        var target = UiSource("DropTargetForm.cs");
        Assert.Contains("SetTileSize", target);
        Assert.Contains("LogicalSize", target);
        Assert.Contains("s.DropTarget.Width", target);
        Assert.Contains("s.DropTarget.Height", target);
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
    public async Task Favorite_and_recent_marks_remain_on_the_original_category_leaves()
    {
        using var directory = new TestDir();
        var input = Make.Item(directory.File("notes.txt", "alpha\nbeta\n"), directory.Path);
        var settings = Make.Settings(); settings.PinnedActions = ["file.hash"]; settings.RecentActions = ["text.lines", "file.hash"];
        var tree = ActionMenuTree.Build(ActionRegistry.Create(settings), [input], MenuContentEvidence.Inspect([input]));
        Assert.DoesNotContain(tree, node => node is ActionMenuLeaf);
        Assert.Equal("file", Assert.IsType<ActionMenuBranch>(tree[^1]).Id);
        IEnumerable<ActionMenuLeaf> Leaves(IEnumerable<ActionMenuNode> nodes) => nodes.SelectMany(node => node is ActionMenuLeaf leaf ? [leaf] : node is ActionMenuBranch branch ? Leaves(branch.Children) : []);
        var hash = Assert.Single(Leaves(tree), leaf => leaf.Action.Id == "file.hash");
        var lines = Assert.Single(Leaves(tree), leaf => leaf.Action.Id == "text.lines");
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var type = typeof(Settings).Assembly.GetType("CtxDrop.UI.MenuForm", true)!;
                const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                using var form = (Form)Activator.CreateInstance(type, flags, null, [null, new[] { input.Path }, null, null, null, false, null], null)!;
                type.GetField("_settings", flags)!.SetValue(form, settings);
                type.GetField("_items", flags)!.SetValue(form, new List<InputItem> { input });
                var create = type.GetMethod("TreeItem", flags)!;
                using var favorite = (ToolStripMenuItem)create.Invoke(form, [hash, false])!;
                using var recent = (ToolStripMenuItem)create.Invoke(form, [lines, false])!;
                Assert.Contains("★", favorite.Text); Assert.Contains("2", favorite.Text);
                Assert.Contains(Loc.T("menu.favoriteBadge", "Favorite"), favorite.AccessibleName);
                Assert.Contains(Loc.F("menu.recentBadge", "Recent {0}", 2), favorite.AccessibleName);
                Assert.Contains(Loc.F("menu.recentBadge", "Recent {0}", 2), favorite.ToolTipText);
                Assert.DoesNotContain("★", recent.Text); Assert.Contains("1", recent.Text);
                Assert.Equal(hash, favorite.Tag); Assert.Equal(lines, recent.Tag);
                completion.SetResult();
            }
            catch (Exception error) { completion.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(thread.Join(1000));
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
        Assert.Contains("_saveCopy.TabIndex = 0", form);
        Assert.Contains("_restore.TabIndex = 1", form);
        Assert.Contains("_delete.TabIndex = 2", form);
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
