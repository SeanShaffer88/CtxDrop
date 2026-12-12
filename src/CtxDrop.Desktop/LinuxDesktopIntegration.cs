using System.Text;

namespace CtxDrop.Desktop;

/// <summary>Explicit, reversible per-user desktop integration. Importing this module writes nothing.</summary>
public static class LinuxDesktopIntegration
{
    public const string FileName="io.github.SeanShaffer88.CtxDrop.desktop";
    // freedesktop Desktop Entry Specification, Exec quoting and %F file argument expansion.
    public static string Entry(string executable)
    {
        if(!Path.IsPathFullyQualified(executable)||executable.Any(c=>char.IsControl(c)||c=='='))
            throw new ArgumentException("Choose an absolute executable path without control characters or equals signs.");
        string quoted=executable.Replace("\\","\\\\\\\\").Replace("\"","\\\\\"").Replace("$","\\\\$").Replace("`","\\\\`").Replace("%","%%");
        return "[Desktop Entry]\nType=Application\nVersion=1.0\nName=CtxDrop\nComment=Local tools for selected files\nExec=\""+quoted+"\" %F\nTerminal=false\nCategories=Utility;\nStartupNotify=true\nX-CtxDrop-Owned=true\n";
    }
    public static string Install(string executable,string applicationsDirectory)
    {
        if(!File.Exists(executable))throw new ArgumentException("The desktop executable does not exist.");
        if(!Path.IsPathFullyQualified(applicationsDirectory))throw new ArgumentException("The applications folder must be absolute.");
        string content=Entry(executable),path=Path.Combine(applicationsDirectory,FileName);
        Directory.CreateDirectory(applicationsDirectory);
        if(File.Exists(path))
        {
            if(new FileInfo(path).Length<16384&&File.ReadAllText(path)==content)return path;
            throw new IOException("An existing desktop entry differs. Preserve it or remove it explicitly before installing this entry.");
        }
        string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var file=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {var bytes=new UTF8Encoding(false).GetBytes(content);file.Write(bytes);}
            File.Move(temporary,path,overwrite:false);
        }
        finally{if(File.Exists(temporary))File.Delete(temporary);}
        return path;
    }
    public static bool Remove(string executable,string applicationsDirectory)
    {
        if(!Path.IsPathFullyQualified(applicationsDirectory))throw new ArgumentException("The applications folder must be absolute.");
        string path=Path.Combine(applicationsDirectory,FileName);
        if(!File.Exists(path))return false;
        if(new FileInfo(path).Length>=16384||File.ReadAllText(path)!=Entry(executable))
            throw new IOException("The desktop entry was changed or belongs to another package location; it was preserved.");
        File.Delete(path);return true;
    }
    public static string ApplicationsDirectory()
    {
        string? xdg=Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        string root=xdg is not null&&Path.IsPathFullyQualified(xdg)?xdg:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".local","share");
        return Path.Combine(root,"applications");
    }
}
