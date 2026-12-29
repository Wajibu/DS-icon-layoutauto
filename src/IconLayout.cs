using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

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

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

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

        private static int MinPositiveDiff(List<int> values)
        {
            if (values.Count < 2) return 0;
            List<int> sorted = new List<int>(values);
            sorted.Sort();
            int best = 0;
            for (int i = 1; i < sorted.Count; i++)
            {
                int d = sorted[i] - sorted[i - 1];
                if (d > 0 && (best == 0 || d < best)) best = d;
            }
            return best;
        }

        private static int MostCommonResidue(List<int> values, int pitch)
        {
            if (pitch <= 0 || values.Count == 0) return 0;
            Dictionary<int, int> counts = new Dictionary<int, int>();
            int best = 0, bestCount = -1;
            foreach (int v in values)
            {
                int r = v % pitch;
                if (r < 0) r += pitch;
                int c;
                counts.TryGetValue(r, out c);
                c++;
                counts[r] = c;
                if (c > bestCount) { bestCount = c; best = r; }
            }
            return best;
        }

        private static long CellKey(int col, int row)
        {
            return ((long)col << 32) | (uint)row;
        }

        private static int CellCol(long key)
        {
            return (int)(key >> 32);
        }

        private static int CellRow(long key)
        {
            return (int)(key & 0xFFFFFFFFL);
        }

        private static long PointCell(int x, int y, int originX, int originY, int pitchX, int pitchY)
        {
            int col = (int)Math.Round((x - originX) / (double)pitchX);
            int row = (int)Math.Round((y - originY) / (double)pitchY);
            return CellKey(col, row);
        }

        private static int Restore(Desktop desk, string path, bool allowScale)
        {
            LayoutInfo saved = Load(path);
            if (saved == null)
            {
                Console.WriteLine("还没有保存过布局：{0}", path);
                Console.WriteLine("请先运行“保存桌面图标布局”快捷方式。");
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

            Dictionary<int, int> slotOf = new Dictionary<int, int>();
            for (int i = 0; i < current.Count; i++) slotOf[current[i].Index] = i;

            List<IconInfo> matchedItems = new List<IconInfo>();
            List<Pt> matchedTargets = new List<Pt>();
            List<IconInfo> newItems = new List<IconInfo>();
            foreach (IconInfo cur in current)
            {
                Queue<Pt> q;
                if (!targets.TryGetValue(cur.Name, out q) || q.Count == 0)
                {
                    newItems.Add(cur);
                    continue;
                }
                Pt t = q.Dequeue();
                int tx = t.X, ty = t.Y;
                if (allowScale && mismatch)
                {
                    tx = (int)Math.Round(t.X * sx);
                    ty = (int)Math.Round(t.Y * sy);
                }
                matchedItems.Add(cur);
                matchedTargets.Add(new Pt(tx, ty));
            }
            int matched = matchedItems.Count;

            // 桌面图标网格：借助当前图标坐标推导间距与原点，找不到时退回系统度量。
            List<int> curXs = new List<int>();
            List<int> curYs = new List<int>();
            foreach (IconInfo cur in current) { curXs.Add(cur.X); curYs.Add(cur.Y); }
            int pitchX = MinPositiveDiff(curXs);
            int pitchY = MinPositiveDiff(curYs);
            if (pitchX <= 0 || pitchY <= 0)
            {
                List<int> targetXs = new List<int>(curXs);
                List<int> targetYs = new List<int>(curYs);
                foreach (Pt t in matchedTargets) { targetXs.Add(t.X); targetYs.Add(t.Y); }
                if (pitchX <= 0) pitchX = MinPositiveDiff(targetXs);
                if (pitchY <= 0) pitchY = MinPositiveDiff(targetYs);
            }
            if (pitchX <= 0) pitchX = Native.GetSystemMetrics(38);
            if (pitchY <= 0) pitchY = Native.GetSystemMetrics(39);
            if (pitchX <= 0) pitchX = 100;
            if (pitchY <= 0) pitchY = 100;

            List<int> allXs = new List<int>(curXs);
            List<int> allYs = new List<int>(curYs);
            foreach (Pt t in matchedTargets) { allXs.Add(t.X); allYs.Add(t.Y); }
            int originX = MostCommonResidue(allXs, pitchX);
            int originY = MostCommonResidue(allYs, pitchY);
            int maxCol = (w - originX) / pitchX - 1;
            int maxRow = (h - originY) / pitchY - 1;

            int n = current.Count;
            long[] currentCell = new long[n];
            long[] desiredCell = new long[n];
            int[] desiredX = new int[n];
            int[] desiredY = new int[n];
            bool[] hasDesired = new bool[n];
            Dictionary<long, int> owner = new Dictionary<long, int>();
            for (int i = 0; i < n; i++)
            {
                currentCell[i] = PointCell(current[i].X, current[i].Y, originX, originY, pitchX, pitchY);
                if (!owner.ContainsKey(currentCell[i])) owner[currentCell[i]] = i;
            }

            Dictionary<long, int> targetCells = new Dictionary<long, int>();
            bool targetConflict = false;
            for (int k = 0; k < matchedItems.Count; k++)
            {
                int slot = slotOf[matchedItems[k].Index];
                Pt t = matchedTargets[k];
                long cell = PointCell(t.X, t.Y, originX, originY, pitchX, pitchY);
                if (targetCells.ContainsKey(cell)) targetConflict = true;
                else targetCells[cell] = slot;
                hasDesired[slot] = true;
                desiredCell[slot] = cell;
                desiredX[slot] = t.X;
                desiredY[slot] = t.Y;
            }

            // 先为“新增图标”保留目标位置之外的空格，后续安置时优先保证原图标归位。
            HashSet<long> reserved = new HashSet<long>(targetCells.Keys);
            int newPlaced = 0;
            List<string> noSlotNames = new List<string>();
            foreach (IconInfo nit in newItems)
            {
                int slot = slotOf[nit.Index];
                int cc = CellCol(currentCell[slot]);
                int rr = CellRow(currentCell[slot]);
                bool found = false;
                double bestDist = double.MaxValue;
                int bestCol = 0, bestRow = 0;
                for (int r = 0; r <= maxRow; r++)
                {
                    for (int c = 0; c <= maxCol; c++)
                    {
                        long k = CellKey(c, r);
                        if (reserved.Contains(k)) continue;
                        double dx = c - cc, dy = r - rr;
                        double dist = dx * dx + dy * dy;
                        if (!found || dist < bestDist - 0.0001 ||
                            (Math.Abs(dist - bestDist) < 0.0001 && (r < bestRow || (r == bestRow && c < bestCol))))
                        {
                            found = true;
                            bestDist = dist;
                            bestCol = c;
                            bestRow = r;
                        }
                    }
                }
                if (found)
                {
                    long cell = CellKey(bestCol, bestRow);
                    reserved.Add(cell);
                    hasDesired[slot] = true;
                    desiredCell[slot] = cell;
                    desiredX[slot] = originX + bestCol * pitchX;
                    desiredY[slot] = originY + bestRow * pitchY;
                    newPlaced++;
                }
                else
                {
                    noSlotNames.Add(nit.Name);
                    hasDesired[slot] = false;
                    desiredCell[slot] = currentCell[slot];
                    desiredX[slot] = nit.X;
                    desiredY[slot] = nit.Y;
                }
            }

            // 逐格搬运：只有目标格为空时才设置位置；遇到循环占用时先挪到临时空格再继续。
            HashSet<int> failedSet = new HashSet<int>();
            int moved = 0;
            int guard = 0;
            int maxGuard = n * 8 + 200;
            while (guard++ < maxGuard)
            {
                bool changed = true;
                while (changed && guard++ < maxGuard)
                {
                    changed = false;
                    for (int i = 0; i < n; i++)
                    {
                        if (!hasDesired[i] || failedSet.Contains(i)) continue;
                        if (currentCell[i] == desiredCell[i]) continue;
                        int occ;
                        if (owner.TryGetValue(desiredCell[i], out occ) && occ != i)
                        {
                            if (hasDesired[occ] && desiredCell[occ] != currentCell[occ]) continue;
                            failedSet.Add(i);
                            continue;
                        }
                        if (desk.SetItemPosition(current[i].Index, desiredX[i], desiredY[i]))
                        {
                            int rem;
                            if (owner.TryGetValue(currentCell[i], out rem) && rem == i) owner.Remove(currentCell[i]);
                            currentCell[i] = desiredCell[i];
                            owner[currentCell[i]] = i;
                            moved++;
                            changed = true;
                        }
                        else
                        {
                            failedSet.Add(i);
                        }
                    }
                }

                int pick = -1;
                for (int i = 0; i < n; i++)
                {
                    if (hasDesired[i] && !failedSet.Contains(i) && currentCell[i] != desiredCell[i])
                    {
                        pick = i;
                        break;
                    }
                }
                if (pick < 0) break;

                HashSet<long> finalCells = new HashSet<long>();
                for (int i = 0; i < n; i++) if (hasDesired[i]) finalCells.Add(desiredCell[i]);
                bool tempFound = false;
                long tempCell = 0;
                int tempCol = 0, tempRow = 0;
                for (int r = 0; r <= maxRow && !tempFound; r++)
                {
                    for (int c = 0; c <= maxCol; c++)
                    {
                        long k = CellKey(c, r);
                        if (finalCells.Contains(k)) continue;
                        if (owner.ContainsKey(k)) continue;
                        tempFound = true;
                        tempCell = k;
                        tempCol = c;
                        tempRow = r;
                        break;
                    }
                }
                if (!tempFound)
                {
                    failedSet.Add(pick);
                    break;
                }
                int ttx = originX + tempCol * pitchX;
                int tty = originY + tempRow * pitchY;
                if (desk.SetItemPosition(current[pick].Index, ttx, tty))
                {
                    int rem;
                    if (owner.TryGetValue(currentCell[pick], out rem) && rem == pick) owner.Remove(currentCell[pick]);
                    currentCell[pick] = tempCell;
                    owner[tempCell] = pick;
                    moved++;
                }
                else
                {
                    failedSet.Add(pick);
                }
            }

            // 回读校验，防止 ListView 在落位时自行挪动图标。
            List<IconInfo> after = desk.GetItems();
            Dictionary<int, IconInfo> afterByIndex = new Dictionary<int, IconInfo>();
            foreach (IconInfo a in after) afterByIndex[a.Index] = a;
            HashSet<int> bad = new HashSet<int>(failedSet);
            for (int i = 0; i < n; i++)
            {
                if (!hasDesired[i]) continue;
                IconInfo a;
                if (!afterByIndex.TryGetValue(current[i].Index, out a) ||
                    Math.Abs(a.X - desiredX[i]) > 2 || Math.Abs(a.Y - desiredY[i]) > 2)
                {
                    bad.Add(i);
                }
            }
            int failed = bad.Count + noSlotNames.Count;
            List<string> failedNames = new List<string>();
            foreach (int i in bad)
            {
                if (failedNames.Count < 10) failedNames.Add(current[i].Name);
            }
            if (noSlotNames.Count > 0)
            {
                Console.WriteLine("桌面没有空余网格，以下新增图标无法移动：{0}", string.Join("、", noSlotNames.ToArray()));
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
            Console.WriteLine("保存时图标: {0} 个；本次匹配到: {1} 个；新增图标: {2} 个（已排空位: {3} 个）；移动次数: {4}；失败: {5} 个。",
                saved.Items.Count, matched, newItems.Count, newPlaced, moved, failed);
            if (newItems.Count > 0)
                Console.WriteLine("新增图标已按“原有图标优先”处理：先让原图标回到原位，新增图标放到最近空位。");
            if (targetConflict)
                Console.WriteLine("警告：保存的布局中存在多个图标位置相同，恢复结果可能不完整。");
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

        private static int RepairIconCache()
        {
            Console.WriteLine("开始修复桌面图标显示（重建图标缓存）...");
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string explorerDir = Path.Combine(localAppData, @"Microsoft\Windows\Explorer");
            List<string> cacheFiles = new List<string>();
            if (Directory.Exists(explorerDir))
            {
                foreach (string f in Directory.GetFiles(explorerDir, "iconcache*.db"))
                    cacheFiles.Add(f);
            }
            string legacy = Path.Combine(localAppData, "IconCache.db");
            if (File.Exists(legacy)) cacheFiles.Add(legacy);

            int killed = 0;
            Process[] explorers = Process.GetProcessesByName("explorer");
            foreach (Process p in explorers)
            {
                try
                {
                    p.Kill();
                    if (p.WaitForExit(5000)) killed++;
                }
                catch { }
                finally { p.Dispose(); }
            }
            Thread.Sleep(800);

            int deleted = 0;
            int failed = 0;
            List<string> failedFiles = new List<string>();
            foreach (string f in cacheFiles)
            {
                bool ok = false;
                for (int attempt = 0; attempt < 20; attempt++)
                {
                    try
                    {
                        if (File.Exists(f)) File.Delete(f);
                        ok = true;
                        break;
                    }
                    catch
                    {
                        Thread.Sleep(200);
                    }
                }
                if (ok) deleted++;
                else
                {
                    failed++;
                    failedFiles.Add(Path.GetFileName(f));
                }
            }

            bool started = false;
            if (Process.GetProcessesByName("explorer").Length == 0)
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("explorer.exe");
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                    started = true;
                }
                catch (Exception ex)
                {
                    Console.WriteLine("启动资源管理器失败: " + ex.Message);
                }
            }
            for (int i = 0; i < 50 && Process.GetProcessesByName("explorer").Length == 0; i++)
                Thread.Sleep(200);

            string ie4uinit = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"System32\ie4uinit.exe");
            if (File.Exists(ie4uinit))
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo(ie4uinit, "-show");
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    Process p = Process.Start(psi);
                    if (p != null)
                    {
                        p.WaitForExit(5000);
                        p.Dispose();
                    }
                }
                catch { }
            }
            Thread.Sleep(1000);

            Console.WriteLine("图标缓存修复完成：已停止资源管理器 {0} 个，删除图标缓存文件 {1} 个（共找到 {2} 个）{3}。",
                killed, deleted, cacheFiles.Count, started ? "，已重新启动资源管理器" : "");
            if (failed > 0)
            {
                Console.WriteLine("以下图标缓存文件被占用、未能删除：{0}", string.Join("、", failedFiles.ToArray()));
                Console.WriteLine("请关闭正在使用这些图标的程序后重新运行本功能。");
                return 5;
            }
            Console.WriteLine("请等待几秒让系统重新绘制桌面图标；若个别图标仍显示为白色，再运行一次本功能即可。");
            return 0;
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
                        else if (cmd == "repair" || cmd == "修复" || cmd == "fix")
                        {
                            rc = RepairIconCache();
                        }
                        else
                        {
                            known = false;
                            Console.WriteLine("用法:");
                            Console.WriteLine("  桌面图标布局.exe           交互菜单");
                            Console.WriteLine("  桌面图标布局.exe save      保存当前桌面图标布局");
                            Console.WriteLine("  桌面图标布局.exe restore   恢复已保存的布局（加 --scale 可跨分辨率按比例缩放）");
                            Console.WriteLine("  桌面图标布局.exe list      查看已保存的布局");
                            Console.WriteLine("  桌面图标布局.exe repair    修复桌面白图标（重建图标缓存并重启资源管理器）");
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
                    Console.WriteLine("  4. 修复桌面白图标（重建图标缓存并重启资源管理器）");
                    Console.WriteLine("  0. 退出");
                    Console.Write("请选择 [0-4]: ");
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
                        else if (line == "4")
                        {
                            RepairIconCache();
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
