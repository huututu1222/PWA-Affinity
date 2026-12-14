using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;
using System.Reflection;

[assembly: AssemblyTitle("PWA Affinity Worker")]

internal static class Watcher
{
    static CpuPlan plan;
    static ulong bounded;
    static long firstBind;
    static string lastStatus="";
    static readonly Dictionary<string,ulong> saved=new Dictionary<string,ulong>();
    static void Status(string s) {
        if(s==lastStatus)return;
        string line=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"  "+s;
        try {
            File.WriteAllText(Config.Status,line,Encoding.UTF8);
            if(File.Exists(Config.Log)&&new FileInfo(Config.Log).Length>131072)File.WriteAllText(Config.Log,"",Encoding.UTF8);
            File.AppendAllText(Config.Log,line+Environment.NewLine,Encoding.UTF8);
            lastStatus=s;
        } catch(IOException){} catch(UnauthorizedAccessException){}
    }
    static void Load() {
        if(!File.Exists(Config.Journal))return;
        var lines=File.ReadAllLines(Config.Journal);
        if(lines.Length<2)throw new InvalidDataException("journal");
        string[] header=lines[0].Split('\t');
        long start;
        ulong previous;
        if(header.Length!=2 || !long.TryParse(header[0],out start) || start<=0 ||
           !ulong.TryParse(header[1],out previous) || previous==0)throw new InvalidDataException("journal header");
        var checkedRows=new Dictionary<string,ulong>();
        for(int i=1;i<lines.Length;i++) {
            string[] row=lines[i].Split('\t');
            ulong mask;
            if(row.Length!=2 || !ulong.TryParse(row[1],out mask) || mask==0 ||
               row[0].IndexOf('|')<1)throw new InvalidDataException("journal record");
            checkedRows.Add(row[0],mask);
        }
        firstBind=start;
        bounded=previous;
        foreach(var pair in checkedRows)saved.Add(pair.Key,pair.Value);
    }
    static void Save() {
        if(saved.Count==0) {
            if(File.Exists(Config.Journal))File.Delete(Config.Journal);
            firstBind=0;return;
        }
        var sb=new StringBuilder().Append(firstBind).Append('\t').AppendLine(bounded.ToString());
        foreach(var x in saved)sb.Append(x.Key).Append('\t').AppendLine(x.Value.ToString());
        string tmp=Config.Journal+".tmp";
        using(var fs=new FileStream(tmp,FileMode.Create,FileAccess.Write,FileShare.None)){
            byte[] data=Encoding.UTF8.GetBytes(sb.ToString());fs.Write(data,0,data.Length);fs.Flush(true);
        }
        if(File.Exists(Config.Journal))File.Replace(tmp,Config.Journal,null);
        else File.Move(tmp,Config.Journal);
    }
    static bool Restore() {
        if(saved.Count==0)return true;
        // A child created during the last polling interval may already have inherited the limit.
        List<int> ids=Target.Find(Config.Arena);
        int bad=0;
        foreach(int pid in ids) {
            using(Target p=Target.Open(pid,Config.Arena,true)) {
                if(p==null) {
                    using(Target check=Target.Open(pid,Config.Arena,false)) {
                        if(check!=null && (check.Mask==0 || check.Mask==bounded) && (check.Birth>=firstBind||saved.ContainsKey(check.Key)))bad++;
                        else if(check==null && saved.Keys.ExistsId(pid))bad++;
                    }
                    continue;
                }
                ulong original;
                if(!saved.TryGetValue(p.Key,out original)) {
                    if(firstBind==0||p.Birth<firstBind)continue;
                    original=plan.All;
                }
                if(p.Mask==0 || (p.Mask==bounded && original!=bounded && !p.Set(original) && !p.Exited(0)))bad++;
            }
        }
        if(bad!=0){Status("有 "+bad+" 个平台进程尚未恢复，正在重试");return false;}
        saved.Clear(); Save();
        Status("已恢复完美平台原有核心");return true;
    }
    static bool ExistsId(this IEnumerable<string> keys,int id) {
        string prefix=id+"|";
        foreach(string s in keys)if(s.StartsWith(prefix,StringComparison.Ordinal))return true;
        return false;
    }
    // A normal Steam launch, a similarly named program or -perfectworld alone never qualifies.
    [DllImport("shell32.dll", CharSet=CharSet.Unicode)]
    static extern IntPtr CommandLineToArgvW(string command, out int count);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr mem);
    internal static bool HasMarker(string command) {
        if(String.IsNullOrWhiteSpace(command))return false;
        int count;
        IntPtr args=CommandLineToArgvW(command,out count);
        if(args==IntPtr.Zero)return false;
        try {
            for(int i=1;i<count;i++) {
                string arg=Marshal.PtrToStringUni(Marshal.ReadIntPtr(args,i*IntPtr.Size));
                if(Config.Same(arg,"-pwa"))return true;
            }
            return false;
        } finally {LocalFree(args);}
    }
    static int ParentIfPwa(Target g) {
        using(var search=new ManagementObjectSearcher("SELECT ParentProcessId,CommandLine FROM Win32_Process WHERE ProcessId="+g.Id))
        using(var list=search.Get()) {
            foreach(ManagementObject item in list)using(item) {
                if(!HasMarker(item["CommandLine"] as string))return 0;
                int pid=Convert.ToInt32(item["ParentProcessId"]);
                using(var parent=Target.Open(pid,Config.Arena,false)) {
                    if(parent!=null && parent.Birth<=g.Birth&&!g.Exited(0))return pid;
                }
            }
        }
        return 0;
    }
    static bool EnsureFull(Target g) {
        ulong current=g.Mask;
        if(current==plan.All)return true;
        // Only a verified PWA launch can reach this branch. Never write to a full-mask CS2.
        if(current==0||g.Exited(0))return false;
        using(var w=Target.Open(g.Id,g.Image,true)) {
            return w!=null && w.Birth==g.Birth && w.Set(plan.All);
        }
    }
    static bool Apply(Target g, int parentId) {
        if(g.Exited(0) || !EnsureFull(g))return false;
        var group=new List<Target>();
        try {
            bool dirty=false,foundParent=false;
            foreach(int pid in Target.Find(Config.Arena)) {
                var p=Target.Open(pid,Config.Arena,true);
                if(p==null) {
                    using(var chk=Target.Open(pid,Config.Arena,false)) if(chk!=null&&!chk.Exited(0))return false;
                    continue;
                }
                group.Add(p);
                if(pid==parentId && p.Birth<=g.Birth)foundParent=true;
                if(!saved.ContainsKey(p.Key)) {
                    ulong m=p.Mask;
                    if(m==0)return false;
                    saved.Add(p.Key,(firstBind>0 && p.Birth>=firstBind && m==bounded)?plan.All:m);
                    dirty=true;
                }
            }
            if(!foundParent||g.Exited(0))return false;
            if(firstBind==0)firstBind=DateTime.UtcNow.ToFileTimeUtc();
            if(dirty)Save(); // Durable backup before the first affinity write.
            foreach(var p in group) {
                if(g.Exited(0))return false;
                if(p.Mask!=bounded && !p.Set(bounded) && !p.Exited(0))return false;
            }
            if(g.Mask!=plan.All)return false;
            Status("完美对局中  ·  已限制 "+group.Count+" 个平台进程  ·  CS2 全核");
            return true;
        } finally {foreach(Target p in group)p.Dispose();}
    }
    static bool Paused {get{return File.Exists(Config.Halt);}}
    static bool ArenaAlive(bool launcher=false) {
        foreach(int pid in Target.Find(Config.Arena)) {
            if(launcher) {
                if(Target.VisibleForLaunch(pid,Config.Arena))return true;
                continue;
            }
            using(var a=Target.Open(pid,Config.Arena,false)){
                if(a!=null&&!a.Exited(0))return true;
            }
        }
        return false;
    }
    static bool Recover() {
        for(int i=0;i<6;i++) {if(Restore())return true;Thread.Sleep(350);}
        return false;
    }
    static int Loop(bool restoreOnly) {
        if(String.IsNullOrEmpty(Config.Arena)){Status("平台设置无效，请重新检测并保存");return 5;}
        plan=CpuPlan.Detect();
        if(!plan.Supported) {Status(plan.Error);return 5;}
        Target.All=plan.All;
        Load();
        if(!Recover())return 6;
        bounded=plan.Platform;
        if(restoreOnly||Paused){Status("已暂停  ·  核心已恢复");return 0;}
        var skipped=new HashSet<string>();
        int missing=0;
        while(!Paused) {
            if(!ArenaAlive()) {
                // Debounce a short gap when the platform updates or relaunches.
                if(++missing>=4) {
                    Status("完美已退出  ·  已恢复核心并结束监视");
                    return 0;
                }
                Thread.Sleep(1000);
                continue;
            }
            missing=0;
            List<int> ids=Target.Find(Config.GameName);
            if(ids.Count==0) {
                skipped.Clear(); Status("待机中  ·  等待完美启动 CS2");
            } else if(ids.Count>1) {
                Status("检测到多个 CS2 实例，已跳过");
            } else using(Target g=Target.Open(ids[0],Config.GameName,false)) {
                if(g==null)Status("游戏身份无法核实，已跳过");
                else if(!skipped.Contains(g.Key)) {
                    int owner=0;
                    for(int n=0;n<3 && owner==0&&!g.Exited(0)&&!Paused;n++) {
                        try{owner=ParentIfPwa(g);}catch(ManagementException){}catch(UnauthorizedAccessException){}catch(COMException){}
                        if(owner==0)g.Exited(350);
                    }
                    if(owner==0) {
                        skipped.Add(g.Key);Status("未确认完美启动  ·  已跳过，保持原设置");
                    } else {
                        bool failed=false,multiple=false;
                        try {
                            if(!g.Exited(400)) {
                                while(!Paused && !g.Exited(0)) {
                                    if(Target.Find(Config.GameName).Count!=1){multiple=true;break;}
                                    if(!Apply(g,owner)){failed=!g.Exited(0);break;}
                                    if(g.Exited(1500))break;
                                }
                            }
                        } finally {
                            if(!Recover())throw new IOException("restore");
                        }
                        if(failed) {skipped.Add(g.Key);Status("进程状态发生变化或权限不足，已停止本次限核");}
                        if(multiple)Status("检测到多个 CS2 实例，已跳过");
                    }
                }
            }
            if(!Paused)Thread.Sleep(1400);
        }
        Status("已暂停  ·  核心已恢复");return 0;
    }
    // The shortcut starts in the interactive user's context. The elevated task has a
    // fixed --watch action and never launches an application in the user's profile.
    static int Launch() {
        try {
            if(!ArenaAlive(true)) {
                if(Config.Normalize(Config.Arena,true).Length==0)throw new FileNotFoundException("请打开 PWA Affinity，重新检测完美平台并保存。");
                var info=new ProcessStartInfo(Config.Arena){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(Config.Arena)};
#if LAB
                info.Arguments="controller";
#endif
                using(Process child=Process.Start(info)){}
                for(int tick=0;tick<100 && !ArenaAlive(true);tick++)Thread.Sleep(250);
                if(!ArenaAlive(true))throw new InvalidOperationException("没有检测到完美平台启动，限核工具未运行。");
            }
            if(Paused)return 0;
#if LAB
            using(var w=Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,"--watch"){UseShellExecute=false,CreateNoWindow=true})){}
            return 0;
#else
            dynamic svc=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));
            svc.Connect();
            dynamic task=svc.GetFolder(@"\").GetTask(Config.TaskName);
            dynamic def=task.Definition;
            if(def.Triggers.Count!=0||def.Actions.Count!=1 ||def.Actions[1].Type!=0 ||
               !Config.Same((string)def.Actions[1].Path,Config.Binary) || def.Actions[1].Arguments!="--watch")
                throw new InvalidOperationException("专用任务已改变，请用管理器重新启用。");
            if(!task.Enabled)return 0;
            task.Run(null);
            for(int tick=0;tick<30;tick++) {
                Thread.Sleep(150);
                if(task.State==4)return 0;
            }
            throw new InvalidOperationException("未能启动限核任务。请通过管理器检查运行状态。");
#endif
        }catch(System.ComponentModel.Win32Exception e) {
            if(e.NativeErrorCode==1223)return 0;
            System.Windows.Forms.MessageBox.Show(e.Message,Config.Entry);return 7;
        }catch(Exception e) {
            System.Windows.Forms.MessageBox.Show(e.Message,Config.Entry);return 8;
        }
    }
    [STAThread]
    static int Main(string[] args) {
        if(args.Length==1 && args[0]=="--launch") {
#if !LAB
            if(!Config.Same(Assembly.GetExecutingAssembly().Location,Config.Binary))return 2;
#endif
            return Launch();
        }
        if(args.Length!=1 || (args[0]!="--watch" && args[0]!="--restore"))return 1;
#if !LAB
        if(!Config.IsAdmin || !Config.Same(Assembly.GetExecutingAssembly().Location,Config.Binary))return 2;
#endif
        using(var mutex=new Mutex(false,@"Local\PwaAffinity_"+Config.UserSid+"_"+Path.GetFileNameWithoutExtension(Assembly.GetExecutingAssembly().Location))) {
            try {if(!mutex.WaitOne(0))return 3;}catch(AbandonedMutexException){}
            try{return Loop(args[0]=="--restore");}
            catch(Exception e) {
                try{Recover();Status("异常退出  ·  "+e.GetType().Name);}catch{}
                return 4;
            } finally {mutex.ReleaseMutex();}
        }
    }
}
