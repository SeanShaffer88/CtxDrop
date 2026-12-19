using CtxDrop.UI;

namespace CtxDrop.Tests;

[Collection("Native menu focus")]
public sealed class BatchOutputReviewTests
{
    static DropAction Action(string id, Settings settings) => ActionRegistry.Create(settings).Single(a => a.Id == id);

    [Fact]
    public void Review_only_ordinary_multi_input_output_actions()
    {
        var settings = Make.Settings();
        var conversion = Action("text.csv.tsv", settings);
        Assert.True(BatchOutputReview.ShouldOffer(conversion, 2, false));
        Assert.False(BatchOutputReview.ShouldOffer(conversion, 1, false));
        Assert.False(BatchOutputReview.ShouldOffer(conversion, 2, true));
        Assert.False(BatchOutputReview.ShouldOffer(Action("file.rename", settings), 2, true));
        Assert.False(BatchOutputReview.ShouldOffer(Action("file.copypath", settings), 2, false));
        Assert.False(BatchOutputReview.ShouldOffer(Action("image.resize", settings), 2, false));
        Assert.False(BatchOutputReview.ShouldOffer(new DropAction
        {
            Id = "test.unknown", Title = "Unknown side effects", Section = Sections.File,
            Run = (_, _) => Task.CompletedTask,
        }, 2, false));
        Assert.False(BatchOutputReview.ShouldOffer(new DropAction
        {
            Id = "test.sensitive", Title = "Sensitive", Section = Sections.File,
            Run = (_, _) => Task.CompletedTask, PlannedOutput = (_, _) => new("unused", ".txt"),
            Params = [new("private", "Private", ParamKind.Text, "", Sensitive: true)],
        }, 2, false));
    }

    [Fact]
    public void Folder_choice_is_limited_and_validation_never_creates_a_destination()
    {
        using var dir = new TestDir();
        var settings = Make.Settings();
        Assert.True(BatchOutputReview.CanChooseFolder(Action("text.txt.html", settings)));
        Assert.True(BatchOutputReview.CanChooseFolder(Action("text.filterlines", settings)));
        Assert.False(BatchOutputReview.CanChooseFolder(Action("text.csv.tsv", settings)));
        Assert.False(BatchOutputReview.CanChooseFolder(Action("image.resize", settings)));
        Assert.False(BatchOutputReview.CanChooseFolder(Action("file.rename", settings)));
        Assert.Equal(dir.Path, BatchOutputReview.ValidateFolder(dir.Path));
        var absent = Path.Combine(dir.Path, "not-created");
        Assert.Null(BatchOutputReview.ValidateFolder(absent));
        Assert.Null(BatchOutputReview.ValidateFolder("relative"));
        Assert.Null(BatchOutputReview.ValidateFolder(Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
        Assert.Null(BatchOutputReview.ValidateFolder(dir.File("existing.txt", "existing")));
        Assert.False(Directory.Exists(absent));

        var action = Action("text.txt.html", settings);
        var input = Make.Item(dir.File("one.txt", "sample"), dir.Path);
        var plan = BatchOutputReview.Describe(action, [input], 1, false,
            settings.WithOutputDirectory(dir.Path), Make.NoParams, default);
        var prior = Loc.Current;
        try
        {
            Loc.Apply("en");
            var choose = new TaskDialogButton("Choose output folder…");
            var page = BatchOutputReview.Page(action, plan, new TaskDialogButton("Run"), choose, overridden: true);
            Assert.Contains("for this run only", page.Text);
            Assert.Contains(dir.Path, page.Text);
            Assert.Contains("one.html", page.Text);
            Assert.Contains(choose, page.Buttons);
            Assert.Equal("beside", settings.OutputLocation);
            Assert.Null(settings.OutputFolder);
        }
        finally { Loc.Apply(prior); }
    }

    [Fact]
    public void Exact_snapshot_preview_counts_the_subset_and_picks_keep_both_examples_without_writing()
    {
        using var d = new TestDir();
        string left = Directory.CreateDirectory(Path.Combine(d.Path, "left")).FullName;
        string right = Directory.CreateDirectory(Path.Combine(d.Path, "right")).FullName;
        string folder = Directory.CreateDirectory(Path.Combine(d.Path, "out")).FullName;
        string original = d.File("out/report.tsv", "existing");
        InputItem a = Make.Item(d.File("left/report.csv", "a,b\n1,2"), left);
        InputItem b = Make.Item(d.File("right/report.csv", "a,b\n3,4"), right);
        var settings = Make.Settings().WithOutputDirectory(folder);
        var action = Action("text.csv.tsv", settings);

        var plan = BatchOutputReview.Describe(action, [a, b], 3, true, settings, Make.NoParams, CancellationToken.None);

        Assert.Equal(2, plan.Selected);
        Assert.Equal(1, plan.Skipped);
        Assert.True(plan.Truncated);
        Assert.Equal([folder], plan.Folders);
        Assert.Equal(["report_2.tsv", "report_3.tsv"], plan.Examples.Select(x => x.Output));
        Assert.All(plan.Examples, x => Assert.True(x.Collision));
        Assert.All(plan.Examples, x => Assert.False(OutputPlanner.IsReserved(Path.Combine(folder, x.Output))));
        Assert.Equal("existing", File.ReadAllText(original));
        Assert.Equal([Path.GetFullPath(original)], Directory.GetFiles(folder));
        var prior = Loc.Current;
        TaskDialogPage page;
        try { Loc.Apply("en"); page = BatchOutputReview.Page(action, plan, new TaskDialogButton("Run")); }
        finally { Loc.Apply(prior); }
        Assert.Contains("2 files selected for this action. 1 other detected files skipped.", page.Text);
        Assert.Contains("The folder scan stopped at its limit.", page.Text);
        Assert.Contains(folder, page.Text);
        Assert.Contains("report_2.tsv (name already in use in this preview)", page.Text);
        Assert.Contains("Existing files stay.", page.Text);
    }

    [Fact]
    public void Preview_bounds_examples_and_reports_configured_folders_without_creating_them()
    {
        using var d = new TestDir();
        var settings = Make.Settings();
        settings.OutputLocation = "subfolder";
        settings.SubfolderName = "not-created";
        var inputs = Enumerable.Range(0, 8).Select(i =>
        {
            string folder = Directory.CreateDirectory(Path.Combine(d.Path, i.ToString())).FullName;
            return Make.Item(d.File($"{i}/sample.csv", "x,y\n1,2"), folder);
        }).ToArray();

        var plan = BatchOutputReview.Describe(Action("text.csv.tsv", settings), inputs, inputs.Length, false,
            settings, Make.NoParams, CancellationToken.None);

        Assert.Equal(inputs.Length, plan.FolderCount);
        Assert.Equal(3, plan.Folders.Count);
        Assert.Equal(BatchOutputReview.ExampleLimit, plan.Examples.Count);
        Assert.All(inputs, item => Assert.False(Directory.Exists(Path.Combine(item.Dir, settings.SubfolderName))));
    }

    [Fact]
    public void Network_output_is_reported_without_probing_and_cancel_is_dialog_default()
    {
        var settings = Make.Settings().WithOutputDirectory(@"\\example.invalid\output");
        var files = new[] { new InputItem { Path = @"C:\placeholder\a.csv", BaseDir = @"C:\placeholder" },
                            new InputItem { Path = @"C:\placeholder\b.csv", BaseDir = @"C:\placeholder" } };
        var action = Action("text.csv.tsv", settings);
        var plan = BatchOutputReview.Describe(action, files, files.Length, false, settings, Make.NoParams, CancellationToken.None);
        Assert.Equal([settings.OutputFolder!], plan.Folders);
        Assert.Empty(plan.Examples);
        var run = new TaskDialogButton("Run");
        var page = BatchOutputReview.Page(action, plan, run);
        Assert.NotSame(run, page.DefaultButton);
        Assert.True(page.AllowCancel);
    }

    [Fact]
    public void Conflict_scan_shows_existing_and_duplicate_names_beyond_the_output_examples()
    {
        using var d = new TestDir();
        string output = Directory.CreateDirectory(Path.Combine(d.Path, "out")).FullName;
        string existing = d.File("out/occupied.html", "existing");
        var inputs = Enumerable.Range(0, BatchOutputReview.CollisionCheckLimit + 1)
            .Select(i =>
            {
                string name = i is 6 or 7 ? "repeated.txt" : i == 8 ? "occupied.txt" : $"unique{i}.txt";
                string folder = Path.Combine(d.Path, $"input{i}");
                return new InputItem { Path = Path.Combine(folder, name), BaseDir = folder };
            }).ToArray();
        var settings = Make.Settings().WithOutputDirectory(output);
        var action = Action("text.txt.html", settings);
        var plan = BatchOutputReview.Describe(action, inputs, inputs.Length, false, settings, Make.NoParams, default);
        Assert.Equal(BatchOutputReview.ExampleLimit, plan.Examples.Count);
        Assert.Equal(BatchOutputReview.CollisionCheckLimit, plan.Checked);
        Assert.Equal(2, plan.ConflictCount);
        Assert.Equal(["repeated.html", "occupied.html"], plan.Conflicts.Select(x => x.Output));
        Assert.Equal([Path.GetFullPath(existing)], Directory.GetFiles(output));
        Assert.Equal("existing", File.ReadAllText(existing));
        var language = Loc.Current;
        try
        {
            Loc.Apply("en");
            var keep = new TaskDialogButton("Keep Both");
            var skip = new TaskDialogButton("Skip Conflicts");
            var page = BatchOutputReview.Page(action, plan, keep, skip: skip);
            Assert.Contains("Output name conflicts: 2. Files checked: 256 of 257.", page.Text);
            Assert.Contains("repeated.html", page.Text);
            Assert.Contains("occupied.html", page.Text);
            Assert.Equal([keep, skip, TaskDialogButton.Cancel], page.Buttons.Cast<TaskDialogButton>());
            Assert.Same(page.Buttons[2], page.DefaultButton);
        }
        finally { Loc.Apply(language); }
    }
}
