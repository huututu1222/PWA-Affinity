using System;
using System.Diagnostics;
using System.IO;
using System.Collections.Generic;
using System.Threading;

static class Integration
{
    static readonly string dir=AppDomain.CurrentDomain.BaseDirectory;
    static readonly List<Process> owned=new List<Process>();
    static Process arena,custom;
    static ulong all,small,initial;
    static int passed;
    static string Here(string name){return Path.Combine(dir,name);}
    static string State(){
        try{return File.Exists(Config.Status)?File.ReadAllText(Config.Status):"";}catch(IOException){return "";}
    }
    static void Wait(Func<bool> check,string description) {
        var sw=Stopwatch.StartNew();
        while(sw.Elapsed.TotalSeconds<11) {
            if(check()) {
                if(description!=null){Console.WriteLine("PASS "+description);passed++;}
                return;
            }
            Thread.Sleep(110);
        }
        throw new TimeoutException(description+" / "+State());
    }
    static Process Own(Process p,string name) {
        if(!Config.Same(p.MainModule.FileName,Here(name+".exe")))throw new Exception("unexpected fixture");
        owned.Add(p);
        return p;
    }
    static Process New(string name,string args) {
        var p=Process.Start(new ProcessStartInfo(Here(name+".exe"),args){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=dir
        });
        owned.Add(p);
        return p;
    }
    static void End(Process p) {
        if(p==null||p.HasExited)return;
        if(!owned.Contains(p))throw new Exception("foreign process");
        if(!Config.Same(Path.GetDirectoryName(p.MainModule.FileName),dir.TrimEnd('\\')))throw new Exception("unrelated image");
        p.Kill();
        if(!p.WaitForExit(4000))throw new Exception("fixture exit");
    }
    static Process Child(string kind) {
        string request=Here("request-"+arena.Id);
        string reply=request+".out";
        if(File.Exists(reply))File.Delete(reply);
        File.WriteAllText(request+".new",kind);
        File.Move(request+".new",request);
        Wait(()=>File.Exists(reply)&&new FileInfo(reply).Length>0,null);
        return Own(Process.GetProcessById(Int32.Parse(File.ReadAllText(reply))),kind=="sub"?"ArenaStub":"GameStub");
    }
    static bool At(Process p,ulong mask) {
        if(p.HasExited)return false;
        p.Refresh();
        return unchecked((ulong)p.ProcessorAffinity.ToInt64())==mask;
    }
    static bool Normal(){return At(arena,all)&&At(custom,initial);}
    static Process Watch() {
        if(File.Exists(Config.Halt))File.Delete(Config.Halt);
        return New("LabWatcher","--watch");
    }
    static List<Process> Find(string name) {
        var matches=new List<Process>();
        foreach(var p in Process.GetProcessesByName(name)) {
            try {if(!p.HasExited && Config.Same(p.MainModule.FileName,Here(name+".exe")))matches.Add(p);}
            catch(InvalidOperationException){}
        }
        return matches;
    }
    static int Main() {
        try {
            var plan=CpuPlan.Detect();
            if(!plan.Supported){Console.WriteLine("SKIP unsupported host: "+plan.Error);return 0;}
            if(!At(Process.GetCurrentProcess(),plan.All)){Console.WriteLine("SKIP runner has limited affinity");return 0;}
            foreach(string name in new[]{"LabWatcher","ArenaStub","GameStub"})
                if(Process.GetProcessesByName(name).Length>0)throw new Exception("fixture name in use");
            all=plan.All;
            small=plan.Platform;
            initial=all^(all&(~all+1UL));
            if(initial==small)initial=all^small;
            arena=New("ArenaStub","controller");
            custom=New("ArenaStub","sub");
            custom.ProcessorAffinity=new IntPtr(unchecked((long)initial));
            var watch=Watch();
            Wait(()=>!watch.HasExited && State().Contains("待机中") && Normal(),"idle platform");
            for(int i=0;i<3;i++) {
                var test=i==0?New("GameStub","-steam"):i==1?New("GameStub","-pwa"):Child("inexact");
                Wait(()=>State().Contains("已跳过")&&Normal()&&At(test,all),
                    new[]{"Steam-like launch","wrong parent with exact marker","platform with inexact marker"}[i]);
                End(test);
                Wait(()=>State().Contains("待机中"),null);
            }
            var game=Child("valid");
            Wait(()=>At(arena,small) && At(custom,small) && At(game,all) && File.Exists(Config.Journal),"platform limited, game unrestricted, originals saved");
            var inherited=Child("sub");
            Wait(()=>At(inherited,small),"child inherits limit");
            var late=New("ArenaStub","sub");
            Wait(()=>At(late,small),"late child receives limit");
            End(game);
            Wait(()=>Normal()&&At(inherited,all)&&At(late,all)&&!File.Exists(Config.Journal),"restoration including original custom mask and late children");
            game=Child("valid");
            Wait(()=>At(arena,small)&&At(game,all),"second match");
            File.WriteAllText(Config.Halt,"pause");
            Wait(()=>watch.HasExited && Normal() && At(game,all),"pause restores while game is running");
            watch=Watch();
            Wait(()=>At(arena,small)&&At(game,all),"resume with active game");
            End(watch);
            End(game);
            if(!File.Exists(Config.Journal))throw new Exception("missing journal");
            game=Child("valid");
            if(!At(game,small))throw new Exception("fixture did not inherit");
            watch=Watch();
            Wait(()=>At(game,all)&&At(arena,small),"interruption recovery, immediately relaunched game corrected");
            End(watch);
            End(game);
            var other=New("GameStub","-steam");
            watch=Watch();
            Wait(()=>Normal() && At(other,all)&&!File.Exists(Config.Journal),"recovery with unrelated game");
            End(inherited);End(custom);End(late);End(arena);
            Wait(()=>watch.HasExited&&State().Contains("完美已退出")&&At(other,all),"fully exiting platform ends worker");
            End(other);

            var launcher=New("LabWatcher","--launch");
            Wait(()=>launcher.HasExited && Find("ArenaStub").Count==1 && Find("LabWatcher").Count==1 && State().Contains("待机中"),"dedicated entry");
            arena=Own(Find("ArenaStub")[0],"ArenaStub");
            watch=Own(Find("LabWatcher")[0],"LabWatcher");
            launcher=New("LabWatcher","--launch");
            Wait(()=>launcher.HasExited && Find("ArenaStub").Count==1 && Find("LabWatcher").Count==1,"repeat entry leaves one worker");
            game=Child("valid");
            Wait(()=>At(arena,small)&&At(game,all),"game from dedicated entry");
            var extra=New("GameStub","-steam");
            Wait(()=>At(arena,all)&&At(extra,all)&&State().Contains("多个 CS2"),"multiple games cancel platform limit");
            End(extra);
            Wait(()=>At(arena,small),"sole verified game resumes");
            End(game);
            Wait(()=>At(arena,all),"game exit after dedicated entry");
            End(arena);
            Wait(()=>watch.HasExited,"worker exits with platform");
            var direct=New("ArenaStub","controller");
            Thread.Sleep(2000);
            Wait(()=>At(direct,all)&&Find("LabWatcher").Count==0,"direct platform entry runs alone");
            End(direct);
            Console.WriteLine("PASS: "+passed+" integration checks");
            return 0;
        } catch(Exception e){Console.Error.WriteLine(e);return 1;}
        finally {
            for(int i=owned.Count-1;i>=0;i--) {
                try {End(owned[i]);}catch(InvalidOperationException){}
                owned[i].Dispose();
            }
        }
    }
}
