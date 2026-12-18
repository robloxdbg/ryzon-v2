                                                                                                                               
                                                                                                                                
                                                                                                                              
                                                                                                             
                                                                                                                                         
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class RyzonxPlayerBeta
{
    const string Source = "roblox.com";
    const int MinimumPatches = 9;                                                                                                          
    const int WatchSeconds = 120;

    [StructLayout(LayoutKind.Sequential)]
    struct STARTUPINFO { public int cb; public string lpReserved, lpDesktop, lpTitle; public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags; public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError; }
    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
    [StructLayout(LayoutKind.Sequential)]
    struct MEMORY_BASIC_INFORMATION { public IntPtr BaseAddress, AllocationBase; public uint AllocationProtect; public IntPtr RegionSize; public uint State, Protect, Type; }
    [StructLayout(LayoutKind.Sequential)]
    struct SYSTEM_INFO { public ushort wProcessorArchitecture, wReserved; public uint dwPageSize; public IntPtr lpMinimumApplicationAddress, lpMaximumApplicationAddress, dwActiveProcessorMask; public uint dwNumberOfProcessors, dwProcessorType, dwAllocationGranularity; public ushort wProcessorLevel, wProcessorRevision; }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcessW(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string cwd, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll")] static extern uint ResumeThread(IntPtr t);
    [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr p, IntPtr a, byte[] b, IntPtr n, out IntPtr read);
    [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr p, IntPtr a, byte[] b, IntPtr n, out IntPtr written);
    [DllImport("kernel32.dll")] static extern bool VirtualProtectEx(IntPtr p, IntPtr a, IntPtr n, uint prot, out uint old);
    [DllImport("kernel32.dll")] static extern IntPtr VirtualQueryEx(IntPtr p, IntPtr a, out MEMORY_BASIC_INFORMATION m, IntPtr len);
    [DllImport("kernel32.dll")] static extern void GetSystemInfo(out SYSTEM_INFO si);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("ntdll.dll")] static extern int NtSuspendProcess(IntPtr p);
    [DllImport("ntdll.dll")] static extern int NtResumeProcess(IntPtr p);

    static string logPath;
    static void Log(string line)
    {
        try { File.AppendAllText(logPath, DateTime.Now.ToString("HH:mm:ss.fff") + " " + line + Environment.NewLine); } catch (Exception) { }
    }

    static byte[] Wide(string s) { return Encoding.Unicode.GetBytes(s); }
    static byte[] Ascii(string s) { return Encoding.ASCII.GetBytes(s); }

                                                                                      
    static byte[][][] Pairs(string domain, int mask)
    {
        System.Collections.Generic.List<byte[][]> list = new System.Collections.Generic.List<byte[][]>();
        if ((mask & 1) != 0) list.Add(new byte[][] { Ascii(Source), Ascii(domain) });
        if ((mask & 2) != 0) list.Add(new byte[][] { Wide(Source), Wide(domain) });
        if ((mask & 4) != 0) { list.Add(new byte[][] { Ascii("ROBLOX_singletonMutex"), Ascii("RYZONX_singletonMutex") }); list.Add(new byte[][] { Ascii("ROBLOX_singletonEvent"), Ascii("RYZONX_singletonEvent") }); }
        if ((mask & 8) != 0) { list.Add(new byte[][] { Wide("ROBLOX_singletonMutex"), Wide("RYZONX_singletonMutex") }); list.Add(new byte[][] { Wide("ROBLOX_singletonEvent"), Wide("RYZONX_singletonEvent") }); }
        return list.ToArray();
    }

    static int IndexOf(byte[] hay, int count, byte[] needle, int from)
    {
        byte first = needle[0];
        int last = count - needle.Length;
        for (int i = from; i <= last; i++)
        {
            if (hay[i] != first) continue;
            int j = 1;
            while (j < needle.Length && hay[i + j] == needle[j]) j++;
            if (j == needle.Length) return i;
        }
        return -1;
    }

                                                                                                                    
    static int Pass(IntPtr process, byte[][][] pairs, out int total)
    {
        SYSTEM_INFO si; GetSystemInfo(out si);
        long addr = si.lpMinimumApplicationAddress.ToInt64(), max = si.lpMaximumApplicationAddress.ToInt64();
        int hostHits = 0; total = 0;
        byte[] buf = new byte[1 << 20];
        while (addr < max)
        {
            MEMORY_BASIC_INFORMATION mbi;
            if (VirtualQueryEx(process, new IntPtr(addr), out mbi, new IntPtr(Marshal.SizeOf(typeof(MEMORY_BASIC_INFORMATION)))) == IntPtr.Zero) break;
            long size = mbi.RegionSize.ToInt64();
            bool readable = mbi.State == 0x1000 && (mbi.Protect & 0x100) == 0 && (mbi.Protect & 0x01) == 0;                                      
            if (readable)
            {
                for (long off = 0; off < size; off += buf.Length - 64)
                {
                    int want = (int)Math.Min(buf.Length, size - off);
                    IntPtr read;
                    if (!ReadProcessMemory(process, new IntPtr(addr + off), buf, new IntPtr(want), out read)) break;
                    int n = read.ToInt32();
                    for (int p = 0; p < pairs.Length; p++)
                    {
                        int at = IndexOf(buf, n, pairs[p][0], 0);
                        while (at >= 0)
                        {
                            IntPtr target = new IntPtr(addr + off + at), done;
                            uint old = 0;
                            bool changed = VirtualProtectEx(process, target, new IntPtr(pairs[p][1].Length), 0x40, out old);                          
                            if (WriteProcessMemory(process, target, pairs[p][1], new IntPtr(pairs[p][1].Length), out done))
                            {
                                total++;
                                if (pairs[p][0].Length <= 2 * Source.Length) hostHits++;
                            }
                            if (changed) { uint ignored; VirtualProtectEx(process, target, new IntPtr(pairs[p][1].Length), old, out ignored); }
                            at = IndexOf(buf, n, pairs[p][0], at + pairs[p][0].Length);
                        }
                    }
                    if (off + want >= size) break;
                }
            }
            long next = addr + size;
            if (next <= addr) break;
            addr = next;
        }
        return hostHits;
    }

    [STAThread]
    static int Main(string[] args)
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        string logDir = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? dir, "Ryzon");
        try { Directory.CreateDirectory(logDir); } catch (Exception) { }
        logPath = Path.Combine(logDir, "shim.log");

        string domain = "ryzonx.xyz";
        try { string f = Path.Combine(dir, "RyzonDomain.txt"); if (File.Exists(f)) domain = File.ReadAllText(f).Trim(); } catch (Exception) { }
        if (domain.Length != Source.Length) { Log("domain '" + domain + "' must be " + Source.Length + " characters"); return 2; }

        string engine = Path.Combine(dir, "RobloxPlayerBeta.exe");
        if (!File.Exists(engine)) { Log("missing " + engine); return 3; }

                                                                                                                   
        string line = Environment.CommandLine, rest;
        if (line.StartsWith("\"")) { int q = line.IndexOf('"', 1); rest = q < 0 ? "" : line.Substring(q + 1); }
        else { int sp = line.IndexOf(' '); rest = sp < 0 ? "" : line.Substring(sp); }
        StringBuilder cmd = new StringBuilder("\"" + engine + "\"" + rest);
        Log("starting Player with supplied launch arguments");

        STARTUPINFO si = new STARTUPINFO(); si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
        PROCESS_INFORMATION pi;
        if (!CreateProcessW(null, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x4                     , IntPtr.Zero, dir, ref si, out pi))
        { Log("CreateProcess failed: " + Marshal.GetLastWin32Error()); return 4; }

        int mask = 5;                                                                                                                                      
        try { string m = Environment.GetEnvironmentVariable("RYZON_PATCH_MASK"); if (!string.IsNullOrEmpty(m)) mask = int.Parse(m); } catch (Exception) { }
        byte[][][] pairs = Pairs(domain, mask);
        Log("mask " + mask);
        int total, hits = Pass(pi.hProcess, pairs, out total);
        Log("initial pass: " + hits + " host string(s), " + total + " total");
        ResumeThread(pi.hThread);

                                                                                                                                           
        DateTime stop = DateTime.UtcNow.AddSeconds(WatchSeconds);
        int allHost = hits, quiet = 0;
        while (DateTime.UtcNow < stop && WaitForSingleObject(pi.hProcess, 400) == 0x102                 )
        {
            NtSuspendProcess(pi.hProcess);
            int t, h;
            try { h = Pass(pi.hProcess, pairs, out t); } finally { NtResumeProcess(pi.hProcess); }
            if (h > 0) { allHost += h; quiet = 0; Log("pass: +" + h + " host string(s) (" + allHost + " total)"); }
            else quiet++;
            if (allHost >= MinimumPatches && quiet >= 10) break;
        }
        if (allHost < MinimumPatches) Log("WARNING: only " + allHost + " of " + MinimumPatches + " host strings were rewritten; the client may reach the wrong site");
        else Log("patched " + allHost + " host strings; watching ended");

        WaitForSingleObject(pi.hProcess, 0xFFFFFFFF);
        uint code; GetExitCodeProcess(pi.hProcess, out code);
        Log("engine exited with " + code);
        return (int)code;
    }
}
