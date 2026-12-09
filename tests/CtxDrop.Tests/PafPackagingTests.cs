using System.Security.Cryptography;
using System.Text.Json;

namespace CtxDrop.Tests;

/// <summary>
/// The PortableApps portable: the checked-in tree source carries the PAL configuration and the
/// Data-preservation rule, the banner is a real 328×628 installer banner, the pins parse, the
/// release pipeline ships the .paf.exe (and no portable zip/7z), and the app resolves a package
/// layout to its Data folder. What only the PortableApps compilers on Windows can prove — the
/// built .paf.exe itself — is covered by the read-back check the shared DevTools build
/// runs on it (check-package.py --check-built, fetched at the pin in portableapps.json).
/// </summary>
public class PafPackagingTests
{
    static string Root
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CtxDrop.slnx"))) dir = dir.Parent;
            return dir!.FullName;
        }
    }

    static string Paf(params string[] parts) => Path.Combine([Root, "packaging", "paf", .. parts]);
    static string Read(string path) => File.ReadAllText(path);

    [Fact]
    public void The_tree_source_carries_the_portableapps_format_files()
    {
        Assert.True(File.Exists(Paf("App", "AppInfo", "appinfo.ini")));
        Assert.True(File.Exists(Paf("App", "AppInfo", "installer.ini")));
        Assert.True(File.Exists(Paf("App", "AppInfo", "Launcher", "CtxDropPortable.ini")));
        Assert.True(File.Exists(Paf("App", "AppInfo", "appicon_128.png")));
        Assert.True(Directory.Exists(Paf("Data")));
    }

    [Fact]
    public void Appinfo_starts_the_launcher_and_extracts_the_icon_from_the_payload()
    {
        var appinfo = Read(Paf("App", "AppInfo", "appinfo.ini"));
        Assert.Contains("AppId=CtxDropPortable", appinfo);
        Assert.Contains("Start=CtxDropPortable.exe", appinfo);
        Assert.Contains(@"ExtractIcon=App\CtxDrop\CtxDrop.exe", appinfo);
    }

    [Fact]
    public void Upgrades_preserve_data()
    {
        var installer = Read(Paf("App", "AppInfo", "installer.ini"));
        Assert.Contains("RemoveAppDirectory=true", installer);
        Assert.Contains("RemoveDataDirectory=false", installer);
        Assert.Contains("RemoveOtherDirectory=true", installer);
    }

    [Fact]
    public void The_launcher_points_at_the_payload_in_the_app_folder()
    {
        var launcher = Read(Paf("App", "AppInfo", "Launcher", "CtxDropPortable.ini"));
        Assert.Contains(@"ProgramExecutable=CtxDrop\CtxDrop.exe", launcher);
    }

    [Fact]
    public void The_banner_is_the_installers_328x628_24_bit_slot_image()
    {
        var bytes = File.ReadAllBytes(Path.Combine(Root, "packaging", "paf-installer-banner.bmp"));
        Assert.True(bytes.Length > 54);
        Assert.Equal("BM", System.Text.Encoding.ASCII.GetString(bytes, 0, 2));
        Assert.Equal(40, BitConverter.ToInt32(bytes, 14));       // BITMAPINFOHEADER
        Assert.Equal(328, BitConverter.ToInt32(bytes, 18));      // width
        Assert.Equal(628, Math.Abs(BitConverter.ToInt32(bytes, 22))); // height
        Assert.Equal((short)24, BitConverter.ToInt16(bytes, 28));     // bits per pixel
        Assert.Equal(0, BitConverter.ToInt32(bytes, 30));        // uncompressed
    }

    [Fact]
    public void The_platform_icon_is_the_app_icon_at_128()
    {
        var png = File.ReadAllBytes(Paf("App", "AppInfo", "appicon_128.png"));
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);
        // IHDR width/height are big-endian at bytes 16..24.
        Assert.Equal(128, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
        Assert.Equal(128, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
    }

    [Fact]
    public void The_portableapps_pins_parse_and_are_complete()
    {
        using var doc = JsonDocument.Parse(Read(Path.Combine(Root, "packaging", "portableapps.json")));
        foreach (var key in new[] { "portableapps_installer", "portableapps_launcher" })
        {
            var pin = doc.RootElement.GetProperty(key);
            Assert.Matches("^[0-9a-f]{64}$", pin.GetProperty("sha256").GetString());
            Assert.True(pin.GetProperty("size").GetInt64() > 0);
            Assert.StartsWith("https://download2.portableapps.com/", pin.GetProperty("url").GetString());
            Assert.EndsWith(".paf.exe", pin.GetProperty("asset").GetString());
        }
    }

    [Fact]
    public void The_release_shape_is_setup_paf_and_mcpb_only()
    {
        var package = Read(Path.Combine(Root, "tools", "package.ps1"));
        Assert.Contains("make-portable.ps1", package);
        Assert.Contains("CtxDropPortable_$Version.paf.exe", package);
        Assert.DoesNotContain("win-x64.zip", package);
        Assert.DoesNotContain("win-x64.7z", package);

        var workflow = Read(Path.Combine(Root, ".github", "workflows", "release.yml"));
        Assert.Contains("dist/*.paf.exe", workflow);
        Assert.DoesNotContain("dist/*.zip", workflow);
        Assert.DoesNotContain("dist/*.7z", workflow);
    }

    [Fact]
    public void The_devtools_pin_for_the_shared_build_is_complete()
    {
        using var doc = JsonDocument.Parse(Read(Path.Combine(Root, "packaging", "portableapps.json")));
        var tools = doc.RootElement.GetProperty("devtools_paf_tools");
        Assert.Equal("SeanShaffer88/DevTools", tools.GetProperty("repo").GetString());
        Assert.Matches("^[0-9a-f]{40}$", tools.GetProperty("commit").GetString());
        var files = Read(Path.Combine(Root, "packaging", "portableapps.json"));
        Assert.Contains("portableapps/tools/build-paf.ps1", files);
        Assert.Contains("portableapps/tools/check-package.py", files);
        Assert.Contains("portableapps/tools/tools-manifest.json", files);
    }

    [Fact]
    public void The_portable_build_is_the_shared_devtools_build()
    {
        // The hand-rolled build is retired (DevTools portableapps docs/24): the build is
        // the shared DevTools build-paf.ps1, fetched at the pinned commit on every build
        // and run as-is. Branding through the wizard's own slot, launcher generation,
        // the release-mode preflight and the read-back check live in that script now;
        // what this repo guards is the wiring — the pin, the fetch, and the handoff of
        // the staged tree and the tool folders as per-project config only.
        Assert.False(File.Exists(Path.Combine(Root, "packaging", "build-paf.ps1")));

        var build = Read(Path.Combine(Root, "packaging", "make-portable.ps1"));
        Assert.Contains("devtools_paf_tools", build);
        Assert.Contains("raw.githubusercontent.com", build);
        Assert.Contains("-PackageDir", build);
        Assert.Contains("-InstallerDir", build);
        Assert.Contains("-LauncherGeneratorDir", build);
        Assert.Contains("-Banner", build);
        Assert.Contains("-Icon", build);
    }

    [Fact]
    public void The_build_script_stages_the_installers_unattended_contract()
    {
        // The PortableApps.com Installer logs an error for every missing piece below, and ANY
        // logged error stops its unattended mode from exiting — on a headless runner it then
        // waits forever (the v0.7.0 release run hit the builder timeout this way). The
        // staging script must stage each piece and check the staged tree before the shared
        // build runs (the shared preflight in release mode checks the tree again inside it).
        var build = Read(Path.Combine(Root, "packaging", "make-portable.ps1"));
        Assert.Contains("help.html", build);
        Assert.Contains("appicon_16.png", build);
        Assert.Contains("appicon_32.png", build);
        Assert.Contains("Get-IcoPngFrameAt", build);
        Assert.Contains("unattended", build);

        var appinfo = Read(Paf("App", "AppInfo", "appinfo.ini"));
        Assert.Contains("Type=PortableApps.comFormat", appinfo);

        // And CI proof-builds the real .paf.exe on every PR, so a packaging break is caught
        // before a release run, not during one.
        var ci = Read(Path.Combine(Root, ".github", "workflows", "ci.yml"));
        Assert.Contains("make-portable.ps1", ci);
    }

    [Fact]
    public void A_package_layout_resolves_to_its_data_folder()
    {
        using var d = new TestDir();
        var exeDir = Path.Combine(d.Path, "App", "CtxDrop");
        Directory.CreateDirectory(exeDir);
        // No Data folder yet: not a package.
        Assert.Null(AppPaths.PortableAppsDataDirFor(exeDir));
        var data = Path.Combine(d.Path, "Data");
        Directory.CreateDirectory(data);
        Assert.Equal(data, AppPaths.PortableAppsDataDirFor(exeDir));
        // An exe somewhere else entirely is not a package either.
        Assert.Null(AppPaths.PortableAppsDataDirFor(d.Path));
        Assert.Null(AppPaths.PortableAppsDataDirFor(Path.Combine(d.Path, "CtxDrop")));
    }

    [Fact]
    public void The_app_icon_the_launcher_is_built_from_is_the_real_one()
    {
        // make-portable.ps1 copies src/CtxDrop/Assets/CtxDrop.ico into the tree at build time; the
        // 128 menu PNG in the tree must be that same icon's 128 frame.
        var ico = File.ReadAllBytes(Path.Combine(Root, "src", "CtxDrop", "Assets", "CtxDrop.ico"));
        var png = File.ReadAllBytes(Paf("App", "AppInfo", "appicon_128.png"));
        int count = BitConverter.ToUInt16(ico, 4);
        byte[]? frame128 = null;
        for (int i = 0; i < count; i++)
        {
            int off = 6 + i * 16;
            if (ico[off] == 128)
            {
                int size = BitConverter.ToInt32(ico, off + 8), dataOff = BitConverter.ToInt32(ico, off + 12);
                frame128 = ico[dataOff..(dataOff + size)];
            }
        }
        Assert.NotNull(frame128);
        Assert.Equal(SHA256.HashData(frame128!), SHA256.HashData(png));
    }
}
