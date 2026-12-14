using System;
using System.Drawing;
using System.Windows.Forms;
using System.IO;

// Capture a task definition in memory. No task is registered or run.
class PreviewRoot {
    public dynamic Definition;
    public object RegisterTaskDefinition(string name,object definition,int mode,string user,object password,int type,object sddl) {
        if(name!=Config.TaskName || mode!=6 || password!=null || type!=3 || sddl!=null)throw new InvalidOperationException();
        Definition=definition;
        return this;
    }
}
class Preview {
    [STAThread] static int Main() {
        try {
            dynamic svc=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            svc.Connect();
            var record=new PreviewRoot();
            var preview=Setup.Register(svc,record);
            if(!Setup.Ours(preview) || record.Definition.Settings.ExecutionTimeLimit!="PT0S" ||
               record.Definition.Principal.RunLevel!=1 || record.Definition.Principal.LogonType!=3 ||
               record.Definition.Triggers.Count!=0)throw new InvalidOperationException("Task definition");
            Console.WriteLine("PASS: unregistered on-demand task");
            string test=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"shortcut-test.lnk");
            if(File.Exists(test))throw new IOException("temporary shortcut exists");
            try {
                Setup.WriteLink(test);
                if(!Setup.OurLink(test))throw new Exception("link failed");
                Console.WriteLine("PASS: temporary shortcut");
            } finally {if(Setup.OurLink(test))File.Delete(test);}
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using(var screen=new Manager()) {
                IntPtr h=screen.Handle;
                foreach(Control item in screen.Controls) {
                    h=item.Handle;
                    var path=item as TextBox;
                    if(path!=null)path.Text=Path.Combine("…","perfectworldarena",Config.ArenaName);
                    if(item.Bounds.Right>screen.ClientSize.Width || item.Bounds.Bottom>screen.ClientSize.Height)
                        throw new Exception("control bounds");
                }
                using(var bmp=new Bitmap(screen.ClientSize.Width,screen.ClientSize.Height))
                using(var tmp=new Bitmap(screen.Width,screen.Height)) {
                    screen.DrawToBitmap(tmp,new Rectangle(0,0,screen.Width,screen.Height));
                    using(var g=Graphics.FromImage(bmp)) {
                        int pad=(screen.Width-screen.ClientSize.Width)/2;
                        g.DrawImageUnscaled(tmp,-pad,-(screen.Height-screen.ClientSize.Height-pad));
                    }
                    bmp.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"preview.png"));
                }
            }
            Console.WriteLine("PASS: rendered anonymized UI preview");
            return 0;
        } catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
