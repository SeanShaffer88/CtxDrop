using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

public sealed class OutputManifestTests
{
    static Settings Isolated(TestDir d) =>
        new() { LoadFailed = true, BackupDirectory = Path.Combine(d.Path, "owned-backups"), MaxParallelJobs = 1 };

    static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    static JsonObject Manifest(JsonNode result) => result["output_manifest"]!.AsObject();

    [Fact]
    public async Task Cli_json_opt_in_attests_the_actual_keep_both_output_and_not_the_existing_file()
    {
        using var d = new TestDir();
        var source = d.File("report.txt", "literal < and & text");
        var sentinel = d.File("report.html", "existing");
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        int code = await Cli.RunAsync(["run", "text.txt.html", "--json", "--output-manifest", source],
            stdout, stderr, () => (Isolated(d), null));
        Assert.Equal(0, code);
        var response = JsonNode.Parse(stdout.ToString())!.AsObject();
        var output = Path.Combine(d.Path, "report_2.html");
        Assert.Equal(output, Assert.Single(response["outputs"]!.AsArray())!.GetValue<string>());
        var manifest = Manifest(response);
        Assert.Equal("ctxdrop.output-manifest/1", manifest["schema"]!.GetValue<string>());
        Assert.Equal("sha256", manifest["algorithm"]!.GetValue<string>());
        var entry = Assert.Single(manifest["entries"]!.AsArray())!;
        Assert.Equal("measured", entry["status"]!.GetValue<string>());
        Assert.Equal(0, entry["result_index"]!.GetValue<int>());
        Assert.Equal(0, entry["output_index"]!.GetValue<int>());
        Assert.Equal(Hash(output), entry["sha256"]!.GetValue<string>());
        Assert.NotEqual(Hash(sentinel), entry["sha256"]!.GetValue<string>());
        Assert.Equal(new FileInfo(output).Length, entry["bytes"]!.GetValue<long>());
        Assert.DoesNotContain(d.Path, manifest.ToJsonString());
        Assert.Equal("existing", File.ReadAllText(sentinel));
        Assert.Equal("literal < and & text", File.ReadAllText(source));
        Assert.Equal(3, Directory.GetFiles(d.Path).Length);

        stdout.GetStringBuilder().Clear();
        Assert.Equal(0, await Cli.RunAsync(["run", "text.txt.html", "--json", source],
            stdout, stderr, () => (Isolated(d), null)));
        Assert.Null(JsonNode.Parse(stdout.ToString())!["output_manifest"]);
    }

    [Theory]
    [InlineData("run", false)]
    [InlineData("plan", true)]
    public async Task Cli_rejects_use_outside_the_explicit_json_run(string command, bool json)
    {
        using var d = new TestDir();
        var source = d.File("report.txt", "literal text");
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var args = new List<string> { command, "text.txt.html", "--output-manifest", source };
        if (json) args.Add("--json");
        Assert.Equal(Automation.ExitUsage, await Cli.RunAsync(args, stdout, stderr, () => (Isolated(d), null)));
        Assert.Contains("available only with run --json", stderr.ToString());
        Assert.Equal([source], Directory.GetFiles(d.Path));
    }

    [Fact]
    public async Task Mcp_boolean_opt_in_and_validation()
    {
        using var d = new TestDir();
        var source = d.File("report.txt", "literal text");
        async Task<JsonObject> Run(JsonNode option)
        {
            JsonObject args = new()
            {
                ["name"] = "ctxdrop_run_action",
                ["arguments"] = new JsonObject
                {
                    ["action"] = "text.txt.html",
                    ["paths"] = new JsonArray(JsonValue.Create(source)),
                    ["include_output_manifest"] = option,
                },
            };
            return await McpServer.HandleAsync("tools/call", args, Isolated(d), CancellationToken.None);
        }

        var invalid = await Run(JsonValue.Create("true")!);
        Assert.True(invalid["isError"]!.GetValue<bool>());
        Assert.Equal([source], Directory.GetFiles(d.Path));
        var noManifest = await Run(JsonValue.Create(false)!);
        Assert.Null(noManifest["structuredContent"]!["output_manifest"]);
        var generated = await Run(JsonValue.Create(true)!);
        var data = generated["structuredContent"]!;
        var actual = Assert.Single(data["outputs"]!.AsArray())!.GetValue<string>();
        Assert.Equal(Hash(actual), Assert.Single(Manifest(data)["entries"]!.AsArray())!["sha256"]!.GetValue<string>());
    }

    [Fact]
    public async Task Failed_commit_never_leaks_a_digest_and_the_next_attempt_measures_its_own_output()
    {
        using var d = new TestDir();
        var source = Make.Item(d.File("proof.txt", "unchanged"), d.Path);
        var settings = Isolated(d);
        bool collide = true;
        var action = new DropAction
        {
            Id = "test.output-manifest",
            Title = "Synthetic output manifest fixture",
            Section = Sections.File,
            Run = (context, _) =>
            {
                var target = context.NewOutput(".out", "_copy");
                File.WriteAllText(target.TempPath, collide ? "uncommitted bytes" : "committed retry bytes");
                if (collide) File.WriteAllText(target.FinalPath, "independent file");
                return Task.CompletedTask;
            },
        };
        async Task<(JobResult Result, List<OutputManifest.Evidence>? Evidence)> Execute()
        {
            var evidence = new List<OutputManifest.Evidence>();
            var result = await new JobRunner(1).RunAsync(action, [source], Make.NoParams, settings, new Tools(null),
                new Recorder(), CancellationToken.None, batchProgress: null, runId: null,
                allowOutputFallback: false, outputEvidence: evidence);
            return (result, evidence);
        }

        var failed = await Execute();
        Assert.Equal(JobStatus.Failed, failed.Result.Status);
        Assert.Empty(failed.Evidence!);
        Assert.Empty(OutputManifest.Build([failed])["entries"]!.AsArray());
        Assert.Equal("independent file", File.ReadAllText(Path.Combine(d.Path, "proof.out")));
        Assert.Empty(Directory.GetFiles(d.Path, "*.partial*"));

        collide = false;
        var retried = await Execute();
        Assert.Equal(JobStatus.Done, retried.Result.Status);
        var retryPath = Assert.Single(retried.Result.Outputs);
        Assert.Equal(Path.Combine(d.Path, "proof_2.out"), retryPath);
        var entry = Assert.Single(OutputManifest.Build([failed, retried])["entries"]!.AsArray())!;
        Assert.Equal(1, entry["result_index"]!.GetValue<int>());
        Assert.Equal(Hash(retryPath), entry["sha256"]!.GetValue<string>());
        Assert.Equal("independent file", File.ReadAllText(Path.Combine(d.Path, "proof.out")));
        Assert.Equal("unchanged", File.ReadAllText(source.Path));
    }

    [Fact]
    public void Folder_and_missing_file_evidence_are_not_fabricated()
    {
        const string file = "private-source-path";
        var done = new JobResult(JobStatus.Done, [file, "private-output-folder"], null, null);
        List<OutputManifest.Evidence> evidence =
        [
            new(file, false, null, null),
            new("private-output-folder", true, null, null),
        ];
        var manifest = OutputManifest.Build([(JobResult.Canceled, evidence), (done, evidence)]);
        var entries = manifest["entries"]!.AsArray();
        Assert.Equal(["unavailable", "folder_not_hashed"], entries.Select(x => x!["status"]!.GetValue<string>()));
        Assert.All(entries, item => { Assert.Null(item!["sha256"]); Assert.Null(item["bytes"]); });
        Assert.DoesNotContain("private", manifest.ToJsonString());
    }
}
