using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DesktopIconLayoutTool
{
    internal static class Diagnostics
    {
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const uint TOKEN_QUERY = 0x0008;
        private const int TokenElevation = 20;
        private const int TokenIntegrityLevel = 25;

        [StructLayout(LayoutKind.Sequential)]
        private struct SID_AND_ATTRIBUTES
        {
            public IntPtr Sid;
            public uint Attributes;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TOKEN_MANDATORY_LABEL
        {
            public SID_AND_ATTRIBUTES Label;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32W
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, int length, out int returnLength);

        [DllImport("advapi32.dll")]
        private static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);

        [DllImport("advapi32.dll")]
        private static extern IntPtr GetSidSubAuthority(IntPtr sid, uint index);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ProcessIdToSessionId(uint pid, out uint sessionId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32FirstW(IntPtr snapshot, ref PROCESSENTRY32W entry);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32NextW(IntPtr snapshot, ref PROCESSENTRY32W entry);

        public static string IntegrityName(uint rid)
        {
            uint level = rid >> 12;
            if (level <= 0x1000) return "Low(低)";
            if (level <= 0x2000) return "Medium(中)";
            if (level <= 0x3000) return "High(高)";
            if (level <= 0x4000) return "System(系统)";
            return "Unknown(" + rid + ")";
        }

        private static string ProcessIntegrity(IntPtr processHandle)
        {
            IntPtr token = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(processHandle, TOKEN_QUERY, out token)) return "n/a(err=" + Marshal.GetLastWin32Error() + ")";
                int len = 0;
                GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out len);
                if (len <= 0) return "n/a";
                IntPtr buf = Marshal.AllocHGlobal(len);
                try
                {
                    if (!GetTokenInformation(token, TokenIntegrityLevel, buf, len, out len)) return "n/a";
                    IntPtr sid = Marshal.ReadIntPtr(buf);
                    byte count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
                    if (count == 0) return "n/a";
                    IntPtr ptr = GetSidSubAuthority(sid, (uint)(count - 1));
                    uint rid = (uint)Marshal.ReadInt32(ptr);
                    return IntegrityName(rid);
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            finally
            {
                if (token != IntPtr.Zero) CloseHandle(token);
            }
        }

        private static string ProcessElevation(IntPtr processHandle)
        {
            IntPtr token = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(processHandle, TOKEN_QUERY, out token)) return "n/a";
                int len = 0;
                GetTokenInformation(token, TokenElevation, IntPtr.Zero, 0, out len);
                if (len <= 0) return "n/a";
                IntPtr buf = Marshal.AllocHGlobal(len);
                try
                {
                    if (!GetTokenInformation(token, TokenElevation, buf, len, out len)) return "n/a";
                    uint elevated = (uint)Marshal.ReadInt32(buf);
                    return elevated != 0 ? "yes(已提权)" : "no";
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            finally
            {
                if (token != IntPtr.Zero) CloseHandle(token);
            }
        }

        private static string ProcessPath(uint pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return "path=? (err=" + Marshal.GetLastWin32Error() + ")";
            try
            {
                StringBuilder sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (QueryFullProcessImageName(h, 0, sb, ref size)) return sb.ToString();
                return "path=?";
            }
            finally { CloseHandle(h); }
        }

        private static string SessionText(uint pid)
        {
            uint sid;
            if (ProcessIdToSessionId(pid, out sid)) return sid.ToString();
            return "?";
        }

        public static string Describe(IntPtr lvHwnd, uint lvPid, int openError)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("time=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("os=" + Environment.OSVersion.VersionString + " 64bit=" + Environment.Is64BitOperatingSystem + " my64bit=" + Environment.Is64BitProcess);
            uint myPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            sb.AppendLine("me: pid=" + myPid + " session=" + SessionText(myPid) +
                          " integrity=" + ProcessIntegrity(GetCurrentProcess()) + " elevated=" + ProcessElevation(GetCurrentProcess()));
            sb.AppendLine("listview: hwnd=0x" + lvHwnd.ToInt64().ToString("X") + " pid=" + lvPid + " session=" + SessionText(lvPid));
            sb.AppendLine("OpenProcess error=" + openError);
            sb.AppendLine("explorer processes:");

            uint[] masks = new uint[]
            {
                Native.PROCESS_VM_OPERATION | Native.PROCESS_VM_READ | Native.PROCESS_VM_WRITE,
                Native.PROCESS_VM_OPERATION | Native.PROCESS_VM_READ | Native.PROCESS_VM_WRITE | Native.PROCESS_QUERY_INFORMATION,
                PROCESS_QUERY_LIMITED_INFORMATION
            };
            IntPtr snap = CreateToolhelp32Snapshot(0x2, 0);
            if (snap != IntPtr.Zero && snap != new IntPtr(-1))
            {
                PROCESSENTRY32W pe = new PROCESSENTRY32W();
                pe.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32W));
                if (Process32FirstW(snap, ref pe))
                {
                    do
                    {
                        if (pe.szExeFile != null && pe.szExeFile.StartsWith("explorer", StringComparison.OrdinalIgnoreCase))
                        {
                            sb.Append("  pid=" + pe.th32ProcessID + " ppid=" + pe.th32ParentProcessID + " session=" + SessionText(pe.th32ProcessID));
                            IntPtr hq = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pe.th32ProcessID);
                            if (hq != IntPtr.Zero)
                            {
                                sb.Append(" integrity=" + ProcessIntegrity(hq) + " elevated=" + ProcessElevation(hq));
                                CloseHandle(hq);
                            }
                            else
                            {
                                sb.Append(" query=err" + Marshal.GetLastWin32Error());
                            }
                            string maskText = "";
                            for (int i = 0; i < masks.Length; i++)
                            {
                                IntPtr hm = OpenProcess(masks[i], false, pe.th32ProcessID);
                                if (hm != IntPtr.Zero)
                                {
                                    maskText += " mask" + i + "=OK";
                                    CloseHandle(hm);
                                }
                                else
                                {
                                    maskText += " mask" + i + "=err" + Marshal.GetLastWin32Error();
                                }
                            }
                            sb.Append(" | " + maskText);
                            sb.Append(" | " + ProcessPath(pe.th32ProcessID));
                            sb.AppendLine();
                        }
                    }
                    while (Process32NextW(snap, ref pe));
                }
                CloseHandle(snap);
            }
            return sb.ToString();
        }

        public static void Write(string text)
        {
            try
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "layouts");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "last_error.txt"), text, new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
