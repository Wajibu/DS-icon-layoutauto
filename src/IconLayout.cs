using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DesktopIconLayoutTool
{
    internal static class Native
    {
        public const uint LVM_FIRST = 0x1000;
        public const uint LVM_GETITEMCOUNT = LVM_FIRST + 4;
        public const uint LVM_SETITEMPOSITION = LVM_FIRST + 15;
        public const uint LVM_GETITEMPOSITION = LVM_FIRST + 16;
        public const uint LVM_GETITEMTEXTW = LVM_FIRST + 115;

        public const int LVIF_TEXT = 0x0001;
        public const int GWL_STYLE = -16;
        public const uint LVS_AUTOARRANGE = 0x0100;

        public const uint PROCESS_VM_OPERATION = 0x0008;
        public const uint PROCESS_VM_READ = 0x0010;
        public const uint PROCESS_VM_WRITE = 0x0020;
        public const uint PROCESS_QUERY_INFORMATION = 0x0400;

        public const uint MEM_COMMIT = 0x1000;
        public const uint MEM_RESERVE = 0x2000;
        public const uint PAGE_READWRITE = 0x04;
        public const uint MEM_RELEASE = 0x8000;

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct LVITEMW
        {
            public uint mask;
            public int iItem;
            public int iSubItem;
            public uint state;
            public uint stateMask;
            public IntPtr pszText;
            public int cchTextMax;
            public int iImage;
            public IntPtr lParam;
            public int iIndent;
            public int iGroupId;
            public uint cColumns;
            public IntPtr puColumns;
            public IntPtr piColFmt;
            public int iGroup;
        }

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string lpszWindow);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr VirtualAllocEx(IntPtr hProcess, IntPtr lpAddress, UIntPtr dwSize, uint flAllocationType, uint flProtect);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool VirtualFreeEx(IntPtr hProcess, IntPtr lpAddress, UIntPtr dwSize, uint dwFreeType);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, IntPtr lpBuffer, UIntPtr nSize, out UIntPtr lpNumberOfBytesRead);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool WriteProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, IntPtr lpBuffer, UIntPtr nSize, out UIntPtr lpNumberOfBytesWritten);
    }

    internal sealed class IconInfo
    {
        public int Index;
        public string Name;
        public int X;
        public int Y;
    }

    internal struct Pt
    {
        public int X;
        public int Y;
        public Pt(int x, int y) { X = x; Y = y; }
    }

    internal sealed class LayoutInfo
    {
        public DateTime SavedAt;
        public int Width;
        public int Height;
        public uint Dpi;
        public List<IconInfo> Items = new List<IconInfo>();
    }

    internal sealed class Desktop : IDisposable
    {
        public IntPtr ListView;
        private IntPtr _process;
        private IntPtr _remote;
        private IntPtr _local;
        private const int BufferSize = 4096;
        private const int TextOffset = 256;
        private static IntPtr _defView;

        public static Desktop Open()
        {
            return Open(IntPtr.Zero);
        }

        public static Desktop Open(IntPtr targetHwnd)
        {
            IntPtr lv = targetHwnd != IntPtr.Zero ? targetHwnd : FindListView();
            if (lv == IntPtr.Zero || !Native.IsWindow(lv))
                throw new InvalidOperationException("找不到桌面图标窗口，请确认 Windows 资源管理器正在运行，并且当前处于桌面会话。");
            uint pid;
            Native.GetWindowThreadProcessId(lv, out pid);
            uint[] masks = new uint[]
            {
                Native.PROCESS_VM_OPERATION | Native.PROCESS_VM_READ | Native.PROCESS_VM_WRITE,
                Native.PROCESS_VM_OPERATION | Native.PROCESS_VM_READ | Native.PROCESS_VM_WRITE | Native.PROCESS_QUERY_INFORMATION
            };
            IntPtr h = IntPtr.Zero;
            int lastError = 0;
            for (int i = 0; i < masks.Length; i++)
            {
                h = Native.OpenProcess(masks[i], false, pid);
                if (h != IntPtr.Zero) break;
                lastError = Marshal.GetLastWin32Error();
            }
            if (h == IntPtr.Zero)
            {
                string diag = Diagnostics.Describe(lv, pid, lastError);
                Diagnostics.Write(diag);
                throw new InvalidOperationException("无法访问资源管理器进程（错误码 " + lastError +
                    "）。若资源管理器以管理员身份运行，请右键本程序/快捷方式 ->「以管理员身份运行」。" +
                    "诊断信息已写入 layouts\\last_error.txt，可发给助手。");
            }
            Desktop d = new Desktop();
            d.ListView = lv;
            d._process = h;
            d._remote = Native.VirtualAllocEx(h, IntPtr.Zero, (UIntPtr)BufferSize,
                Native.MEM_COMMIT | Native.MEM_RESERVE, Native.PAGE_READWRITE);
            if (d._remote == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                d.Dispose();
                throw new InvalidOperationException("无法在资源管理器进程中分配内存（错误码 " + err + "）。");
            }
            d._local = Marshal.AllocHGlobal(BufferSize);
            return d;
        }

        private static IntPtr FindListView()
        {
            IntPtr progman = Native.FindWindow("Progman", null);
            if (progman != IntPtr.Zero)
            {
                IntPtr defView = Native.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (defView != IntPtr.Zero)
                {
                    IntPtr lv = Native.FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
                    if (lv != IntPtr.Zero) return lv;
                }
            }
            _defView = IntPtr.Zero;
            Native.EnumWindows(FindDefViewProc, IntPtr.Zero);
            if (_defView != IntPtr.Zero)
                return Native.FindWindowEx(_defView, IntPtr.Zero, "SysListView32", null);
            return IntPtr.Zero;
        }

        private static bool FindDefViewProc(IntPtr hWnd, IntPtr lParam)
        {
            IntPtr defView = Native.FindWindowEx(hWnd, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
            {
                _defView = defView;
                return false;
            }
            return true;
        }

        public void GetSize(out int width, out int height)
        {
            Native.RECT r;
            Native.GetClientRect(ListView, out r);
            width = r.Right - r.Left;
            height = r.Bottom - r.Top;
        }

        public uint GetDpi()
        {
            return Native.GetDpiForWindow(ListView);
        }

        public bool IsAutoArrange()
        {
            long style = Native.GetWindowLongPtr(ListView, Native.GWL_STYLE).ToInt64();
            return (style & Native.LVS_AUTOARRANGE) != 0;
        }

        public int GetItemCount()
        {
            return (int)Native.SendMessage(ListView, Native.LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero);
        }

        public List<IconInfo> GetItems()
        {
            List<IconInfo> list = new List<IconInfo>();
            int count = GetItemCount();
            int structSize = Marshal.SizeOf(typeof(Native.LVITEMW));
            for (int i = 0; i < count; i++)
            {
                Native.LVITEMW item = new Native.LVITEMW();
                item.mask = Native.LVIF_TEXT;
                item.iItem = i;
                item.iSubItem = 0;
                item.pszText = new IntPtr(_remote.ToInt64() + TextOffset);
                item.cchTextMax = 1024;
                Marshal.StructureToPtr(item, _local, false);
                UIntPtr done;
                Native.WriteProcessMemory(_process, _remote, _local, (UIntPtr)structSize, out done);
                Native.SendMessage(ListView, Native.LVM_GETITEMTEXTW, new IntPtr(i), _remote);
                Native.ReadProcessMemory(_process, new IntPtr(_remote.ToInt64() + TextOffset), _local, (UIntPtr)(1024 * 2), out done);
                string name = Marshal.PtrToStringUni(_local, 1024);
                if (name == null) name = "";
                int zero = name.IndexOf('\0');
                if (zero >= 0) name = name.Substring(0, zero);

                Native.SendMessage(ListView, Native.LVM_GETITEMPOSITION, new IntPtr(i), _remote);
                Native.ReadProcessMemory(_process, _remote, _local, (UIntPtr)Marshal.SizeOf(typeof(Native.POINT)), out done);
                Native.POINT point = (Native.POINT)Marshal.PtrToStructure(_local, typeof(Native.POINT));

                IconInfo info = new IconInfo();
                info.Index = i;
                info.Name = name;
                info.X = point.X;
                info.Y = point.Y;
                list.Add(info);
            }
            return list;
        }

        public bool SetItemPosition(int index, int x, int y)
        {
            if (x < 0) x = 0;
            if (y < 0) y = 0;
            long packed = (((long)y & 0xFFFF) << 16) | ((long)x & 0xFFFF);
            IntPtr result = Native.SendMessage(ListView, Native.LVM_SETITEMPOSITION, new IntPtr(index), new IntPtr(packed));
            return result != IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_local != IntPtr.Zero) { Marshal.FreeHGlobal(_local); _local = IntPtr.Zero; }
            if (_remote != IntPtr.Zero) { Native.VirtualFreeEx(_process, _remote, UIntPtr.Zero, Native.MEM_RELEASE); _remote = IntPtr.Zero; }
            if (_process != IntPtr.Zero) { Native.CloseHandle(_process); _process = IntPtr.Zero; }
        }
    }

    internal static class Program
    {
        private static string GetLayoutPath()
        {
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "layouts");
            return Path.Combine(dir, "layout.txt");
        }

        private static string Escape(string s)
        {
            StringBuilder sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (c == '\\') sb.Append("\\\\");
                else if (c == '\t') sb.Append("\\t");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\n') sb.Append("\\n");
                else sb.Append(c);
            }
            return sb.ToString();
        }

        private static string Unescape(string s)
        {
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\' && i + 1 < s.Length)
                {
                    char n = s[++i];
                    if (n == '\\') sb.Append('\\');
                    else if (n == 't') sb.Append('\t');
                    else if (n == 'r') sb.Append('\r');
                    else if (n == 'n') sb.Append('\n');
                    else { sb.Append('\\'); sb.Append(n); }
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }

        private static string DpiPercent(uint dpi)
        {
            return (dpi * 100 / 96).ToString(CultureInfo.InvariantCulture) + "%";
        }

        private static void Save(Desktop desk)
        {
            string path = GetLayoutPath();
            int w, h;
            desk.GetSize(out w, out h);
            uint dpi = desk.GetDpi();
            List<IconInfo> items = desk.GetItems();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            if (File.Exists(path))
            {
                try
                {
                    string hist = Path.Combine(Path.GetDirectoryName(path), "history");
                    Directory.CreateDirectory(hist);
                    string bak = Path.Combine(hist, "layout_" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".txt");
                    File.Copy(path, bak, true);
                }
                catch { }
            }
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# DesktopIconLayout v1");
            sb.AppendLine("# saved=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            sb.AppendLine("# screen=" + w.ToString(CultureInfo.InvariantCulture) + "x" + h.ToString(CultureInfo.InvariantCulture) + " dpi=" + dpi.ToString(CultureInfo.InvariantCulture));
            foreach (IconInfo it in items)
            {
                sb.Append(it.Index.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(it.X.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(it.Y.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .AppendLine(Escape(it.Name));
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            Console.WriteLine("已保存 {0} 个桌面图标。", items.Count);
            Console.WriteLine("  屏幕: {0}x{1}, DPI: {2} ({3})", w, h, dpi, DpiPercent(dpi));
            Console.WriteLine("  文件: {0}", path);
            if (desk.IsAutoArrange())
                Console.WriteLine("提示: 当前开启了“自动排列图标”，恢复时请先关闭它（右键桌面 -> 查看）。");
        }

        private static LayoutInfo Load(string path)
        {
            if (!File.Exists(path)) return null;
            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            LayoutInfo info = new LayoutInfo();
            foreach (string raw in lines)
            {
                if (raw.Length == 0) continue;
                if (raw[0] == '#')
                {
                    string line = raw.Substring(1).Trim();
                    if (line.StartsWith("saved=", StringComparison.Ordinal))
                    {
                        DateTime dt;
                        if (DateTime.TryParseExact(line.Substring(6), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                            info.SavedAt = dt;
                    }
                    else if (line.StartsWith("screen=", StringComparison.Ordinal))
                    {
                        string rest = line.Substring(7);
                        int sp = rest.IndexOf(' ');
                        string size = sp >= 0 ? rest.Substring(0, sp) : rest;
                        string dpiPart = sp >= 0 ? rest.Substring(sp + 1) : "";
                        int x = size.IndexOf('x');
                        int w, h;
                        if (x > 0 && int.TryParse(size.Substring(0, x), out w) && int.TryParse(size.Substring(x + 1), out h))
                        {
                            info.Width = w;
                            info.Height = h;
                        }
                        if (dpiPart.StartsWith("dpi=", StringComparison.Ordinal))
                        {
                            uint d;
                            if (uint.TryParse(dpiPart.Substring(4), out d)) info.Dpi = d;
                        }
                    }
                    continue;
                }
                string[] parts = raw.Split(new char[] { '\t' }, 4);
                if (parts.Length < 4) continue;
                int idx, x2, y2;
                if (!int.TryParse(parts[0], out idx) || !int.TryParse(parts[1], out x2) || !int.TryParse(parts[2], out y2)) continue;
                IconInfo it = new IconInfo();
                it.Index = idx;
                it.X = x2;
                it.Y = y2;
                it.Name = Unescape(parts[3]);
                info.Items.Add(it);
            }
            return info;
        }

        private static int Restore(Desktop desk, string path, bool allowScale)
        {
            LayoutInfo saved = Load(path);
            if (saved == null)
            {
                Console.WriteLine("还没有保存过布局：{0}", path);
                Console.WriteLine("请先运行“保存”（或双击“保存桌面图标布局.bat”）。");
                return 1;
            }
            if (desk.IsAutoArrange())
            {
                Console.WriteLine("当前桌面开启了“自动排列图标”，无法恢复位置。");
                Console.WriteLine("请右键桌面 -> 查看 -> 取消勾选“自动排列图标”，然后重试。");
                return 2;
            }
            int w, h;
            desk.GetSize(out w, out h);
            uint dpi = desk.GetDpi();
            bool mismatch = saved.Width != w || saved.Height != h || saved.Dpi != dpi;
            if (mismatch)
            {
                Console.WriteLine("注意：保存布局时的显示设置与当前不同：");
                Console.WriteLine("  保存时: {0}x{1}, DPI {2} ({3})", saved.Width, saved.Height, saved.Dpi, DpiPercent(saved.Dpi));
                Console.WriteLine("  当前:   {0}x{1}, DPI {2} ({3})", w, h, dpi, DpiPercent(dpi));
                if (!allowScale)
                {
                    Console.WriteLine("为避免图标错位，已中止。若确认按比例缩放恢复，请加参数 --scale 重新运行。");
                    return 3;
                }
            }
            List<IconInfo> current = desk.GetItems();
            Dictionary<string, Queue<Pt>> targets = new Dictionary<string, Queue<Pt>>();
            foreach (IconInfo s in saved.Items)
            {
                Queue<Pt> q;
                if (!targets.TryGetValue(s.Name, out q)) { q = new Queue<Pt>(); targets[s.Name] = q; }
                q.Enqueue(new Pt(s.X, s.Y));
            }
            double sx = saved.Width > 0 ? (double)w / saved.Width : 1.0;
            double sy = saved.Height > 0 ? (double)h / saved.Height : 1.0;
            int matched = 0, moved = 0, failed = 0;
            List<string> failedNames = new List<string>();
            foreach (IconInfo cur in current)
            {
                Queue<Pt> q;
                if (!targets.TryGetValue(cur.Name, out q) || q.Count == 0) continue;
                Pt t = q.Dequeue();
                matched++;
                int tx = t.X, ty = t.Y;
                if (allowScale && mismatch)
                {
                    tx = (int)Math.Round(t.X * sx);
                    ty = (int)Math.Round(t.Y * sy);
                }
                if (tx == cur.X && ty == cur.Y) continue;
                if (desk.SetItemPosition(cur.Index, tx, ty)) moved++;
                else
                {
                    failed++;
                    if (failedNames.Count < 10) failedNames.Add(cur.Name);
                }
            }
            int missing = 0;
            List<string> missingNames = new List<string>();
            foreach (KeyValuePair<string, Queue<Pt>> kv in targets)
            {
                if (kv.Value.Count > 0)
                {
                    missing += kv.Value.Count;
                    if (missingNames.Count < 10) missingNames.Add(kv.Key);
                }
            }
            Console.WriteLine("保存时图标: {0} 个；本次匹配到: {1} 个；实际移动: {2} 个；失败: {3} 个。",
                saved.Items.Count, matched, moved, failed);
            if (missing > 0)
                Console.WriteLine("有 {0} 个保存时存在的图标在当前桌面找不到（可能被删除或改名）：{1}",
                    missing, string.Join("、", missingNames.ToArray()));
            if (failed > 0)
                Console.WriteLine("以下图标设置位置失败：{0}", string.Join("、", failedNames.ToArray()));
            return failed == 0 ? 0 : 4;
        }

        private static void ShowSaved(string path)
        {
            LayoutInfo l = Load(path);
            if (l == null)
            {
                Console.WriteLine("还没有保存过布局：{0}", path);
                return;
            }
            Console.WriteLine("布局文件: {0}", path);
            Console.WriteLine("保存时间: {0}", l.SavedAt);
            Console.WriteLine("屏幕: {0}x{1}, DPI {2} ({3})", l.Width, l.Height, l.Dpi, DpiPercent(l.Dpi));
            Console.WriteLine("图标数量: {0}", l.Items.Count);
            int n = l.Items.Count < 30 ? l.Items.Count : 30;
            for (int i = 0; i < n; i++)
                Console.WriteLine("  ({0,4},{1,4})  {2}", l.Items[i].X, l.Items[i].Y, l.Items[i].Name);
            if (l.Items.Count > n) Console.WriteLine("  ...（仅显示前 {0} 个）", n);
        }

        private static int Main(string[] args)
        {
            try
            {
                try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); }
                catch (EntryPointNotFoundException) { try { Native.SetProcessDPIAware(); } catch { } }
                if (Console.IsOutputRedirected)
                {
                    try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }
                }
                string path = GetLayoutPath();
                if (args.Length > 0)
                {
                    bool pause = true;
                    bool scale = false;
                    IntPtr targetHwnd = IntPtr.Zero;
                    for (int i = 1; i < args.Length; i++)
                    {
                        string a = args[i].Trim().ToLowerInvariant();
                        if (a == "--scale" || a == "/scale" || a == "-scale") scale = true;
                        if (a == "--no-pause" || a == "/no-pause" || a == "-no-pause") pause = false;
                        if ((a == "--hwnd" || a == "/hwnd") && i + 1 < args.Length)
                        {
                            string s = args[++i].Trim();
                            long hv;
                            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                                long.TryParse(s.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out hv);
                            else
                                long.TryParse(s, out hv);
                            targetHwnd = new IntPtr(hv);
                        }
                    }
                    string cmd = args[0].Trim().ToLowerInvariant();
                    int rc = 0;
                    bool known = true;
                    try
                    {
                        if (cmd == "save" || cmd == "保存")
                        {
                            using (Desktop d = Desktop.Open(targetHwnd)) Save(d);
                        }
                        else if (cmd == "restore" || cmd == "恢复")
                        {
                            using (Desktop d = Desktop.Open(targetHwnd)) rc = Restore(d, path, scale);
                        }
                        else if (cmd == "list" || cmd == "查看")
                        {
                            ShowSaved(path);
                        }
                        else
                        {
                            known = false;
                            Console.WriteLine("用法:");
                            Console.WriteLine("  桌面图标布局.exe           交互菜单");
                            Console.WriteLine("  桌面图标布局.exe save      保存当前桌面图标布局");
                            Console.WriteLine("  桌面图标布局.exe restore   恢复已保存的布局（加 --scale 可跨分辨率按比例缩放）");
                            Console.WriteLine("  桌面图标布局.exe list      查看已保存的布局");
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("出错了: " + ex.Message);
                        rc = 1;
                    }
                    if (pause && known)
                    {
                        Console.WriteLine();
                        Console.WriteLine("按回车键退出...");
                        Console.ReadLine();
                    }
                    return rc;
                }
                while (true)
                {
                    Console.WriteLine();
                    Console.WriteLine("===== 桌面图标布局 =====");
                    Console.WriteLine("布局文件: " + path);
                    Console.WriteLine("  1. 保存当前桌面图标布局");
                    Console.WriteLine("  2. 恢复已保存的布局");
                    Console.WriteLine("  3. 查看已保存的布局");
                    Console.WriteLine("  0. 退出");
                    Console.Write("请选择 [0-3]: ");
                    string line = Console.ReadLine();
                    if (line == null) break;
                    line = line.Trim();
                    if (line == "0") break;
                    try
                    {
                        if (line == "1")
                        {
                            using (Desktop d = Desktop.Open()) Save(d);
                        }
                        else if (line == "2")
                        {
                            using (Desktop d = Desktop.Open()) Restore(d, path, false);
                        }
                        else if (line == "3")
                        {
                            ShowSaved(path);
                        }
                        else
                        {
                            Console.WriteLine("无效选择");
                            continue;
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("出错了: " + ex.Message);
                    }
                    Console.WriteLine("按回车键继续...");
                    Console.ReadLine();
                }
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("出错了: " + ex.Message);
                return 1;
            }
        }
    }
}
