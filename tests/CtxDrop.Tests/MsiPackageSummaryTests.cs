using System.Diagnostics;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

public sealed class MsiPackageSummaryTests
{
    const string Product = "{B2D12343-5EB5-4DE3-917C-7E733FC3B442}";
    const string Upgrade = "{3A523042-A3BE-486C-9E54-A73ACB49178C}";
    const string Hidden = "Synthetic secret-like property https://invalid.invalid/private";

    [Fact]
    public async Task Reads_minimal_properties_without_installing_and_keeps_existing_outputs()
    {
        using var d = new TestDir();
        var path = MakeMsi(d, "owned.msi");
        var original = await File.ReadAllBytesAsync(path);
        var prior = d.File("owned_msi-summary.json", "keep the existing report");
        var report = MsiPackageSummary.Read(path, default);
        Assert.Equal(Product, report.ProductCode);
        Assert.Equal(Upgrade, report.UpgradeCode);
        Assert.Equal("1.2.3", report.ProductVersion);
        Assert.Equal((ushort)1033, report.ProductLanguage);
        var status = await Automation.RunAsync(new(MsiPackageSummary.ActionId, [path], Make.NoParams, null),
            Make.Settings(), null, default);
        Assert.True((bool?)status["ok"], status.ToJsonString());
        var output = Assert.Single(status["outputs"]!.AsArray())!.GetValue<string>();
        Assert.NotEqual(prior, output);
        var serialized = await File.ReadAllTextAsync(output);
        Assert.DoesNotContain(Hidden, serialized);
        Assert.DoesNotContain(d.Path, serialized);
        var json = JsonNode.Parse(serialized)!.AsObject();
        Assert.Equal(["schema", "product_code", "product_version", "upgrade_code", "product_language"], json.Select(p => p.Key));
        Assert.Equal(original, await File.ReadAllBytesAsync(path));
        Assert.Equal("keep the existing report", await File.ReadAllTextAsync(prior));
    }

    [Fact]
    public void Rejects_patch_and_transform_types_even_with_msi_extension_and_malformed_storage()
    {
        using var d = new TestDir();
        var proper = MakeMsi(d, "correct.msi");
        var original = File.ReadAllBytes(proper);
        int root = checked((int)(BinaryPrimitives.ReadUInt32LittleEndian(original.AsSpan(48)) + 1) *
            (1 << BinaryPrimitives.ReadUInt16LittleEndian(original.AsSpan(30))));
        foreach (var (name, clsid) in new[] { ("patch.msi", "000C1086"), ("transform.msi", "000C1082") })
        {
            var bytes = original.ToArray();
            new Guid(clsid + "-0000-0000-C000-000000000046").ToByteArray().CopyTo(bytes, root + 80);
            var fake = d.File(name, bytes);
            Assert.False(MsiPackageSummary.TryProbe(fake, out _));
            Assert.Throws<ToolException>(() => MsiPackageSummary.Read(fake, default));
        }
        Assert.Throws<ToolException>(() => MsiPackageSummary.Read(d.File("truncated.msi", original[..512]), default));
        Assert.False(MsiPackageSummary.TryProbe(d.File("not-msi.msi", "a file named msi"), out _));
        Assert.False(MsiPackageSummary.TryProbe(d.File("patch.msp", original), out _));
    }

    [Fact]
    public void Rejects_unc_paths_and_cancellation_without_opening_packages()
    {
        var inputs = MsiPackageSummary.PrepareInputs([@"\\example.invalid\share\file.msi"], default).Item1;
        Assert.False(Assert.Single(inputs).HasMsiHeader);
        Assert.Throws<ToolException>(() => MsiPackageSummary.RequireOutput(@"\\example.invalid\share\output"));
        Assert.Throws<OperationCanceledException>(() => MsiPackageSummary.Read("unused.msi", new(true)));
        Assert.Throws<ToolException>(() =>
            MsiPackageSummary.PrepareInputs(Enumerable.Repeat("unused.msi", 33).ToArray(), default));
    }

    [Fact]
    public void Refuses_a_package_through_a_junction()
    {
        using var d = new TestDir();
        var package = MakeMsi(d, @"owned\one.msi");
        var alias = Path.Combine(d.Path, "redirect");
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe",
            ["/c", "mklink", "/J", alias, Path.GetDirectoryName(package)!])
            { UseShellExecute = false, CreateNoWindow = true })!)
        {
            Assert.True(p.WaitForExit(10_000));
            Assert.Equal(0, p.ExitCode);
        }
        try
        {
            var linkedPath = Path.Combine(alias, "one.msi");
            Assert.False(MsiPackageSummary.TryProbe(linkedPath, out _));
            Assert.Throws<ToolException>(() => MsiPackageSummary.Read(linkedPath, default));
            Assert.Throws<ToolException>(() => MsiPackageSummary.RequireOutput(alias));
        }
        finally { Directory.Delete(alias); }
    }

    [Fact]
    public void Disallows_unbounded_or_free_form_product_properties()
    {
        using var d = new TestDir();
        Assert.Throws<ToolException>(() => MsiPackageSummary.Read(MakeMsi(d, "invalid.msi", "1.2.65536"), default));
        Assert.Throws<ToolException>(() => MsiPackageSummary.Read(MakeMsi(d, "oversized.msi", new string('1', 70)), default));
    }

    [Fact]
    public void Menu_and_cli_discovery_agree_on_validity_and_extension()
    {
        using var d = new TestDir();
        var file = MakeMsi(d, "owned.msi");
        var invalid = d.File("invalid.msi", "not an installer");
        var others = d.File("text.txt", "not an installer");
        var items = new[] { file, invalid, others }.Select(p => Make.Item(p, d.Path)).ToArray();
        var action = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == MsiPackageSummary.ActionId);
        Assert.Equal(file, Assert.Single(action.Targets(items)).Path);
        Assert.Equal(file, Assert.Single(MenuContentEvidence.Targets(action, items, MenuContentEvidence.Inspect(items))).Path);
        Assert.Contains(Automation.ListActions([file], Make.Settings())["actions"]!.AsArray(),
            a => (string?)a!["id"] == MsiPackageSummary.ActionId);
        Assert.DoesNotContain(Automation.ListActions([invalid], Make.Settings())["actions"]!.AsArray(),
            a => (string?)a!["id"] == MsiPackageSummary.ActionId);
    }

    // Minimal generated database. There is no install sequence, script, payload or executable.
    static string MakeMsi(TestDir d, string name, string version = "1.2.3")
    {
        var path = Path.Combine(d.Path, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Assert.Equal(0u, Open(path, 3, out uint db)); // MSIDBOPEN_CREATE; test fixture only
        try
        {
            void Sql(string cmd)
            {
                Assert.Equal(0u, OpenView(db, cmd, out uint view));
                try { Assert.Equal(0u, Execute(view, 0)); }
                finally { Close(view); }
            }
            Sql("CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` CHAR(0) PRIMARY KEY `Property`)");
            foreach (var (key, value) in new[] { ("ProductCode", Product), ("ProductVersion", version),
                         ("ProductLanguage", "1033"), ("UpgradeCode", Upgrade), ("ProductName", Hidden),
                         ("UnexpectedProperty", "Do not present unknown property values") })
                Sql($"INSERT INTO `Property` (`Property`, `Value`) VALUES ('{key}', '{value}')");
            Assert.Equal(0u, Commit(db));
        }
        finally { Close(db); }
        return path;
    }

    [DllImport("msi.dll", EntryPoint = "MsiOpenDatabaseW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint Open(string path, nint mode, out uint database);
    [DllImport("msi.dll", EntryPoint = "MsiDatabaseOpenViewW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint OpenView(uint database, string query, out uint view);
    [DllImport("msi.dll", EntryPoint = "MsiViewExecute", ExactSpelling = true)]
    static extern uint Execute(uint view, uint record);
    [DllImport("msi.dll", EntryPoint = "MsiDatabaseCommit", ExactSpelling = true)]
    static extern uint Commit(uint database);
    [DllImport("msi.dll", EntryPoint = "MsiCloseHandle", ExactSpelling = true)]
    static extern uint Close(uint handle);
}
