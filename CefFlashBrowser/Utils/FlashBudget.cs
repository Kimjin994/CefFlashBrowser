using System;
using System.Diagnostics;
using System.Management;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace CefFlashBrowser.Utils
{
    internal static class FlashBudget
    {
        [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
        static extern IntPtr CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool SetInformationJobObject(IntPtr job, int type, ref Rate data, int length);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool member);
        [StructLayout(LayoutKind.Sequential)]
        struct Rate { public uint Flags, Value; }

        // One anonymous job per browser instance. The OS closes it on process exit.
        static readonly IntPtr job = CreateJobObject(IntPtr.Zero, null);
        static readonly List<Window> windows = new List<Window>();
        static readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        static bool limited, scanning;
        static string lastError;
        static FlashBudget() { timer.Tick += Refresh; }

        public static void Watch(Window window)
        {
            windows.Add(window);
            window.StateChanged += Refresh;
            window.IsVisibleChanged += (s,e) => Refresh(null,null);
            window.Closed += (s,e) => { windows.Remove(window); Refresh(null,null); };
        }

        static void Warn(string message)
        {
            if (message != lastError) LogHelper.LogInfo("Flash CPU: " + message);
            lastError = message;
        }

        static bool SetLimit(bool on)
        {
            // 10000 = all processors. Budget about 0.32 logical processors per slot.
            var rate = new Rate { Flags = on ? 5u : 0u,
                Value = on ? (uint)Math.Max(1,3200 / Environment.ProcessorCount) : 0 };
            if (job == IntPtr.Zero || !SetInformationJobObject(job,15,ref rate,8))
            {
                Warn("rate change failed " + Marshal.GetLastWin32Error());
                return false;
            }
            LogHelper.LogInfo("Flash CPU rate /10000: " + rate.Value);
            return true;
        }

        static async void Refresh(object sender, EventArgs args)
        {
            var visible = windows.Where(w => w.IsVisible).ToArray();
            bool minimize = visible.Length > 0 && visible.All(w => w.WindowState == WindowState.Minimized);
            if (limited != minimize && SetLimit(minimize)) limited = minimize;
            timer.IsEnabled = minimize || limited;
            if (!minimize || !limited || scanning) return;
            scanning = true;
            try { await Task.Run((Action)AttachPlugins); }
            catch(Exception ex) { Warn(ex.Message); }
            finally { scanning = false; }
        }

        static void AttachPlugins()
        {
            using (var self = Process.GetCurrentProcess())
            using (var query = new ManagementObjectSearcher(
                "SELECT ProcessId,CommandLine,CreationDate FROM Win32_Process WHERE Name='CefSharp.BrowserSubprocess.exe' AND ParentProcessId=" + self.Id))
            using (var rows = query.Get())
            foreach (ManagementObject row in rows)
            using (row)
            {
                var cmd = " " + row["CommandLine"] + " ";
                if (!cmd.Contains(" --type=ppapi ")) continue;
                using (var child = Process.GetProcessById(Convert.ToInt32(row["ProcessId"])))
                {
                    var handle = child.Handle;
                    if (Math.Abs((child.StartTime - ManagementDateTimeConverter.ToDateTime((string)row["CreationDate"])).TotalMilliseconds) > 1) continue;
                    bool member;
                    if (!IsProcessInJob(handle, job, out member) || (!member && !AssignProcessToJobObject(job,handle)))
                        throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                    if (!member) LogHelper.LogInfo("Flash CPU job attached PID " + child.Id);
                }
            }
        }
    }
}
