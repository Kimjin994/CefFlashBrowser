using CefFlashBrowser.Data;
using CefFlashBrowser.Utils;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace CefFlashBrowser
{
    /// <summary>
    /// App.xaml 的交互逻辑
    /// </summary>
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            if (GlobalData.Settings.DisableGpuAccelerationWPF)
            {
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            }

            if (GlobalData.Settings.FirstStart)
            {
                if (WindowManager.ShowSelectLanguageDialog())
                {
                    GlobalData.Settings.FirstStart = false;
                    WindowManager.ShowMainWindow();
                }
                else
                {
                    Shutdown();
                    return;
                }
            }
            else if (e.Args.Length == 0)
            {
                WindowManager.ShowMainWindow();
            }
            else
            {
                ExecuteArguments(e.Args);
                GlobalData.IsStartWithoutMainWindow = true;
            }

            ShutdownMode = ShutdownMode.OnLastWindowClose;
        }

        private void ExecuteArguments(string[] args)
        {
            if (args.Length == 0)
            {
                WindowManager.ShowMainWindow();
                GlobalData.IsStartWithoutMainWindow = false;
            }
            else
            {
                foreach (var arg in args)
                {
                    if (UrlHelper.IsLocalSwfFile(arg))
                    {
                        WindowManager.ShowSwfPlayer(arg);
                    }
                    else if (UrlHelper.IsLocalSolFile(arg))
                    {
                        WindowManager.ShowSolEditorWindow(arg);
                    }
                    else // open browser for other urls
                    {
                        WindowManager.ShowBrowser(arg);
                    }
                }
            }
        }
    }
}
