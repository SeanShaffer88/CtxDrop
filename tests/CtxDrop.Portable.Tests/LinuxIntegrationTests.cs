using CtxDrop.Desktop;
namespace CtxDrop.Portable.Tests;
public sealed class LinuxIntegrationTests
{
    [Fact]
    public void Entry_quotes_reserved_characters_without_a_shell()
    {
        string path=Path.GetFullPath("CtxDrop $`%\".exe");
        string entry=LinuxDesktopIntegration.Entry(path);
        Assert.Contains(" %F\n",entry);Assert.Contains("%%",entry);Assert.Contains("\\\\$",entry);Assert.Contains("\\\\`",entry);
        Assert.DoesNotContain("sh -c",entry);Assert.DoesNotContain("MimeType=",entry);
        Assert.Throws<ArgumentException>(()=>LinuxDesktopIntegration.Entry(path+"\nExec=bad"));
    }
    [Fact]
    public void Install_is_explicit_idempotent_and_removal_preserves_changed_entries()
    {
        string root=Path.Combine(Path.GetTempPath(),"ctxdrop-integration-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try
        {
            string executable=Path.Combine(root,"CtxDrop.Desktop");File.WriteAllText(executable,"fixture");
            string directory=Path.Combine(root,"applications");Assert.False(Directory.Exists(directory));
            string path=LinuxDesktopIntegration.Install(executable,directory);
            Assert.Equal(path,LinuxDesktopIntegration.Install(executable,directory));
            File.AppendAllText(path,"# user modification\n");
            Assert.Throws<IOException>(()=>LinuxDesktopIntegration.Remove(executable,directory));Assert.True(File.Exists(path));
            Assert.Throws<IOException>(()=>LinuxDesktopIntegration.Install(executable,directory));
            File.WriteAllText(path,LinuxDesktopIntegration.Entry(executable));
            Assert.True(LinuxDesktopIntegration.Remove(executable,directory));Assert.False(LinuxDesktopIntegration.Remove(executable,directory));Assert.True(File.Exists(executable));
        }
        finally{Directory.Delete(root,true);}
    }
}
