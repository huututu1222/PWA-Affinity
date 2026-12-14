using System;
using System.IO;
using System.Diagnostics;
using System.Drawing;
using System.ComponentModel;
using System.Windows.Forms;
using System.Threading.Tasks;

internal sealed class Manager : Form
{
    static readonly Color Ink = Color.FromArgb(25,41,53);
    static readonly Color Muted = Color.FromArgb(84,102,119);
    static readonly Color Accent = Color.FromArgb(0,109,94);
    static readonly Color Border = Color.FromArgb(210,221,226);
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly ToolTip hints = new ToolTip();
    readonly CpuPlan plan;
    readonly TextBox path;
    readonly Button enable,pause,remove,detect,select;
    readonly Label status,details;
    bool busy;
    readonly float scale;
    int D(int px) {return (int)Math.Round(px*scale);}
    Rectangle Box(int x,int y,int w,int h) {return new Rectangle(D(x),D(y),D(w),D(h));}
    Label TextAt(string text,int x,int y,int w,int h,float pt,bool bold,Color color) {
        var label = new Label {
            Text=text,Bounds=Box(x,y,w,h),AutoEllipsis=true,UseMnemonic=false,
            TextAlign=ContentAlignment.MiddleLeft,ForeColor=color,
            Font=new Font("Microsoft YaHei UI",pt,bold?FontStyle.Bold:FontStyle.Regular)
        };
        Controls.Add(label);
        return label;
    }
    Button ActionAt(string text,int x,int y,int w,bool primary,EventHandler click) {
        var b=new Button {
            Text=text,Bounds=Box(x,y,w,36),FlatStyle=FlatStyle.Flat,
            BackColor=primary?Accent:Color.White,ForeColor=primary?Color.White:Ink,
            Cursor=Cursors.Hand,UseVisualStyleBackColor=false
        };
        b.FlatAppearance.BorderColor=primary?Accent:Border;
        b.Click+=click;
        Controls.Add(b);
        return b;
    }
    internal Manager() {
        Text="PWA Affinity";
        AutoScaleMode=AutoScaleMode.None;
        using(var g=CreateGraphics())scale=g.DpiX/96f;
        ClientSize=new Size(D(650),D(467));
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedDialog;
        ShowIcon=false;
        MaximizeBox=false;
        BackColor=Color.White;
        Font=new Font("Microsoft YaHei UI",9.5f);
        DoubleBuffered=true;
        plan=CpuPlan.Detect();

        TextAt("PWA Affinity",74,17,290,34,16,true,Ink);
        TextAt("完美世界竞技平台  /  CS2 自动限核",76,51,400,23,9,false,Muted);
        TextAt("v"+Config.Version,542,25,80,28,9,false,Muted).TextAlign=ContentAlignment.MiddleRight;

        TextAt("完美平台位置",28,95,235,26,10,true,Ink);
        path=new TextBox {
            Bounds=Box(37,134,371,27),ReadOnly=true,BackColor=Color.White,ForeColor=Ink,
            BorderStyle=BorderStyle.None,TabStop=false
        };
        Controls.Add(path);
        detect=ActionAt("重新检测",428,125,94,false,delegate{SetPath(Discovery.Find());RefreshStatus();});
        select=ActionAt("选择文件",530,125,92,false,delegate{Browse();});

        TextAt("核心分配",28,186,135,24,10,true,Ink);
        TextAt(plan.Description,165,186,457,24,9,false,Muted).TextAlign=ContentAlignment.MiddleRight;
        string selected=plan.Supported ? "平台   CPU "+CpuPlan.Ranges(plan.Platform) : "当前拓扑不支持自动限核";
        var selectedText=TextAt(selected,28,243,399,26,9,true,Accent);
        hints.SetToolTip(selectedText,selected);
        TextAt(plan.Supported ? "CS2   全部 "+CpuPlan.Count(plan.All)+" 个逻辑处理器" : "保持现状",431,243,191,26,9,false,Muted)
            .TextAlign=ContentAlignment.MiddleRight;

        status=TextAt("",28,292,594,28,10,true,Accent);
        details=TextAt("",28,323,594,27,9,false,Muted);
        enable=ActionAt("安装并启用",28,365,168,true,delegate{Act("--on");});
        pause=ActionAt("暂停并恢复",206,365,142,false,delegate{Act("--pause");});
        remove=ActionAt("卸载",522,365,100,false,delegate{Act("--remove");});
        TextAt("仅从专用桌面入口联动。关闭 CS2 后平台恢复原设置，完全退出平台后工具退出。",28,416,600,28,9,false,Muted);
        string saved=Config.Normalize(Config.ReadArena(),true);
        SetPath(saved.Length>0?saved:Discovery.Find());
        timer.Interval=2100;
        timer.Tick+=delegate{RefreshStatus();};
        timer.Start();
        RefreshStatus();
    }
    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        if(plan==null)return;
        var g=e.Graphics;
        using(var line=new Pen(Border))
        using(var teal=new SolidBrush(Accent))
        using(var gray=new SolidBrush(Color.FromArgb(219,230,233))) {
            for(int i=0;i<4;i++)g.FillRectangle(i==1?gray:teal,Box(29+(i%2)*18,30+(i/2)*18,15,15));
            g.DrawLine(line,D(28),D(86),D(622),D(86));
            g.DrawRectangle(line,Box(28,125,391,35));
            g.DrawLine(line,D(28),D(281),D(622),D(281));
            int count=CpuPlan.Count(plan.All);
            if(count==0){g.FillRectangle(gray,Box(28,220,594,15));return;}
            int j=0;
            for(int i=0;i<64;i++) {
                ulong bit=1UL<<i;
                if((plan.All&bit)==0)continue;
                int left=j*596/count,right=(j+1)*596/count;
                g.FillRectangle((plan.Platform&bit)!=0?teal:gray,Box(28+left,220,right-left-2,15));
                j++;
            }
        }
    }
    void SetPath(string file) {
        path.Text=file;
        hints.SetToolTip(path,file.Length>0?file:"点击“选择文件”定位平台");
        path.Select(path.Text.Length,0);
        path.ScrollToCaret();
    }
    void Browse() {
        using(var dialog=new OpenFileDialog {
            Filter="完美世界竞技平台|"+Config.ArenaName,Title="选择完美世界竞技平台程序",CheckFileExists=true
        }) {
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            string file=Config.Normalize(dialog.FileName,true);
            if(file.Length==0)MessageBox.Show(this,"请选择本地磁盘上的 "+Config.ArenaName,"平台位置");
            else SetPath(file);
            RefreshStatus();
        }
    }
    void RefreshStatus() {
        if(busy || IsDisposed)return;
        bool installed=File.Exists(Config.Binary);
        bool active=installed && Setup.Alive();
        bool paused=installed && File.Exists(Config.Halt);
        bool pending=installed && !active && File.Exists(Config.Journal);
        bool valid=Config.Normalize(path.Text,true).Length>0;
        bool changed=!Config.Same(path.Text,Config.ReadArena());
        bool link=false;
        string line="";
        try {
            link=installed && Setup.OurLink(Config.Link);
            if(active && File.Exists(Config.Status))line=File.ReadAllText(Config.Status);
        } catch(Exception) { }
        string state=!installed?"尚未安装":pending?"上次监视中断，请先点“暂停并恢复”":
            paused?"已暂停":active?(line.Length>21?line.Substring(21):"监视器启动中"):
            !link?"需要重建桌面入口":changed?"平台位置待保存":"已就绪，监视器未运行";
        status.Text=!plan.Supported?plan.Error:!valid?"未找到平台，请选择安装目录中的 "+Config.ArenaName:state;
        status.ForeColor=(!plan.Supported || !valid || pending)?Color.FromArgb(157,78,14):Accent;
        details.Text=active && line.Length>21 ? "最近变化    "+line.Substring(0,19):
            installed?"双击桌面“"+Config.Entry+"”启动。直接从 Steam 进入的对局会跳过。":
            "安装将创建专用桌面入口和按需任务。无需设置 Steam 或 CS2 路径。";
        enable.Text=!installed?"安装并启用":paused?"重新启用":changed?"保存平台位置":!link?"重建桌面入口":"修复或更新";
        enable.Enabled=plan.Supported && valid && !active && !pending;
        pause.Enabled=installed && (!paused || pending || active);
        remove.Enabled=installed;
        select.Enabled=detect.Enabled=!active;
    }
    static string Reason(int code) {
        switch(code) {
            case 10:return "请使用当前账户确认管理员权限。无法用其他账户代为安装。";
            case 12:return "同名的任务不属于本工具，已停止操作。";
            case 13:return "安装目录未通过验证，已保留现有文件。";
            case 14:return "平台文件不可用，请重新检测或选择。";
            case 15:return "当前 CPU 拓扑不支持自动限核。";
            case 16:return "请先暂停并恢复核心，再更新工具。";
            case 17:return "发现未完成的安装备份，请检查安装目录。";
            case 19:return "安装回退未完成，请检查安装目录与计划任务。";
            case 21:return "暂未恢复全部进程。请彻底退出平台后重试。";
            default:return "请检查 Windows 任务计划程序和安装权限。错误码 "+code;
        }
    }
    async void Act(string mode) {
        if(busy)return;
        if(mode=="--remove" && MessageBox.Show(this,"恢复核心，并删除本工具的快捷方式、任务和程序文件？",
            "卸载 PWA Affinity", MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
        busy=true;
        enable.Enabled=pause.Enabled=remove.Enabled=select.Enabled=detect.Enabled=false;
        status.Text="等待 Windows 确认权限…";
        try {
            string args=mode+" "+Config.UserSid;
            if(mode=="--on") {
                if(File.Exists(Config.Link)&&!Setup.OurLink(Config.Link))throw new IOException("已有同名桌面快捷方式，请先将它重命名。");
                string arena=Config.Normalize(path.Text,true);
                if(arena.Length==0)throw new IOException(Reason(14));
                args+=" \""+arena+"\"";
            }
            using(var p=Process.Start(new ProcessStartInfo(Application.ExecutablePath,args){
                Verb="runas",UseShellExecute=true,WindowStyle=ProcessWindowStyle.Hidden
            })) {
                await Task.Run(()=>p.WaitForExit());
                if(p.ExitCode!=0)throw new IOException(Reason(p.ExitCode));
            }
            if(mode=="--on")Setup.SyncLink(true);
            else if(mode=="--remove")Setup.SyncLink(false);
        } catch(Win32Exception e) {
            if(e.NativeErrorCode!=1223)MessageBox.Show(this,e.Message,"PWA Affinity");
        } catch(Exception e) { MessageBox.Show(this,e.Message,"PWA Affinity",MessageBoxButtons.OK,MessageBoxIcon.Warning); }
        finally { busy=false;RefreshStatus(); }
    }
    protected override void OnFormClosing(FormClosingEventArgs e) {
        if(busy && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;
        base.OnFormClosing(e);
    }
    protected override void Dispose(bool disposing) {
        if(disposing){timer.Dispose();hints.Dispose();}
        base.Dispose(disposing);
    }
    [STAThread] static int Main(string[] args) {
        if(args.Length==3 && args[0]=="--on")return Setup.Change(args[0],args[1],args[2]);
        if(args.Length==2 && (args[0]=="--pause" || args[0]=="--remove"))return Setup.Change(args[0],args[1],"");
        if(args.Length!=0)return 1;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Manager());
        return 0;
    }
}
