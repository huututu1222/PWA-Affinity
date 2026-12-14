using System;
using System.IO;
using System.Collections.Generic;

static class Checks
{
    static int count;
    static void Test(bool ok, string label) {
        if(!ok)throw new Exception(label);
        ++count;
        Console.WriteLine("PASS "+label);
    }
    static Core[] Physical(int n, bool smt) {
        var list=new List<Core>();
        for(int i=0;i<n;i++) list.Add(new Core((1UL<<i) | (smt?(1UL<<(i+n)):0UL),0));
        return list.ToArray();
    }
    [STAThread] static int Main() {
        try {
            var pc=CpuPlan.Detect();
            Console.WriteLine("System: "+pc.Description+", logical "+CpuPlan.Count(pc.All)+", platform "+CpuPlan.Ranges(pc.Platform));
            if(pc.Supported)Test(pc.Platform!=0 && pc.All!=pc.Platform && (pc.Platform & ~pc.All)==0,"real machine plan");
            var plan=CpuPlan.Create(new[]{new Core(0x11,0),new Core(2,8),new Core(0x44,0),new Core(8,8)},1,6);
            Test(plan.Mixed && plan.Platform==0x55 && plan.All==0x5f,"interleaved hybrid, whole cores");
            plan=CpuPlan.Create(new[]{new Core(8,2),new Core(2,1),new Core(4,3),new Core(1,3)},1,4);
            Test(plan.Mixed && plan.Platform==10,"three classes, nonzero efficiency");
            plan=CpuPlan.Create(Physical(6,true),1,12);
            Test(!plan.Mixed && plan.Platform==0xc30 && plan.Selected==2,"6 cores + non-adjacent SMT");
            plan=CpuPlan.Create(Physical(8,false),1,8);
            Test(!plan.Mixed && plan.Platform==0xe0 && plan.Selected==3,"8 uniform cores");
            plan=CpuPlan.Create(Physical(4,false),1,4);
            Test(plan.Platform==12 && plan.Selected==2,"4 uniform cores");
            plan=CpuPlan.Create(Physical(32,true),1,64);
            Test(plan.All==ulong.MaxValue && plan.Selected==11 && (plan.Platform&(1UL<<63))!=0,"unsigned 64th bit");
            Test(CpuPlan.Ranges(ulong.MaxValue)=="0–63" && CpuPlan.Ranges(0x27)=="0–2, 5","range display");
            Test(!CpuPlan.Create(Physical(2,true),1,4).Supported,"skip small CPU");
            Test(!CpuPlan.Create(Physical(8,true),2,16).Supported,"skip multiple groups");
            Test(!CpuPlan.Create(Physical(8,true),1,65).Supported,"skip oversized group");
            Test(!CpuPlan.Create(Physical(4,true),1,7).Supported,"skip incomplete topology");
            Test(!CpuPlan.Create(new[]{new Core(3,0),new Core(2,8),new Core(4,0),new Core(8,8)},1,4).Supported,"reject overlap");
            Test(!CpuPlan.Create(new[]{new Core(1,0),new Core(2,8),new Core(4,8),new Core(8,8)},1,4).Supported,"skip one efficient core");
            Test(Watcher.HasMarker("cs2.exe -perfectworld \"-pwa\"") && Watcher.HasMarker("\"x y.exe\" -PWA"),"exact marker");
            Test(!Watcher.HasMarker("cs2.exe -perfectworld") && !Watcher.HasMarker("cs2.exe -pwaExtra") &&
                 !Watcher.HasMarker("cs2.exe \"payload -pwa text\"") && !Watcher.HasMarker(null),"reject lookalike markers");
            string sample=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"folder, 2",Config.ArenaName);
            Test(Discovery.IconPath("\""+sample+"\",-1")==sample && Config.Normalize(sample,false)==sample,"registry display icon with spaces and comma");
            Test(Config.Normalize(Config.ArenaName,false)=="" && Config.Normalize(@"\\server\share\"+Config.ArenaName,false)=="" &&
                 Config.Normalize(sample+".bak",false)=="" && Config.Normalize(sample+":test",false)=="","reject mismatched paths");
            string found=Discovery.Find();
            Console.WriteLine("Existing platform detected: "+(found.Length>0));
            Test(found.Length==0 || Config.Normalize(found,true)==found,"discovery returns only a valid local file");
            Console.WriteLine("PASS: "+count+" checks");
            return 0;
        } catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
