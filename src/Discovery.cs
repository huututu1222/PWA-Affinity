using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

internal static class Discovery
{
    [DllImport("kernel32.dll", SetLastError=true)]
    private static extern SafeWaitHandle OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    private static extern bool QueryFullProcessImageName(SafeWaitHandle process, int flags, StringBuilder path, ref int size);

    private static string Running()
    {
        int session = Process.GetCurrentProcess().SessionId;
        string found = "";
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Config.ArenaName))) using (p) {
            try {
                if (p.SessionId != session || found.Length > 0) continue;
                using (var handle=OpenProcess(0x1000, false, p.Id)) {
                    int n = 32768;
                    var path = new StringBuilder(n);
                    if (!handle.IsInvalid && QueryFullProcessImageName(handle, 0, path, ref n))
                        found = Config.Normalize(path.ToString(), true);
                }
            } catch (Exception) { }
        }
        return found;
    }
    internal static string IconPath(string icon)
    {
        string s = (icon ?? "").Trim();
        int comma = s.LastIndexOf(',');
        int index;
        if (comma >= 0 && int.TryParse(s.Substring(comma+1), out index)) s = s.Substring(0, comma);
        return s.Trim().Trim('"');
    }
    private static string RegistryPath(RegistryHive hive, RegistryView view)
    {
        using (var root=RegistryKey.OpenBaseKey(hive, view))
        using (var list=root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")) {
            if (list == null) return "";
            foreach (string key in list.GetSubKeyNames()) {
                try {
                    using (var entry=list.OpenSubKey(key)) {
                        if (entry == null) continue;
                        string title = (entry.GetValue("DisplayName") as string) ?? "";
                        if (!title.Contains(Path.GetFileNameWithoutExtension(Config.ArenaName)) &&
                            title.IndexOf("Perfect World Arena", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        string found = Config.Normalize(IconPath(entry.GetValue("DisplayIcon") as string), true);
                        if (found.Length > 0) return found;
                        string dir = (entry.GetValue("InstallLocation") as string ?? "").Trim().Trim('"');
                        if (dir.Length > 0) {
                            found = Config.Normalize(Path.Combine(dir, Config.ArenaName), true);
                            if (found.Length > 0) return found;
                        }
                    }
                } catch (Exception) { }
            }
        }
        return "";
    }
    private static string Menu(string root)
    {
        if (!Directory.Exists(root)) return "";
        var dirs = new Queue<string>();
        dirs.Enqueue(root);
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
        while (dirs.Count > 0) {
            string dir = dirs.Dequeue();
            try {
                foreach (string file in Directory.GetFiles(dir, "*完美*.lnk")) {
                    string path = Config.Normalize((string)shell.CreateShortcut(file).TargetPath, true);
                    if (path.Length > 0) return path;
                }
                foreach (string p in Directory.GetDirectories(dir)) {
                    if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) == 0) dirs.Enqueue(p);
                }
            } catch (Exception) { }
        }
        return "";
    }
    internal static string Find()
    {
        string result;
        try { result = Running(); if (result.Length > 0) return result; } catch (Exception) { }
        foreach (var hive in new[]{ RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            foreach (var view in new[]{ RegistryView.Registry64, RegistryView.Registry32 }) {
                try { result = RegistryPath(hive, view); if (result.Length > 0) return result; } catch (Exception) { }
            }
        foreach (var folder in new[]{ Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms }) {
            try { result = Menu(Environment.GetFolderPath(folder)); if (result.Length > 0) return result; } catch (Exception) { }
        }
        foreach (var folder in new[]{ Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.LocalApplicationData,
                                      Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }) {
            string dir = Environment.GetFolderPath(folder);
            if (String.IsNullOrEmpty(dir)) continue;
            result = Config.Normalize(Path.Combine(dir, "perfectworldarena", Config.ArenaName), true);
            if (result.Length > 0) return result;
        }
        return "";
    }
}
