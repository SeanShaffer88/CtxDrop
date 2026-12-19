using CtxDrop.Platform;

namespace CtxDrop.Tests;

public sealed class ExplorerBackgroundTests
{
    [Theory]
    [InlineData(50008, "UIItemsView", true)]
    [InlineData(50028, null, true)]
    [InlineData(50033, "SysListView32", true)]
    [InlineData(50033, "UIItemsView", true)]
    [InlineData(50033, "DirectUIHWND", false)]
    [InlineData(50007, "SysListView32", false)]
    [InlineData(50029, "UIItemsView", false)]
    [InlineData(50004, "Edit", false)]
    [InlineData(50000, "UIItemsView", false)]
    [InlineData(50021, "ScrollBar", false)]
    public void Only_canvas_control_types_can_be_background(int type, string? className, bool expected) =>
        Assert.Equal(expected, ExplorerFileResolver.IsBackgroundElement(type, className));

    [Theory]
    [InlineData(@"\\not-a-server\private")]
    [InlineData(@"\\?\C:\Windows")]
    [InlineData("C:Windows")]
    [InlineData("shell:Downloads")]
    [InlineData("")]
    public void Reject_nonlocal_or_nonqualified_names_without_resolving_them(string target) =>
        Assert.Null(ExplorerFileResolver.ExistingLocalFolder(target));

    [Theory]
    [InlineData("SysListView32", "SHELLDLL_DefView", "Progman", true)]
    [InlineData("SysListView32", "SHELLDLL_DefView", "WorkerW", true)]
    [InlineData("SysListView32", "SHELLDLL_DefView", "CabinetWClass", false)]
    [InlineData("SysListView32", "DirectUIHWND", "WorkerW", false)]
    [InlineData("Shell_TrayWnd", "SHELLDLL_DefView", "WorkerW", false)]
    public void Desktop_fallback_requires_the_real_desktop_shell_chain(string canvas, string view, string root, bool expected) =>
        Assert.Equal(expected, ExplorerFileResolver.IsDesktopCanvasClasses(canvas, view, root));

    [Fact]
    public void Existing_directory_is_a_target_but_a_file_or_absent_path_is_not()
    {
        using var dir = new TestDir();
        string local = Path.Combine(dir.Path, "Synthetic folder");
        Directory.CreateDirectory(local);
        Assert.Equal(local, ExplorerFileResolver.ExistingLocalFolder(local));
        Assert.Null(ExplorerFileResolver.ExistingLocalFolder(dir.File("README.txt", "synthetic")));
        Assert.Null(ExplorerFileResolver.ExistingLocalFolder(Path.Combine(local, "not there")));
    }
}
