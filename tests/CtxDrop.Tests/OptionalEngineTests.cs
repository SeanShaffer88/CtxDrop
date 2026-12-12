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
    public void Miner_offline_configuration_has_a_string_endpoint_and_literal_model_path()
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
