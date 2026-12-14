using System;
using System.IO;
using System.Diagnostics;
using System.Security.Principal;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Text;
using Microsoft.Win32.SafeHandles;

// Every affinity read and write uses an open process handle. Reopening for write
// additionally checks the canonical image path and creation time.
internal sealed class Target : IDisposable
{
    [DllImport("kernel32.dll",SetLastError=true)] static extern SafeWaitHandle OpenProcess(uint rights,bool inherit,int id);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool QueryFullProcessImageName(SafeWaitHandle h,int flags,StringBuilder path,ref int len);
    [DllImport("kernel32.dll")] static extern bool GetProcessTimes(SafeWaitHandle h,out long start,out long end,out long kernel,out long user);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetProcessAffinityMask(SafeWaitHandle h,out UIntPtr mask,out UIntPtr system);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetProcessAffinityMask(SafeWaitHandle h,UIntPtr mask);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(SafeWaitHandle h,uint milliseconds);
    [DllImport("kernel32.dll")] static extern bool ProcessIdToSessionId(int pid,out int sid);
    [DllImport("kernel32.dll",SetLastError=true)] static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags,uint pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)] static extern bool Process32FirstW(SafeFileHandle h,ref Entry entry);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)] static extern bool Process32NextW(SafeFileHandle h,ref Entry entry);
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool OpenProcessToken(SafeWaitHandle h,uint flags,out SafeWaitHandle token);

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Entry {
        public uint size,count;
        public int pid;
        public UIntPtr heap;
        public uint module,threads,parent;
        public int priority;
        public uint flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string name;
    }
    static readonly int session=Process.GetCurrentProcess().SessionId;
    internal static ulong All;
    SafeWaitHandle handle;
    public int Id;
    public long Birth;
    public string Image;
    public string Key {get{return Id+"|"+Birth;}}
    public bool Exited(int timeout) {return WaitForSingleObject(handle,(uint)timeout)!=258;}
    public void Dispose(){if(handle!=null) handle.Dispose();}
    public ulong Mask {
        get {
            UIntPtr m,s;
            if(!GetProcessAffinityMask(handle,out m,out s) || s.ToUInt64()!=All) return 0;
            return m.ToUInt64();
        }
    }
    public bool Set(ulong mask) {
        if(mask==0 || (mask&~All)!=0 || Exited(0))return false;
        return SetProcessAffinityMask(handle,new UIntPtr(mask)) && Mask==mask;
    }
    static bool SameUser(SafeWaitHandle h) {
        SafeWaitHandle token;
        if(!OpenProcessToken(h,8,out token))return false;
        using(token)
        using(var identity=new WindowsIdentity(token.DangerousGetHandle())) {
            return identity.User!=null && identity.User.Value==Config.UserSid;
        }
    }
    // The unprivileged shortcut can observe an elevated platform without
    // needing access to its token. The worker always checks user identity.
    internal static bool VisibleForLaunch(int id,string expected) {
        int sid;
        if(id<=0 || !ProcessIdToSessionId(id,out sid) || sid!=session)return false;
        using(var h=OpenProcess(0x1000u,false,id)) {
            if(h.IsInvalid)return false;
            int n=32768;
            var buf=new StringBuilder(n);
            return QueryFullProcessImageName(h,0,buf,ref n) && Config.Same(buf.ToString(),expected);
        }
    }
    public static Target Open(int id,string expected,bool writable) {
        int sid;
        if(id<=0 || !ProcessIdToSessionId(id,out sid) || sid!=session)return null;
        SafeWaitHandle h=OpenProcess(0x101000u | (writable ? 0x0200u : 0u),false,id);
        if(h.IsInvalid){h.Dispose();return null;}
        try {
            long b,z,k,u; int n=32768;
            StringBuilder buf=new StringBuilder(n);
            if(!QueryFullProcessImageName(h,0,buf,ref n))return null;
            string image=buf.ToString();
            // A name alone is only acceptable for discovering a read-only game candidate.
            bool candidate=!writable && expected==Config.GameName;
            if(!Config.Same(candidate ? Path.GetFileName(image) : image,expected) ||
               !GetProcessTimes(h,out b,out z,out k,out u) || WaitForSingleObject(h,0)!=258 ||
               !SameUser(h))return null;
            var target=new Target{Id=id, Birth=b, Image=image, handle=h};
            h=null;
            return target;
        } finally {if(h!=null)h.Dispose();}
    }
    public static List<int> Find(string path) {
        List<int> ids=new List<int>();
        string name=Path.GetFileName(path);
        using(var h=CreateToolhelp32Snapshot(2,0)) {
            Entry e=new Entry{size=(uint)Marshal.SizeOf(typeof(Entry))};
            if(h.IsInvalid || !Process32FirstW(h,ref e))throw new IOException("process snapshot");
            do {
                int sid;
                if(Config.Same(e.name,name) && ProcessIdToSessionId(e.pid,out sid) && sid==session)ids.Add(e.pid);
            } while(Process32NextW(h,ref e));
            if(Marshal.GetLastWin32Error()!=18)throw new IOException("partial process snapshot");
        }
        return ids;
    }
}
