namespace CtxDrop.Tests;

public sealed class GapArchiveTests
{
    [Theory]
    [InlineData("file.tarbz2")]
    [InlineData("file.tarxz")]
    public void Tar_routes_are_batched_and_require_the_optional_compressor(string id)
    {
        var action = Assert.Single(ActionRegistry.Create(Make.Settings()), a => a.Id == id);
        Assert.Equal(ActionMode.Batch, action.Mode);
        Assert.Equal(Capability.SevenZip, action.RequiredCapability);
        Assert.True(ActionMenuTree.IsUniversal(id));
        var path = Path.Combine(Path.GetTempPath(), "synthetic.txt");
        var unavailable = new InputItem { Path = path, BaseDir = Path.GetTempPath(), CloudOnly = true };
        Assert.False(action.Accepts(unavailable));
    }
}
