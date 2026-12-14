#if INSTALLER_TEST
using System;
using System.IO;

// Only use in-memory task definitions. Nothing is registered on this computer.
internal sealed class StubTask {
    public dynamic Definition;
    public bool Enabled {get;set;}
}
internal sealed class StubRoot {
    public StubTask Task;
    public bool FailOnce;
    public StubTask GetTask(string name) {
        if(name!=Config.TaskName)throw new Exception("unexpected task");
        return Task;
    }
    public void DeleteTask(string name,int flags) {
        if(name!=Config.TaskName || flags!=0)throw new Exception("unexpected deletion");
        Task=null;
    }
    public StubTask RegisterTaskDefinition(string name,object definition,int flags,string user,object password,int type,object sddl) {
        if(name!=Config.TaskName || flags!=6 || password!=null || type!=3 || sddl!=null)throw new Exception("invalid registration");
        if(FailOnce){FailOnce=false;throw new IOException("simulated registration failure");}
        Task=new StubTask{Definition=definition,Enabled=true};
        return Task;
    }
}
internal static class Installer {
    static void Check(bool condition,string test) {
        if(!condition)throw new Exception(test);
        Console.WriteLine("PASS "+test);
    }
    [STAThread]
    static int Main() {
        try {
            if(!CpuPlan.Detect().Supported){Console.WriteLine("SKIP host lacks supported topology");return 0;}
            var root=new StubRoot();
            dynamic scheduler=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));
            scheduler.Connect();
            Directory.CreateDirectory(Config.Fixture);
            string path=Path.Combine(Config.Fixture,Config.ArenaName);
            string second=Path.Combine(Directory.CreateDirectory(Path.Combine(Config.Fixture,"new")).FullName,Config.ArenaName);
            File.WriteAllText(path,"fixture");
            File.WriteAllText(second,"fixture");
            Check(Setup.ApplyChange("--on",path+".missing",scheduler,root)==14 && !Directory.Exists(Config.Home),"reject a nonexistent platform file");
            root.FailOnce=true;
            int rollback=Setup.ApplyChange("--on",path,scheduler,root);
            Check(rollback==18 && !Directory.Exists(Config.Home) && root.Task==null,"roll back a failed first install, code "+rollback);
            int code=Setup.ApplyChange("--on",path,scheduler,root);
            Check(code==0 && Setup.SameBinary() && Config.ReadArena()==path && Setup.Ours(root.Task),"worker installed and task captured, code "+code);
            Setup.SyncLink(true);
            Check(Setup.OurLink(Config.Link),"dedicated shortcut created in fixture");
            Check(Setup.ApplyChange("--pause","",scheduler,root)==0 && !root.Task.Enabled && File.Exists(Config.Halt),"pause disables task");
            Check(Setup.ApplyChange("--on",path,scheduler,root)==0 && root.Task.Enabled && !File.Exists(Config.Halt),"re-enable");
            root.FailOnce=true;
            Check(Setup.ApplyChange("--on",second,scheduler,root)==18 && Config.ReadArena()==path && root.Task.Enabled && Setup.SameBinary(),"roll back a failed reconfiguration");
            Check(Setup.ApplyChange("--on",second,scheduler,root)==0 && Config.ReadArena()==second,"platform relocation");
            File.WriteAllText(Config.Binary,"old fixture");
            Check(Setup.ApplyChange("--on",second,scheduler,root)==0 && Setup.SameBinary(),"replace previous worker");
            Setup.SyncLink(true);
            root.Task.Definition.Actions[1].Arguments="foreign";
            Check(Setup.ApplyChange("--remove","",scheduler,root)==12 && File.Exists(Config.Binary),"leave unrelated task untouched");
            root.Task.Definition.Actions[1].Arguments="--watch";
            Check(Setup.ApplyChange("--remove","",scheduler,root)==0 && root.Task==null && !Directory.Exists(Config.Home),"uninstall fixture");
            Setup.SyncLink(false);
            Check(!File.Exists(Config.Link),"remove just the dedicated shortcut");
            File.Delete(path);
            File.Delete(second);
            Directory.Delete(Path.GetDirectoryName(second),false);
            Directory.Delete(Config.Fixture,false);
            Console.WriteLine("PASS: 12 setup checks");
            return 0;
        } catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
#endif
