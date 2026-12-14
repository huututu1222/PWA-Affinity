using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

// Tiny benign processes with no dependency on the actual platform or game.
class Stub
{
    static void Main(string[] args)
    {
        string dir=AppDomain.CurrentDomain.BaseDirectory;
        string request=Path.Combine(dir,"request-"+Process.GetCurrentProcess().Id);
        var timer=Stopwatch.StartNew();
        bool controller=args.Length>0 && args[0]=="controller";
        while(timer.Elapsed.TotalSeconds<155) {
            if(controller && File.Exists(request)) {
                string kind=File.ReadAllText(request);
                string file=kind=="sub"?"ArenaStub.exe":"GameStub.exe";
                string flags=kind=="valid"?"-pwa -perfectworld":kind=="sub"?"sub":"-perfectworld -pwaExtra";
                using(var child=Process.Start(new ProcessStartInfo(Path.Combine(dir,file),flags){
                    UseShellExecute=false,CreateNoWindow=true
                })) {
                    File.Delete(request);
                    File.WriteAllText(request+".out",child.Id.ToString());
                }
            }
            Thread.Sleep(controller?40:200);
        }
    }
}
