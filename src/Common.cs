using System;
using System.IO;
using System.Reflection;
using System.Security.Principal;

[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]
[assembly: AssemblyProduct("PWA Affinity")]
[assembly: AssemblyCopyright("Copyright (c) 2026 PWA Affinity contributors")]

internal static class Config
{
    public const string Version = "2.0.0";
    public static readonly string UserSid = WindowsIdentity.GetCurrent().User.Value;
    public static readonly string TaskName = "PwaAffinity-" + UserSid;
#if INSTALLER_TEST
    public const string Worker = "PackageFixture.Worker.exe";
    internal static readonly string Fixture = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
        "setup test " + Guid.NewGuid().ToString("N"));
#else
    public const string Worker = "PwaAffinity.Worker.exe";
#endif
    public const string Entry = "完美竞技（智能限核）";
#if LAB
    public const string ArenaName = "ArenaStub.exe", GameName = "GameStub.exe";
    public static readonly string Home = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
    public static string Arena { get { return FileInHome(ArenaName); } }
#else
    public const string ArenaName = "完美世界竞技平台.exe", GameName = "cs2.exe";
#if INSTALLER_TEST
    public static readonly string Home = Path.Combine(Fixture, "install");
#else
    public static readonly string Home = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), TaskName);
#endif
    public static string Arena { get { return savedArena.Value; } }
    private static readonly Lazy<string> savedArena = new Lazy<string>(ReadArena);
#endif
    public static string ReadArena()
    {
        try {
            if (File.Exists(Settings)) return Normalize(File.ReadAllText(Settings).Trim(), false);
        } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return "";
    }

    // Only local, absolute paths with the expected filename. The elevated worker
    // compares this path with a live image. It never executes the configured app.
    public static string Normalize(string path, bool requireFile)
    {
        try {
            if (String.IsNullOrWhiteSpace(path) || path.Length < 4 ||
                !Char.IsLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
                path.IndexOf(':', 2) != -1 || path.IndexOfAny(new[]{'"','\r','\n','\0'}) != -1)
                return "";
            string full = Path.GetFullPath(path);
            if (!Same(Path.GetFileName(full), ArenaName)) return "";
            if (requireFile && (new DriveInfo(full.Substring(0, 3)).DriveType == DriveType.Network || !File.Exists(full))) return "";
            return full;
        } catch (Exception) { return ""; }
    }
    public static string FileInHome(string file) { return Path.Combine(Home, file); }
    public static bool Same(string a, string b) { return String.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    public static bool IsAdmin {
        get { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
    }
    public static string Status { get { return FileInHome("state.txt"); } }
    public static string Halt { get { return FileInHome("pause.flag"); } }
    public static string Journal { get { return FileInHome("saved.tsv"); } }
    public static string Binary { get { return FileInHome(Worker); } }
    public static string Settings { get { return FileInHome("arena.txt"); } }
    public static string Log { get { return FileInHome("events.log"); } }
    public static string Link {
#if INSTALLER_TEST
        get { return Path.Combine(Fixture, Entry + ".lnk"); }
#else
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Entry + ".lnk"); }
#endif
    }
}
