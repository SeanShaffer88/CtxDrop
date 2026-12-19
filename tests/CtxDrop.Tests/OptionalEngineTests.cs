using System.Net;
using System.Text.Json;

namespace CtxDrop.Tests;

public class OptionalEngineTests
{
    sealed class Reply(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public int Calls;
        public string? RequestBody;
        public Uri? Target;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++; Target = request.RequestUri; RequestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            var response = new HttpResponseMessage(status) { Content = new StringContent(body) };
            if (status == HttpStatusCode.Redirect) response.Headers.Location = new Uri("https://example.invalid/escape");
            return response;
        }
    }

    [Theory]
    [InlineData("http://example.com:1224")]
    [InlineData("http://localhost:1224")]
    [InlineData("http://127.0.0.1:1224/path")]
    [InlineData("http://user@127.0.0.1:1224")]
    [InlineData("file:///tmp/ocr")]
    public void Umi_endpoint_rejects_external_DNS_credentials_and_paths(string address) => Assert.Throws<ArgumentException>(() => LocalUmiClient.Endpoint(address));

    [Fact]
    public async Task Umi_requests_only_loopback_and_uses_bounded_plain_text_protocol()
    {
        using var dir = new TestDir(); var image = dir.File("image.png", new byte[] { 1, 2, 3 });
        var server = new Reply(HttpStatusCode.OK, "{\"code\":100,\"data\":\"Local text\"}");
        Assert.Equal("Local text", await LocalUmiClient.ReadAsync("http://127.0.0.1:1224", image, CancellationToken.None, server));
        Assert.Equal("http://127.0.0.1:1224/api/ocr", server.Target!.AbsoluteUri);
        using var body = JsonDocument.Parse(server.RequestBody!);
        Assert.Equal("AQID", body.RootElement.GetProperty("base64").GetString());
        Assert.Equal("text", body.RootElement.GetProperty("options").GetProperty("data.format").GetString());
        Assert.Equal(960, body.RootElement.GetProperty("options").GetProperty("ocr.limit_side_len").GetInt32());
        var redirect = new Reply(HttpStatusCode.Redirect, "");
        await Assert.ThrowsAsync<ToolException>(() => LocalUmiClient.ReadAsync("http://127.0.0.1:1224", image, CancellationToken.None, redirect));
        Assert.Equal(1, redirect.Calls);
        var external = new Reply(HttpStatusCode.OK, "{}");
        await Assert.ThrowsAsync<ArgumentException>(() => LocalUmiClient.ReadAsync("http://example.invalid", image, CancellationToken.None, external));
        Assert.Equal(0, external.Calls);
    }

    [Fact]
    public async Task Umi_no_text_and_oversized_replies_have_explicit_outcomes()
    {
        using var dir = new TestDir(); var image = dir.File("image.png", new byte[] { 1 });
        Assert.Equal("", await LocalUmiClient.ReadAsync("http://[::1]:1224", image, CancellationToken.None, new Reply(HttpStatusCode.OK, "{\"code\":101}")));
        await Assert.ThrowsAsync<ToolException>(() => LocalUmiClient.ReadAsync("http://127.0.0.1:1224", image, CancellationToken.None,
            new Reply(HttpStatusCode.OK, new string('x', 4 * 1024 * 1024 + 1))));
        foreach (string invalid in new[] { "[]", "{\"code\":\"100\"}", "{\"code\":100,\"data\":[]}" })
            await Assert.ThrowsAsync<ToolException>(() => LocalUmiClient.ReadAsync("http://127.0.0.1:1224", image, CancellationToken.None, new Reply(HttpStatusCode.OK, invalid)));
    }

    [Fact]
    public void Discovery_does_not_download_or_start_engines_and_subtitle_plan_matches_format()
    {
        Assert.All(OptionalEngineCatalog.All, engine => { Assert.Null(engine.DownloadUrl); Assert.Null(engine.Sha256); });
        var settings = new Settings { DependencyPaths = new() { ["umi-ocr"] = "http://127.0.0.1:1224" } };
        Assert.Equal("http://127.0.0.1:1224", new CapabilityRegistry(settings).PathFor(Capability.UmiOcr));
        var action = ActionRegistry.Create(settings).Single(a => a.Id == "media.speech.subtitles");
        var input = new InputItem { Path = Path.GetFullPath("clip.wav"), BaseDir = Path.GetFullPath("."), Size = 1, Kind = FileKind.Audio };
        Assert.Equal(".vtt", action.PlannedOutput!(input, new Dictionary<string, string> { ["subtitle_format"] = "vtt" })!.Value.Ext);
        Assert.Equal(".srt", action.PlannedOutput(input, new Dictionary<string, string>())!.Value.Ext);
    }

    [Fact]
    public void Speech_transcript_has_a_separate_bounded_audio_video_route()
    {
        var action = ActionRegistry.Create(new Settings()).Single(a => a.Id == LocalWhisper.TranscriptActionId);
        InputItem Item(string name, FileKind kind, bool cloud = false, long size = 20, string? root = null) =>
            new() { Path = Path.GetFullPath(name), BaseDir = Path.GetFullPath("."), Size = size, Kind = kind, CloudOnly = cloud, Root = root };
        var audio = Item("clip.wav", FileKind.Audio);
        var video = Item("clip.mp4", FileKind.Video);
        Assert.Equal(Capability.Whisper, action.RequiredCapability);
        Assert.True(action.NeedsFfmpeg(audio));
        var catalog = ActionCatalog.Describe(action);
        Assert.Equal(Capability.Whisper, catalog.Requires);
        Assert.Contains(".mp4", catalog.InputExtensions);
        Assert.DoesNotContain(".m4b", catalog.InputExtensions);
        Assert.Equal(OperatingSystem.IsWindows(), action.Accepts(audio));
        Assert.Equal(OperatingSystem.IsWindows(), action.Accepts(video));
        Assert.False(action.Accepts(Item("clip.wav", FileKind.Audio, cloud: true)));
        Assert.False(action.Accepts(Item("clip.wav", FileKind.Audio, size: 268435457)));
        Assert.False(action.Accepts(Item("clip.wav", FileKind.Audio, root: "folder")));
        Assert.False(action.Accepts(Item("playlist.m3u8", FileKind.Audio)));
        Assert.False(action.Accepts(Item("note.txt", FileKind.Text)));
        Assert.Equal(new[] { "model", "language" }, action.Params.Select(p => p.Key));
        Assert.Equal(".txt", action.PlannedOutput!(audio, new Dictionary<string, string>())!.Value.Ext);
        Assert.Equal("mov", LocalWhisper.TranscriptDemuxer(".m4a"));
        Assert.Null(LocalWhisper.TranscriptDemuxer(".ffconcat"));
    }

    [Fact]
    public void Speech_transcript_menu_requires_both_installed_tools_without_running_them()
    {
        if (!OperatingSystem.IsWindows()) return;
        var action = ActionRegistry.Create(new Settings()).Single(a => a.Id == LocalWhisper.TranscriptActionId);
        var media = new InputItem { Path = Path.GetFullPath("clip.mp4"), BaseDir = Path.GetFullPath("."), Size = 10, Kind = FileKind.Video };
        var installed = Enum.GetValues<Capability>().ToDictionary(c => c, _ => (string?)null);
        var bothMissing = ActionMenuTree.UnavailableReasons([action], [media], new CapabilityRegistry(installed, []));
        Assert.Contains("FFmpeg", bothMissing[action.Id]);
        Assert.Contains("Whisper", bothMissing[action.Id]);
        installed[Capability.Ffmpeg] = Path.GetFullPath("ffmpeg.exe");
        Assert.Contains("Whisper", ActionMenuTree.UnavailableReasons([action], [media], new CapabilityRegistry(installed, []))[action.Id]);
        installed[Capability.Whisper] = Path.GetFullPath("whisper-cli.exe");
        Assert.Empty(ActionMenuTree.UnavailableReasons([action], [media], new CapabilityRegistry(installed, [])));
    }

    [Fact]    public async Task Speech_plain_text_checks_utf8_and_never_replaces_an_existing_file()
    {
        using var directory = new TestDir();
        var text = directory.File("result.txt", new byte[] { 0xef, 0xbb, 0xbf, 0x43, 0x61, 0x66, 0xc3, 0xa9, 0x0a });
        var destination = Path.Combine(directory.Path, "fixed.txt");
        await LocalWhisper.SavePlainTextAsync(text, destination, CancellationToken.None);
        Assert.Equal(new byte[] { 0x43, 0x61, 0x66, 0xc3, 0xa9, 0x0a }, await File.ReadAllBytesAsync(destination));
        await Assert.ThrowsAsync<IOException>(() => LocalWhisper.SavePlainTextAsync(text, destination, CancellationToken.None));
        Assert.Equal(new byte[] { 0x43, 0x61, 0x66, 0xc3, 0xa9, 0x0a }, await File.ReadAllBytesAsync(destination));
    }

    [Fact]
    public async Task Speech_plain_text_refuses_blank_binary_and_canceled_output_without_creating_a_file()
    {
        using var directory = new TestDir();
        var destination = Path.Combine(directory.Path, "absent.txt");
        byte[][] invalid = [[], [32, 10], [0xc0, 0x80], [65, 0, 66]];
        for (int i = 0; i < invalid.Length; i++)
        {
            var text = directory.File($"invalid-{i}.txt", invalid[i]);
            await Assert.ThrowsAsync<ToolException>(() => LocalWhisper.SavePlainTextAsync(text, destination, CancellationToken.None));
            Assert.False(File.Exists(destination));
        }
        var valid = directory.File("valid.txt", new byte[] { 65, 10 });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            LocalWhisper.SavePlainTextAsync(valid, destination, new CancellationToken(true)));
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public void Speech_input_preflight_reports_no_folder_expansion_or_network_lookup()
    {
        using var directory = new TestDir();
        var audio = directory.File("local.wav", new byte[] { 1 });
        var (items, _, truncated) = LocalWhisper.PrepareTranscriptInputs(
            [audio, directory.Path, @"\\unreachable.invalid\media\clip.wav"], CancellationToken.None);
        Assert.Equal(3, items.Count);
        Assert.False(truncated);
        Assert.Equal(OperatingSystem.IsWindows(), items[0].Readable);
        Assert.False(items[1].Readable);
        Assert.False(items[2].Readable);
    }

    [Fact]    public void Miner_offline_configuration_has_a_string_endpoint_and_literal_model_path()
    {
        const string models = "C:/local models/with-é-and-'quote";
        var yaml = new YamlDotNet.RepresentationModel.YamlStream();
        yaml.Load(new StringReader(Handlers.MinerConfiguration(models)));
        var root = (YamlDotNet.RepresentationModel.YamlMappingNode)yaml.Documents[0].RootNode;
        var model = (YamlDotNet.RepresentationModel.YamlMappingNode)root.Children[new YamlDotNet.RepresentationModel.YamlScalarNode("model")];
        Assert.Equal(models, ((YamlDotNet.RepresentationModel.YamlScalarNode)model.Children[new YamlDotNet.RepresentationModel.YamlScalarNode("base_dir")]).Value);
        var vlm = (YamlDotNet.RepresentationModel.YamlMappingNode)model.Children[new YamlDotNet.RepresentationModel.YamlScalarNode("vlm")];
        Assert.Equal("", ((YamlDotNet.RepresentationModel.YamlScalarNode)vlm.Children[new YamlDotNet.RepresentationModel.YamlScalarNode("server_url")]).Value);
        Assert.Equal("local", ((YamlDotNet.RepresentationModel.YamlScalarNode)model.Children[new YamlDotNet.RepresentationModel.YamlScalarNode("source")]).Value);
        Assert.True(Handlers.MinerBootstrap.IndexOf("disable_telemetry_events()", StringComparison.Ordinal) < Handlers.MinerBootstrap.IndexOf("from mineru", StringComparison.Ordinal));
        using var directory = new TestDir();
        Assert.Throws<ToolException>(() => Handlers.MinerPython(Path.Combine(directory.Path, "mineru-kit.exe")));
    }

    [Fact]
    public void Upscaler_rejects_long_native_utf8_paths_and_incompatible_fixed_scale()
    {
        Assert.Equal("realesr-animevideov3-x2", Handlers.ValidateUpscaleModelPath("models", "realesr-animevideov3", 2));
        Assert.Equal("realesrgan-x4plus", Handlers.ValidateUpscaleModelPath("models", "realesrgan-x4plus", 4));
        Assert.Throws<ToolException>(() => Handlers.ValidateUpscaleModelPath("models", "realesrgan-x4plus", 2));
        Assert.Throws<ToolException>(() => Handlers.ValidateUpscaleModelPath(new string('界', 100), "realesrgan-x4plus", 4));
    }

    [Fact]
    public async Task Engine_output_monitor_cancels_when_a_sparse_file_exceeds_budget()
    {
        using var directory = new TestDir();
        using var guard = new Handlers.EngineOutputGuard(directory.Path, CancellationToken.None);
        await using (var file = new FileStream(Path.Combine(directory.Path, "oversized.bin"), FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite))
        { file.SetLength(512L * 1024 * 1024 + 1); await file.FlushAsync(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Delay(TimeSpan.FromSeconds(5), guard.Token));
        Assert.NotNull(guard.Failure);
    }

    [Fact]
    public async Task Process_environment_overrides_are_explicit_and_do_not_mutate_parent()
    {
        var text = new System.Text.StringBuilder();
        const string key = "CTXDROP_TEST_CHILD_VALUE";
        string? before = Environment.GetEnvironmentVariable(key);
        var result = await ProcessRunner.RunAsync(Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
            ["/d", "/c", "echo %CTXDROP_TEST_CHILD_VALUE%"], line => text.AppendLine(line), null, null, CancellationToken.None,
            workingDir: null, limits: new(TimeSpan.FromSeconds(30)), environment: new Dictionary<string, string?> { [key] = "isolated" });
        Assert.Equal(0, result.ExitCode); Assert.Equal("isolated", text.ToString().Trim());
        Assert.Equal(before, Environment.GetEnvironmentVariable(key));
    }
}
