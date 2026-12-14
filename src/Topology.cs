using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

// Every record represents a whole physical core, including SMT siblings.
internal struct Core
{
    internal readonly ulong Bits;
    internal readonly byte Class;
    internal Core(ulong bits, byte efficiency) { Bits = bits; Class = efficiency; }
}

internal sealed class CpuPlan
{
    internal ulong All, Platform;
    internal int Cores, Selected;
    internal bool Mixed;
    internal string Error;
    internal bool Supported { get { return Platform != 0 && Error == null; } }
    internal string Mode {
        get { return Mixed ? "优先能效核心" : "同构核心自动分配"; }
    }
    internal string Description {
        get {
            if (!Supported) return Error;
            return Mode + "    ·    选用 " + Selected + " / " + Cores + " 个物理核心";
        }
    }

    [DllImport("kernel32.dll")] private static extern ushort GetActiveProcessorGroupCount();
    [DllImport("kernel32.dll")] private static extern uint GetActiveProcessorCount(ushort group);
    [DllImport("kernel32.dll", SetLastError=true)]
    private static extern bool GetLogicalProcessorInformationEx(int relation, IntPtr buffer, ref int size);

    internal static int Count(ulong bits)
    {
        int n = 0;
        while (bits != 0) { bits &= bits-1; ++n; }
        return n;
    }
    internal static string Ranges(ulong bits)
    {
        var values = new List<string>();
        for (int i=0; i<64; ++i) {
            if ((bits & (1UL << i)) == 0) continue;
            int start = i;
            while (i<63 && (bits & (1UL << (i+1))) != 0) ++i;
            values.Add(start == i ? i.ToString() : start + "–" + i);
        }
        return String.Join(", ", values);
    }
    private static int First(ulong x)
    {
        for (int i=0; i<64; ++i) if ((x & (1UL<<i)) != 0) return i;
        return 64;
    }
    private static CpuPlan Skip(string why) { return new CpuPlan { Error=why }; }

    internal static CpuPlan Create(IEnumerable<Core> input, int groups, int logical)
    {
        if (groups != 1 || logical > 64) return Skip("暂不支持多个处理器组，已跳过限核");
        var cores = new List<Core>(input);
        var plan = new CpuPlan { Cores=cores.Count };
        int maxClass = -1, minClass = 256;
        foreach (Core core in cores) {
            if (core.Bits == 0 || (core.Bits & plan.All) != 0) return Skip("处理器拓扑不完整或冲突");
            plan.All |= core.Bits;
            maxClass = Math.Max(maxClass, (int)core.Class);
            minClass = Math.Min(minClass, (int)core.Class);
        }
        if (Count(plan.All) != logical || logical < 1) return Skip("处理器数量发生变化，请重试");
        if (cores.Count < 4) return Skip("物理核心不足 4 个，已跳过限核");

        // Lower EfficiencyClass indicates higher efficiency. Never split a core.
        plan.Mixed = maxClass != minClass;
        cores.Sort((a,b) => First(a.Bits).CompareTo(First(b.Bits)));
        int take = Math.Max(2, (cores.Count + 2) / 3);
        for (int i=0; i<cores.Count; ++i) {
            if (plan.Mixed ? cores[i].Class < maxClass : i >= cores.Count-take) {
                plan.Platform |= cores[i].Bits;
                ++plan.Selected;
            }
        }
        if (plan.Selected < 2 || plan.Platform == plan.All) return Skip("可分配的独立核心不足，已跳过限核");
        return plan;
    }

    internal static CpuPlan Detect()
    {
        if (IntPtr.Size != 8) return Skip("请使用 64 位 Windows");
        try {
            int groups = GetActiveProcessorGroupCount();
            if (groups != 1) return Skip("暂不支持多个处理器组，已跳过限核");
            int n = 0;
            GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref n); // RelationProcessorCore
            if (n < 48 || n > 1024*1024) return Skip("无法读取处理器信息");
            IntPtr buf = Marshal.AllocHGlobal(n);
            try {
                if (!GetLogicalProcessorInformationEx(0, buf, ref n)) return Skip("读取拓扑失败，请重试");
                var cores = new List<Core>();
                for (int o=0; o<n;) {
                    if (o+48 > n || Marshal.ReadInt32(buf,o) != 0) return Skip("处理器记录格式不支持");
                    int size = Marshal.ReadInt32(buf,o+4);
                    if (size < 48 || size > n-o || Marshal.ReadInt16(buf,o+30) != 1 ||
                        Marshal.ReadInt16(buf,o+40) != 0) return Skip("处理器组布局不支持");
                    cores.Add(new Core(unchecked((ulong)Marshal.ReadInt64(buf,o+32)), Marshal.ReadByte(buf,o+9)));
                    o += size;
                }
                return Create(cores, groups, (int)GetActiveProcessorCount(0));
            } finally { Marshal.FreeHGlobal(buf); }
        } catch (Exception) { return Skip("Windows 未能提供处理器拓扑，已跳过限核"); }
    }
}
