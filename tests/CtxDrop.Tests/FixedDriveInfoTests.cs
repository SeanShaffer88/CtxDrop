using System.Globalization;
using System.Text.Json.Nodes;
using CtxDrop.UI;

namespace CtxDrop.Tests;

[CollectionDefinition("Drive inspection", DisableParallelization = true)]
public sealed class DriveInspectionCollection { }

public sealed class HostedFixedDriveFactAttribute : FactAttribute
{
    internal static bool Approved =>
        Environment.GetEnvironmentVariable("CTXDROP_HOSTED_FIXED_DRIVE") == "1" &&
        Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" &&
        Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted" &&
        Environment.GetEnvironmentVariable("GITHUB_REPOSITORY") == "SeanShaffer88/CtxDrop";

    public HostedFixedDriveFactAttribute()
    {
        if (!Approved) Skip = "Run only on the opt-in isolated GitHub-hosted CtxDrop Windows runner.";
    }
}

[Collection("Drive inspection")]
public sealed class FixedDriveInfoTests
{
    const string Device = @"\Device\HarddiskVolume123";
    const string Volume = @"\\?\Volume{306600f8-a7e5-4988-9d45-81eeb8476ba2}\";

    sealed class Fake : FixedDriveInfo.IVolume
    {
        public string? DeviceName = Device, VolumeDevice = Device, VolumePathValue = Volume;
        public DriveType Type = DriveType.Fixed;
        public string? EndDevice = Device;
        public Action<Fake>? OnSpace;
        public readonly List<string> Calls = [];
        int _rootReads;
        public string? ResolveDosDevice(string name)
        {
            Calls.Add("map " + name);
            return name.StartsWith("Volume{", StringComparison.Ordinal) ? VolumeDevice
                : _rootReads++ == 0 ? DeviceName : EndDevice;
        }
        public DriveType TypeOf(string root) { Calls.Add("type " + root); return Type; }
        public string? VolumePath(string root) { Calls.Add("volume " + root); return VolumePathValue; }
        public string? FileSystem(string volume) { Calls.Add("fs " + volume); return "NTFS"; }
        public FixedDriveInfo.Space? GetSpace(string volume)
        {
            Calls.Add("space " + volume);
            OnSpace?.Invoke(this);
            return new(7, 8, 3);
        }
    }

    [HostedFixedDriveFact]
    public void Hosted_fixed_system_drive_matches_windows_oracle()
    {
        // Defense in depth: discovery-time skip is not the only guard.
        Assert.True(HostedFixedDriveFactAttribute.Approved);
        Assert.True(OperatingSystem.IsWindows());
        string? system = Environment.GetEnvironmentVariable("SystemDrive");
        Assert.NotNull(system);
        Assert.True(system.Length == 2 && char.IsAsciiLetter(system[0]) && system[1] == ':');
        string root = system.ToUpperInvariant() + @"\";
        var oracle = new DriveInfo(root);
        Assert.True(oracle.IsReady);
        Assert.Equal(DriveType.Fixed, oracle.DriveType);
        ulong total = checked((ulong)oracle.TotalSize);
        string fileSystem = oracle.DriveFormat;
        ulong beforeFree = checked((ulong)oracle.TotalFreeSpace);
        ulong beforeAvailable = checked((ulong)oracle.AvailableFreeSpace);

        // Only the literal runner system drive is read. No disk enumeration, settings, or files.
        var report = FixedDriveInfo.Read(root, default);
        ulong afterFree = checked((ulong)oracle.TotalFreeSpace);
        ulong afterAvailable = checked((ulong)oracle.AvailableFreeSpace);
        Assert.Equal("ctxdrop.fixed-drive-info/1", report.schema);
        Assert.Equal(system.ToUpperInvariant(), report.drive);
        Assert.Equal(fileSystem, report.file_system, ignoreCase: true);
        Assert.Equal(total, report.capacity_bytes);
        AssertSampledSpace(report.free_bytes, beforeFree, afterFree);
        AssertSampledSpace(report.available_bytes, beforeAvailable, afterAvailable);

        // Exercise the real presentation helper without instantiating or showing the Form.
        string summary = DriveInfoForm.ReadSummary(root, default);
        Assert.Contains(report.drive, summary);
        Assert.Contains(report.file_system, summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(report.capacity_bytes.ToString("N0", CultureInfo.CurrentCulture), summary);
    }

    static void AssertSampledSpace(ulong actual, ulong before, ulong after)
    {
        const ulong tolerance = 32UL * 1024 * 1024;
        ulong low = Math.Min(before, after), high = Math.Max(before, after);
        Assert.InRange(actual, low > tolerance ? low - tolerance : 0, high + tolerance);
    }

    [Fact]
    public void Desktop_offers_literal_letters_and_reads_only_the_selected_volume()
    {
        var choices = DriveInfoForm.Choices();
        Assert.Equal("ABCDEFGHIJKLMNOPQRSTUVWXYZ".Select(c => $@"{c}:\"), choices);
        var api = new Fake();
        var summary = DriveInfoForm.ReadSummary(choices[^1], default, api);
        Assert.Equal("File system on Z:  NTFS\nCapacity for user  7 bytes\nFree on volume  8 bytes\nAvailable to user  3 bytes", summary);
        Assert.Equal(["map Z:", @"type Z:\", @"volume Z:\", "map " + Volume[4..^1],
            "fs " + Volume, "space " + Volume, "map Z:", "map " + Volume[4..^1]], api.Calls);
    }

    [Theory]
    [InlineData("")]
    [InlineData(@"\\private.invalid\share")]
    [InlineData(@"C:\folder")]
    [InlineData(@"C:\;D:\")]
    public void Desktop_refuses_invalid_roots_before_metadata_calls(string root)
    {
        var api = new Fake();
        Assert.StartsWith("Cannot read this drive.", DriveInfoForm.ReadSummary(root, default, api));
        Assert.Empty(api.Calls);
    }

    [Fact]
    public void Desktop_hides_errors_and_discards_changed_mappings()
    {
        foreach (var api in new[]
        {
            new Fake { Type = DriveType.Removable },
            new Fake { DeviceName = @"\Device\Mup\private" },
            new Fake { EndDevice = null },
            new Fake { OnSpace = f => f.VolumeDevice = @"\Device\HarddiskVolume456" },
            new Fake { OnSpace = _ => throw new IOException("private") },
        })
        {
            var summary = DriveInfoForm.ReadSummary(@"C:\", default, api);
            Assert.Equal("Cannot read this drive. Choose an available local fixed drive and try again.", summary);
        }
    }

    [Fact]
    public void Desktop_cancellation_discards_the_result_and_stops_metadata_calls()
    {
        using var source = new CancellationTokenSource();
        var api = new Fake { OnSpace = _ => source.Cancel() };
        Assert.Equal("Inspection cancelled.", DriveInfoForm.ReadSummary(@"C:\", source.Token, api));
        Assert.Equal("space " + Volume, api.Calls[^1]);
        api.Calls.Clear();
        Assert.Equal("Inspection cancelled.", DriveInfoForm.ReadSummary(@"C:\", source.Token, api));
        Assert.Empty(api.Calls);
    }

    [Fact]
    public async Task Desktop_does_not_enable_multiple_drive_roots_in_the_CLI()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = await Cli.RunAsync(["drive-info", @"C:\", @"D:\", "--json"], output, error,
            () => throw new InvalidOperationException("Must not load settings"));
        Assert.Equal(Automation.ExitUsage, code);
        Assert.DoesNotContain("capacity_bytes", output.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData(@"C:")]
    [InlineData(@"C:/")]
    [InlineData(@"C:\Folder")]
    [InlineData(@"C:\.")]
    [InlineData(@"C:\\")]
    [InlineData(@"\\server\share")]
    [InlineData(@"\\?\C:\")]
    [InlineData(@"\\.\C:")]
    [InlineData(@" C:\")]
    public void Rejects_nonliteral_roots_before_any_OS_call(string path)
    {
        var api = new Fake();
        Assert.Throws<ToolException>(() => FixedDriveInfo.Read(path, default, api));
        Assert.Empty(api.Calls);
    }

    [Theory]
    [InlineData(@"\??\C:\Folder")]
    [InlineData(@"\Device\Mup\server\share")]
    [InlineData(@"\Device\LanmanRedirector\server\share")]
    [InlineData(@"\Device\CdRom0")]
    [InlineData(@"\Device\HarddiskVolumeShadowCopy1")]
    [InlineData(null)]
    public void Rejects_non_direct_DOS_mappings_without_drive_type_or_volume_reads(string? target)
    {
        var api = new Fake { DeviceName = target };
        Assert.Throws<ToolException>(() => FixedDriveInfo.Read(@"C:\", default, api));
        Assert.Equal(["map C:"], api.Calls);
    }

    [Theory]
    [InlineData(DriveType.Network)]
    [InlineData(DriveType.Removable)]
    [InlineData(DriveType.CDRom)]
    [InlineData(DriveType.Ram)]
    [InlineData(DriveType.NoRootDirectory)]
    public void Rejects_nonfixed_types_before_opening_volume(DriveType type)
    {
        var api = new Fake { Type = type };
        Assert.Throws<ToolException>(() => FixedDriveInfo.Read(@"C:\", default, api));
        Assert.Equal(["map C:", @"type C:\"], api.Calls);
    }

    [Fact]
    public void Rejects_GUID_mismatch_before_capacity_query_and_refuses_a_retargeted_end_mapping()
    {
        var wrongGuid = new Fake { VolumeDevice = @"\Device\HarddiskVolume999" };
        Assert.Throws<ToolException>(() => FixedDriveInfo.Read(@"C:\", default, wrongGuid));
        Assert.DoesNotContain(wrongGuid.Calls, s => s.StartsWith("fs ") || s.StartsWith("space "));
        var changed = new Fake { EndDevice = @"\Device\HarddiskVolume999" };
        Assert.Throws<ToolException>(() => FixedDriveInfo.Read(@"C:\", default, changed));
    }

    [Fact]
    public void Uses_only_confirmed_GUID_for_volume_calls_and_preserves_windows_quota_semantics()
    {
        var api = new Fake();
        var result = FixedDriveInfo.Read(@"z:\", default, api);
        Assert.Equal(new FixedDriveInfo.Report("ctxdrop.fixed-drive-info/1", "Z:", "NTFS", 7, 8, 3), result);
        Assert.Equal(1, api.Calls.Count(c => c.StartsWith("space")));
        Assert.Contains("space " + Volume, api.Calls);
        Assert.DoesNotContain(@"space Z:\", api.Calls);
    }

    [Fact]
    public async Task CLI_prints_safe_error_without_loading_settings_and_discovered_actions_have_no_disk_action()
    {
        using var errors = new StringWriter();
        using var stdout = new StringWriter();
        int code = await Cli.RunAsync(["drive-info", @"\\fake.invalid\share", "--json"], stdout, errors,
            () => throw new InvalidOperationException("Must not load settings"));
        Assert.NotEqual(0, code);
        Assert.DoesNotContain("fake.invalid", errors.ToString());
        Assert.DoesNotContain("fake.invalid", stdout.ToString());
        Assert.NotNull(JsonNode.Parse(stdout.ToString())!["error"]);
        Assert.True(Cli.IsCommand(["drive-info", @"C:\"]));
        Assert.DoesNotContain(Automation.ListActions([], Make.Settings())["actions"]!.AsArray(),
            a => ((string?)a!["id"] ?? "").Contains("drive-info"));
    }

    [Fact]
    public async Task Rejects_an_output_folder_before_checking_fixed_drive_metadata()
    {
        var stdout = new StringWriter();
        var errors = new StringWriter();
        int code = await Cli.RunAsync(["drive-info", @"C:\", "--out-dir", @"X:\not-used", "--json"],
            stdout, errors, () => throw new InvalidOperationException("Must not load settings"));
        Assert.Equal(Automation.ExitUsage, code);
        Assert.DoesNotContain("capacity_bytes", stdout.ToString());
    }
    [Theory]
    [InlineData("--skip-existing")]
    [InlineData("--output-manifest")]
    [InlineData("--gui")]
    [InlineData("--force")]
    public async Task Rejects_irrelevant_flags_without_reading_the_drive(string flag)
    {
        var code = await Cli.RunAsync(["drive-info", @"C:\", flag, "--json"], new StringWriter(), new StringWriter(),
            () => throw new InvalidOperationException("Must not load settings"));
        Assert.Equal(Automation.ExitUsage, code);
    }}
