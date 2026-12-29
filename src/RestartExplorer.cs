using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;

namespace RestartExplorerTool
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                Process[] procs = Process.GetProcessesByName("explorer");
                if (procs.Length == 0)
                {
                    MessageBox.Show("未找到正在运行的 Windows 资源管理器（explorer.exe）。",
                        "重启资源管理器", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
                bool killedAny = false;
                string lastError = null;
                List<int> killedPids = new List<int>();
                for (int i = 0; i < procs.Length; i++)
                {
                    try
                    {
                        int pid = procs[i].Id;
                        procs[i].Kill();
                        killedPids.Add(pid);
                        killedAny = true;
                    }
                    catch (Exception ex)
                    {
                        lastError = ex.Message;
                    }
                }
                if (!killedAny)
                {
                    MessageBox.Show("无法结束资源管理器进程：" + (lastError == null ? "未知错误" : lastError),
                        "重启资源管理器", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
                bool restarted = false;
                for (int i = 0; i < 50; i++)
                {
                    Thread.Sleep(100);
                    Process[] now = Process.GetProcessesByName("explorer");
                    bool fresh = false;
                    for (int j = 0; j < now.Length; j++)
                    {
                        if (!killedPids.Contains(now[j].Id)) { fresh = true; break; }
                    }
                    if (fresh)
                    {
                        Thread.Sleep(800);
                        restarted = true;
                        break;
                    }
                }
                if (!restarted)
                {
                    Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
                    Thread.Sleep(1000);
                }
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show("重启资源管理器失败：" + ex.Message,
                    "重启资源管理器", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }
}
