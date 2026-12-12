using System.Net;
using System.Text;
using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

public class UpdateCheckTests
{
    static readonly Version Current = new(0, 20, 2);

    sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public readonly List<HttpRequestMessage> Requests = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return respond(request, ct);
        }
    }

    static FakeHandler Answer(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new((_, _) => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") }));

    static string Release(string tag, string? url = null, string body = "", bool prerelease = false) =>
        $$"""{"tag_name":"{{tag}}","html_url":"{{url ?? "https://github.com/SeanShaffer88/CtxDrop/releases/tag/" + tag}}","body":{{System.Text.Json.JsonSerializer.Serialize(body)}},"draft":false,"prerelease":{{(prerelease ? "true" : "false")}}}""";

    [Fact]
    public async Task Offers_a_newer_release_with_its_page_and_notes()
    {
        var handler = Answer(Release("v0.21.0", body: "## What's new\r\n- **Faster zips**: the details stay on the page\r\n* `Check for updates` in **Settings**\r\n\r\n### Download\r\n**Installer**: …\r\n### SHA-256\r\n```\r\nabc  x.exe\r\n```"));
        var r = await UpdateCheck.CheckAsync(Current, CancellationToken.None, handler);

        Assert.Equal(UpdateStatus.Available, r.Status);
        Assert.Equal(new Version(0, 21, 0), r.Latest);
        Assert.Equal("https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.21.0", r.Url);
        Assert.Equal("What's new\n• Faster zips\n• Check for updates in Settings", r.Notes);
    }

    [Theory]
    [InlineData("v0.20.2")]
    [InlineData("0.20.2")]
    [InlineData("v0.19.9")]   // a development build ahead of the last release
    [InlineData("v0.20")]
    public async Task Same_or_older_release_is_up_to_date(string tag)
    {
        var r = await UpdateCheck.CheckAsync(Current, CancellationToken.None, Answer(Release(tag)));
        Assert.Equal(UpdateStatus.UpToDate, r.Status);
        Assert.Null(r.Url);
    }

    [Fact]
    public async Task Sends_one_plain_GET_to_the_fixed_address_and_nothing_about_the_person()
    {
        var handler = Answer(Release("v0.20.2"));
        await UpdateCheck.CheckAsync(new Version(0, 20, 2, 0), CancellationToken.None, handler);

        var req = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, req.Method);
        Assert.Equal(UpdateCheck.LatestApi, req.RequestUri!.ToString());
        Assert.Null(req.Content);
        Assert.Equal("CtxDrop/0.20.2", req.Headers.UserAgent.ToString());
        Assert.Equal(["User-Agent", "Accept"], req.Headers.Select(h => h.Key));
    }

    [Fact]
    public void A_page_outside_this_projects_releases_is_never_offered()
    {
        foreach (var url in new[] { "https://evil.example/CtxDrop.exe", "http://github.com/SeanShaffer88/CtxDrop/releases/tag/v9.0.0",
                     "https://github.com/SeanShaffer88/CtxDropX/releases/tag/v9.0.0", "https://github.com/SeanShaffer88/CtxDrop/releases/x y" })
        {
            var r = UpdateCheck.Interpret(Release("v9.0.0", url), Current);
            Assert.Equal(UpdateStatus.Available, r.Status);
            Assert.Equal(UpdateCheck.ReleasesPage, r.Url);
        }
    }

    [Fact]
    public void Prereleases_and_drafts_are_not_offered()
    {
        Assert.Equal(UpdateStatus.UpToDate, UpdateCheck.Interpret(Release("v9.0.0", prerelease: true), Current).Status);
        Assert.Equal(UpdateStatus.UpToDate, UpdateCheck.Interpret("""{"tag_name":"v9.0.0","draft":true}""", Current).Status);
    }

    [Theory]
    [InlineData("v1.2.3-beta.1+abc", "1.2.3")]
    [InlineData("V2.0", "2.0.0")]
    [InlineData(" 3.4.5 ", "3.4.5")]
    [InlineData("latest", null)]
    [InlineData("v1", null)]
    [InlineData("1.2.3.4", null)]
    [InlineData("", null)]
    public void Reads_release_tags(string tag, string? expected) =>
        Assert.Equal(expected, UpdateCheck.ParseTag(tag)?.ToString());

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"tag_name":"nightly"}""")]
    [InlineData("""{"tag_name":5}""")]
    public void Unreadable_answers_are_reported_not_thrown(string json) =>
        Assert.Equal(UpdateStatus.BadResponse, UpdateCheck.Interpret(json, Current).Status);

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]   // GitHub's rate limit
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Error_codes_are_reported_with_the_code(HttpStatusCode code)
    {
        var r = await UpdateCheck.CheckAsync(Current, CancellationToken.None, Answer("{}", code));
        Assert.Equal(UpdateStatus.HttpError, r.Status);
        Assert.Equal((int)code, r.HttpCode);
    }

    [Fact]
    public async Task No_connection_is_reported_as_offline()
    {
        var handler = new FakeHandler((_, _) => throw new HttpRequestException("No such host is known."));
        Assert.Equal(UpdateStatus.Offline, (await UpdateCheck.CheckAsync(Current, CancellationToken.None, handler)).Status);
    }

    [Fact]
    public async Task An_oversized_answer_is_refused()
    {
        var big = Release("v9.0.0", body: new string('x', 1_100_000));
        Assert.Equal(UpdateStatus.BadResponse, (await UpdateCheck.CheckAsync(Current, CancellationToken.None, Answer(big))).Status);
    }

    [Fact]
    public async Task The_callers_cancel_still_cancels()
    {
        using var cts = new CancellationTokenSource();
        var handler = new FakeHandler(async (_, ct) => { await cts.CancelAsync(); ct.ThrowIfCancellationRequested(); return new HttpResponseMessage(); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => UpdateCheck.CheckAsync(Current, cts.Token, handler));
    }

    [Fact]
    public void Long_notes_are_cut_short()
    {
        var notes = UpdateCheck.Notes(string.Join("\n", Enumerable.Range(1, 40).Select(i => $"- item {i}")))!;
        Assert.Equal(13, notes.Split('\n').Length);
        Assert.EndsWith("…", notes);
        Assert.True(UpdateCheck.Notes(new string('a', 5000))!.Length <= 701);
        Assert.Null(UpdateCheck.Notes("  \n "));
        Assert.Null(UpdateCheck.Notes("```\n\n```"));
        // CtxDrop's own release layout: bullets first, then "### Download" and checksums, which stay out.
        Assert.Equal("• The Settings window opens at once\n• Themed lists have no white border",
            UpdateCheck.Notes("- **The Settings window opens at once**: the FFmpeg check no longer runs.\n- **Themed lists have no white border**: edge.\n\n### Download\n\n**Installer** (`x.exe`): installs."));
    }

    [Fact]
    public void Only_the_ffmpeg_setup_and_the_update_check_touch_the_network()
    {
        var src = Path.Combine(FindRepo(), "src");
        var users = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => File.ReadAllText(f) is var t && (t.Contains("new HttpClient") || t.Contains("WebRequest") || t.Contains("new Socket(") || t.Contains("TcpClient")))
            .Select(Path.GetFileName).Order().ToList();
        Assert.Equal(["FfmpegInstaller.cs", "LocalUmiClient.cs", "UpdateCheck.cs"], users);

        // The check runs from the Settings button only: no timer, no start-up call.
        var callers = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith("UpdateCheck.cs") && File.ReadAllText(f).Contains("UpdateCheck.CheckAsync"))
            .Select(Path.GetFileName).ToList();
        Assert.Equal(["SettingsForm.cs"], callers);
    }

    static string FindRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CtxDrop.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
