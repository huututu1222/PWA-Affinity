using System;
using System.Text;
using System.IO;
using System.Reflection;
using System.Diagnostics;
using System.Threading;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

[assembly: AssemblyTitle("PWA Affinity")]
static class Setup
{
    const string Stamp="PwaAffinity managed installation v2";
    static readonly string marker=Config.FileInHome("package.id");
    static SecurityIdentifier Sid(WellKnownSidType s){return new SecurityIdentifier(s,null);}
#if INSTALLER_TEST
    static readonly SecurityIdentifier FolderOwner=WindowsIdentity.GetCurrent().User;
#else
    static readonly SecurityIdentifier FolderOwner=Sid(WellKnownSidType.BuiltinAdministratorsSid);
#endif
    static bool OwnFolder() {
        var dir=new DirectoryInfo(Config.Home);
        if(!dir.Exists || (dir.Attributes&FileAttributes.ReparsePoint)!=0)return false;
        if(!dir.GetAccessControl().GetOwner(typeof(SecurityIdentifier)).Equals(FolderOwner))return false;
        if(!File.Exists(marker)||File.ReadAllText(marker)!=Stamp)return false;
        foreach(FileSystemInfo f in dir.GetFileSystemInfos())if((f.Attributes&FileAttributes.ReparsePoint)!=0)return false;
        return true;
    }
    static void CreateFolder(){
        var acl=new DirectorySecurity();
        acl.SetAccessRuleProtection(true,false);
        acl.SetOwner(FolderOwner);
        foreach(var who in new[]{WellKnownSidType.BuiltinAdministratorsSid,WellKnownSidType.LocalSystemSid,WellKnownSidType.BuiltinUsersSid}){
            var account=who==WellKnownSidType.BuiltinUsersSid ? WindowsIdentity.GetCurrent().User : Sid(who);
            var rights=who==WellKnownSidType.BuiltinUsersSid && !account.Equals(FolderOwner) ? FileSystemRights.ReadAndExecute : FileSystemRights.FullControl;
            acl.AddAccessRule(new FileSystemAccessRule(account,rights,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        }
        Directory.CreateDirectory(Config.Home,acl);
        var d=new DirectoryInfo(Config.Home);
        if((d.Attributes&FileAttributes.ReparsePoint)!=0 || d.GetFileSystemInfos().Length!=0 ||
           !d.GetAccessControl().GetOwner(typeof(SecurityIdentifier)).Equals(FolderOwner))throw new IOException("folder");
        try {
            using(var f=new FileStream(marker,FileMode.CreateNew,FileAccess.Write)) {
                var b=Encoding.ASCII.GetBytes(Stamp);f.Write(b,0,b.Length);
            }
        } catch {
            if(d.GetFileSystemInfos().Length==0)d.Delete(false);
            throw;
        }
    }
    static Stream Package(){return Assembly.GetExecutingAssembly().GetManifestResourceStream("Worker");}
    internal static bool SameBinary(){
        if(!File.Exists(Config.Binary))return false;
        using(var hash=SHA256.Create())using(var source=Package())using(var actual=File.OpenRead(Config.Binary)){
            return Convert.ToBase64String(hash.ComputeHash(source))==Convert.ToBase64String(hash.ComputeHash(actual));
        }
    }
    internal static bool OurLink(string path) {
        if(!File.Exists(path)||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return false;
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        dynamic l=shell.CreateShortcut(path);
        return Config.Same((string)l.TargetPath,Config.Binary)&&l.Arguments=="--launch";
    }
    internal static void WriteLink(string path) {
        if(File.Exists(path))throw new IOException("shortcut exists");
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        dynamic l=shell.CreateShortcut(path);
        l.TargetPath=Config.Binary;l.Arguments="--launch";
        l.WorkingDirectory=Config.Home;
        if(Config.ReadArena().Length>0)l.IconLocation=Config.ReadArena()+",0";
        l.Description="启动完美世界竞技平台，自动限核。平台完全退出后停止。";
        l.Save();
        if(!OurLink(path))throw new IOException("shortcut verification");
    }
    internal static dynamic Lookup(dynamic root) {
        try{return root.GetTask(Config.TaskName);}
        catch(COMException e){if((uint)e.ErrorCode==0x80070002u)return null;throw;}
        catch(FileNotFoundException){return null;}
    }
    internal static bool Ours(dynamic t){
        if(t==null)return false;
        dynamic x=t.Definition;
        if(x.Actions.Count!=1)return false;
        dynamic a=x.Actions[1];
        return x.Triggers.Count==0 && a.Type==0 && Config.Same((string)a.Path,Config.Binary) && a.Arguments=="--watch";
    }
    internal static dynamic Register(dynamic svc,dynamic root) {
        string account=WindowsIdentity.GetCurrent().Name;
        dynamic def=svc.NewTask(0);
        def.RegistrationInfo.Description="由桌面“完美竞技（智能限核）”按需启动。自动识别 CPU，仅在完美启动 CS2 时限制平台。";
        def.RegistrationInfo.Author=account;
        def.Principal.UserId=account;
        def.Principal.LogonType=3;
        def.Principal.RunLevel=1;
        dynamic a=def.Actions.Create(0);
        a.Path=Config.Binary;
        a.Arguments="--watch";
        a.WorkingDirectory=Config.Home;
        dynamic cfg=def.Settings;
        cfg.Enabled=true;cfg.Hidden=false;cfg.AllowDemandStart=true;cfg.MultipleInstances=2;
        cfg.DisallowStartIfOnBatteries=false;cfg.StopIfGoingOnBatteries=false;
        cfg.StartWhenAvailable=false;cfg.ExecutionTimeLimit="PT0S";
        return root.RegisterTaskDefinition(Config.TaskName,def,6,account,null,3,null);
    }
    public static bool Alive(){
        foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Config.Worker)))using(p){
            try{if(p.SessionId==Process.GetCurrentProcess().SessionId)return true;}catch(InvalidOperationException){}
        }
        return false;
    }
    static bool Stop(dynamic existing){
        File.WriteAllText(Config.Halt,"paused");
        if(existing!=null)existing.Enabled=false;
        for(int i=0;i<65 && Alive();i++)Thread.Sleep(200);
        if(Alive())return false;
        if(File.Exists(Config.Journal)){
            using(var restore=Process.Start(new ProcessStartInfo(Config.Binary,"--restore"){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Config.Home})){
                if(!restore.WaitForExit(11000) || restore.ExitCode!=0)return false;
            }
        }
        return !File.Exists(Config.Journal);
    }
    static void RemovePackage(){
        if(!OwnFolder())throw new IOException("install folder");
        foreach(string leaf in new[]{Config.Worker,"events.log","state.txt","pause.flag","saved.tsv.tmp","arena.txt","package.id"}){
            string path=Config.FileInHome(leaf);
            if(File.Exists(path))File.Delete(path);
        }
        if(Directory.GetFileSystemEntries(Config.Home).Length==0)Directory.Delete(Config.Home,false);
    }
    // Desktop operations are performed by the interactive manager only. The
    // privileged action only updates a protected per-user folder and one task.
    internal static void SyncLink(bool install) {
        if(File.Exists(Config.Link)) {
            if(!OurLink(Config.Link)) {
                if(install)throw new IOException("桌面已有同名快捷方式，已保留原文件。");
                return;
            }
            File.Delete(Config.Link);
        }
        if(install)WriteLink(Config.Link);
    }

    static int Enable(dynamic svc,dynamic root,dynamic previous,bool installed,string arena) {
        if(Config.Normalize(arena,true).Length==0)return 14;
        if(!CpuPlan.Detect().Supported)return 15;
        if(Alive())return 16;
        string pending=Config.FileInHome("pending.exe"),backup=Config.FileInHome("previous.exe");
        if(File.Exists(pending)||File.Exists(backup))return 17;
        bool created=false,renamed=false,registered=false;
        bool paused=File.Exists(Config.Halt);
        bool update=!installed || !SameBinary();
        string oldPath=installed ? Config.ReadArena() : "";
        dynamic original=previous==null?null:previous.Definition;
        bool enabled=previous!=null && previous.Enabled;
        try {
            if(!installed){CreateFolder();created=true;}
            // Restore using the previous settings before a path or version change.
            if(installed && !Stop(previous))throw new IOException("pending restore");
            if(update) {
                using(Stream s=Package())
                using(var f=new FileStream(pending,FileMode.CreateNew,FileAccess.Write))s.CopyTo(f);
                if(installed)File.Replace(pending,Config.Binary,backup);
                else File.Move(pending,Config.Binary);
                renamed=true;
                if(!SameBinary())throw new InvalidDataException("worker");
            }
            File.WriteAllText(Config.Settings,arena,Encoding.UTF8);
            dynamic task=Register(svc,root);
            registered=true;
            if(!Ours(task)||!task.Enabled || !Config.Same(Config.ReadArena(),arena))throw new IOException("verification");
            if(File.Exists(Config.Halt))File.Delete(Config.Halt);
            if(installed && renamed)File.Delete(backup);
            return 0;
        } catch(Exception problem) {
            System.Diagnostics.Debug.WriteLine(problem.GetType().Name);
#if INSTALLER_TEST
            Console.WriteLine("Fixture caught: "+problem.Message);
#endif
            try {
                if(!created && !installed)return 18;
                if(installed && renamed && File.Exists(backup))File.Replace(backup,Config.Binary,null);
                if(File.Exists(pending))File.Delete(pending);
                if(installed)File.WriteAllText(Config.Settings,oldPath,Encoding.UTF8);
                if(!paused && File.Exists(Config.Halt))File.Delete(Config.Halt);
                if(original!=null) {
                    dynamic prior=root.RegisterTaskDefinition(Config.TaskName,original,6,WindowsIdentity.GetCurrent().Name,null,3,null);
                    prior.Enabled=enabled;
                } else if(registered)root.DeleteTask(Config.TaskName,0);
                if(created)RemovePackage();
            } catch {return 19;}
            return 18;
        }
    }
    internal static int Change(string action,string sid,string arena) {
        if(!Config.IsAdmin || !Config.Same(sid,Config.UserSid) || !Environment.Is64BitProcess)return 10;
        try {
            dynamic scheduler=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));
            scheduler.Connect();
            dynamic root=scheduler.GetFolder(@"\");
            return ApplyChange(action,arena,scheduler,root);
        } catch(Exception) {return 22;}
    }
    internal static int ApplyChange(string action,string arena,dynamic scheduler,dynamic root) {
        if(action!="--on" && action!="--pause" && action!="--remove")return 1;
        try {
            dynamic task=Lookup(root);
            bool installed=Directory.Exists(Config.Home);
            if(task!=null && (!Ours(task)||!installed))return 12;
            if(installed && (!OwnFolder() || !File.Exists(Config.Binary)))return 13;
            if(action=="--on")return Enable(scheduler,root,task,installed,arena);
            if(!installed)return 0;
            if(!Stop(task))return 21;
            if(action=="--remove") {
                if(task!=null)root.DeleteTask(Config.TaskName,0);
                RemovePackage();
            }
            return 0;
        } catch(Exception) {return 22;}
    }
}
