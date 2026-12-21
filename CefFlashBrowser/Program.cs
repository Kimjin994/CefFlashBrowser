using CefFlashBrowser.Data;
using CefFlashBrowser.FlashBrowser;
using CefFlashBrowser.Log;
using CefFlashBrowser.Utils;
using CefSharp;
using SimpleMvvm.Ioc;
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace CefFlashBrowser
{
    internal static class Program
    {
        private static bool _restart = false;
        private static bool _dataInitialized = false;
        private static Mutex _mutex = null;

        internal static int InstanceSlot { get; private set; }

        private const string RestartSlot = "CEF_FLASH_BROWSER_RESTART_SLOT";

        [STAThread]
        private static void Main(string[] args)
        {
            try
            {
                ReserveInstanceSlot();
                RegisterServices();

                Win32.SetDllDirectory(GlobalData.CefDllPath);
                AppDomain.CurrentDomain.AssemblyResolve += ResolveCefSharpAssembly;

                var app = new App();
                app.InitializeComponent();

                _dataInitialized = GlobalData.InitData();
                LanguageManager.InitLanguage();

                using (var cts = new CancellationTokenSource())
                {
                    var delLogsTask = LogHelper.DeleteExpiredLogsAsync(cts.Token);

                    InitCefFlash();
                    InitTheme();

                    LogHelper.LogInfo($"Application started successfully, pid: {Process.GetCurrentProcess().Id}, slot: {InstanceSlot}");
                    LogHelper.LogInfo($"CefFlashBrowser Version: {Assembly.GetExecutingAssembly().GetName().Version}");

                    try { app.Run(); }
                    finally
                    {
                        cts.Cancel();
                        WaitAllTask(delLogsTask);
                    }
                }
            }
            catch (Exception e)
            {
                LogHelper.LogWtf("Unhandled exception in Main method", e);
                WindowManager.ShowError(e.Message);
            }
            finally
            {
                try { OnTerminate(); }
                finally
                {
                    _mutex?.ReleaseMutex();
                    _mutex?.Dispose();
                    UnregisterServices();
                }
            }
        }

        private static void ReserveInstanceSlot()
        {
            string restartSlot = Environment.GetEnvironmentVariable(RestartSlot);
            Environment.SetEnvironmentVariable(RestartSlot, null);
            if (int.TryParse(restartSlot, out int preferred) && preferred > 0 && TryReserveSlot(preferred, 10000))
                return;

            int firstSlot = Environment.GetEnvironmentVariable("HUOLAI_SECOND_INSTANCE") == "1" ? 2 : 1;
            for (int slot = firstSlot; !TryReserveSlot(slot, 0); slot++)
            {
            }
        }

        private static bool TryReserveSlot(int slot, int timeout)
        {
            string name = slot == 1 ? "CefFlashBrowser"
                : slot == 2 ? "CefFlashBrowser.HuolaiSecond" : $"CefFlashBrowser.Slot{slot}";
            var mutex = new Mutex(false, name);
            bool acquired = false;
            try
            {
                try { acquired = mutex.WaitOne(timeout); }
                catch (AbandonedMutexException) { acquired = true; }
                if (acquired)
                {
                    _mutex = mutex;
                    InstanceSlot = slot;
                }
                return acquired;
            }
            finally
            {
                if (!acquired)
                    mutex.Dispose();
            }
        }

        private static void WaitAllTask(params Task[] tasks)
        {
            try { Task.WaitAll(tasks); }
            catch (Exception e) { LogHelper.LogError("Exception occurred while waiting for tasks", e); }
        }

        private static void InitTheme()
        {
            ThemeManager.ChangeTheme(GlobalData.Settings.FollowSystemTheme ? ThemeManager.GetSystemTheme() : GlobalData.Settings.Theme);
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += UserPreferenceChangedHandler;
        }

        private static void UserPreferenceChangedHandler(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
        {
            if (e.Category == Microsoft.Win32.UserPreferenceCategory.General && GlobalData.Settings.FollowSystemTheme)
            {
                var theme = ThemeManager.GetSystemTheme();
                ThemeManager.ChangeTheme(theme);
            }
        }

        private static Assembly ResolveCefSharpAssembly(object sender, ResolveEventArgs e)
        {
            // Load CefSharp dlls
            string assemblyName = new AssemblyName(e.Name).Name;
            string assemblyPath = Path.Combine(GlobalData.CefDllPath, assemblyName + ".dll");
            return File.Exists(assemblyPath) ? Assembly.LoadFrom(assemblyPath) : null;
        }

        private static void InitCefFlash()
        {
            Environment.SetEnvironmentVariable("ComSpec", GlobalData.EmptyExePath); //Remove black popup window

            var flashPath = GlobalData.SelectedFlashPath;
            LogHelper.LogInfo($"Slot {InstanceSlot} PPAPI: {flashPath}");
            var settings = new CefFlashSettings()
            {
                Locale = LanguageManager.GetLocale(LanguageManager.CurrentLanguage),
                LogFile = GlobalData.CefLogPath,
                CachePath = GlobalData.CachesPath,
                PpapiFlashPath = flashPath,
                BrowserSubprocessPath = GlobalData.SubprocessPath
            };

            if (GlobalData.Settings.FakeFlashVersionSetting.Enable)
            {
                settings.PpapiFlashVersion = GlobalData.Settings.FakeFlashVersionSetting.FlashVersion;
            }
            else
            {
                settings.PpapiFlashVersion = FileVersionInfo.GetVersionInfo(flashPath).FileVersion.Replace(',', '.');
            }

            if (GlobalData.Settings.UserAgentSetting.EnableCustom)
            {
                settings.UserAgent = GlobalData.Settings.UserAgentSetting.UserAgent;
            }

            if (GlobalData.Settings.ProxySettings.EnableProxy)
            {
                var proxySettings = GlobalData.Settings.ProxySettings;
                CefSharpSettings.Proxy = new ProxyOptions(proxySettings.IP, proxySettings.Port, proxySettings.UserName, proxySettings.Password);
            }

            if (GlobalData.Settings.DisableGpuAcceleration)
            {
                settings.CefCommandLineArgs["disable-gpu"] = "1";
                settings.CefCommandLineArgs["disable-gpu-compositing"] = "1";
                settings.CefCommandLineArgs["disable-gpu-vsync"] = "1";
            }

#if !DEBUG
            settings.LogSeverity = LogSeverity.Error;
#endif

            settings.CefCommandLineArgs["autoplay-policy"] = "no-user-gesture-required";
            Cef.Initialize(settings);
        }

        private static void OnTerminate()
        {
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= UserPreferenceChangedHandler;
            if (_dataInitialized)
            {
                GlobalData.SaveData();
            }

            if (Cef.IsInitialized)
            {
                Cef.Shutdown();
            }

            if (_restart)
            {
                LogHelper.LogInfo("Restarting application...");
                var startInfo = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName)
                {
                    UseShellExecute = false
                };
                startInfo.EnvironmentVariables[RestartSlot] = InstanceSlot.ToString();
                Process.Start(startInfo)?.Dispose();
            }
            else
            {
                LogHelper.LogInfo($"Application terminated, pid: {Process.GetCurrentProcess().Id}");
            }
        }

        public static void Restart()
        {
            _restart = true;
            Application.Current.Shutdown();
        }

        private static void RegisterServices()
        {
            SimpleIoc.Global.Register<ILogger>(() => new FileLogger(GlobalData.AppLogPath));
        }

        private static void UnregisterServices()
        {
            SimpleIoc.Global.Unregister<ILogger>();
        }
    }
}
