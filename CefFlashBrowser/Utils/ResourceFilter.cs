using CefFlashBrowser.Data;
using CefSharp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace CefFlashBrowser.Utils
{
    internal sealed class ResourceFilter : FlashBrowser.Handlers.ResourceRequestHandlerFactory
    {
        private static string FileName => Path.Combine(GlobalData.DataPath, "resource-filter.txt");
        private static volatile HashSet<string> rules = Load();

        private static bool Valid(string line)
        {
            return Uri.TryCreate(line, UriKind.Absolute, out var uri)
                && (uri.Scheme == "http" || uri.Scheme == "https")
                && uri.UserInfo == "" && uri.Query == "" && uri.Fragment == ""
                && !line.Any(char.IsWhiteSpace) && !line.Contains("*") && !line.Contains("\\");
        }

        private static HashSet<string> Load()
        {
            try
            {
                return new HashSet<string>(File.ReadAllLines(FileName).Where(Valid)
                    .Select(s => new Uri(s).AbsoluteUri));
            }
            catch (IOException) { return new HashSet<string>(); }
            catch (UnauthorizedAccessException) { return new HashSet<string>(); }
        }

        public override bool HasHandlers => true;

        public override IResourceRequestHandler GetResourceRequestHandler(IWebBrowser web, IBrowser browser,
            IFrame frame, IRequest request, bool isNavigation, bool isDownload, string initiator, ref bool disableDefaultHandling)
        {
            var current = rules;
            if (current.Count == 0 || isNavigation || isDownload || request.Method != "GET") return null;
            switch (request.ResourceType)
            {
                case ResourceType.Image:
                case ResourceType.Stylesheet:
                case ResourceType.Script:
                case ResourceType.FontResource:
                    if (current.Contains(request.Url)) return new Block();
                    break;
            }
            return null;
        }

        private sealed class Block : CefSharp.Handler.ResourceRequestHandler
        {
            protected override CefReturnValue OnBeforeResourceLoad(IWebBrowser web, IBrowser browser,
                IFrame frame, IRequest request, IRequestCallback callback)
            {
                return CefReturnValue.Cancel;
            }
        }

        internal static void Edit(Window owner)
        {
            var dialog = new Window { Owner = owner, Title = "网页资源过滤", Width = 610, Height = 360,
                MinWidth = 420, MinHeight = 240, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var panel = new DockPanel { Margin = new Thickness(16) };
            dialog.Content = panel;
            var hint = new TextBlock { Text = "每行一个完整的 HTTP 或 HTTPS 地址，精确匹配图片、脚本、字体和样式表。\n仅对当前账号窗口生效。留空关闭过滤，保存后请刷新网页。",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,12) };
            DockPanel.SetDock(hint, Dock.Top);
            panel.Children.Add(hint);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0,12,0,0) };
            DockPanel.SetDock(buttons, Dock.Bottom);
            panel.Children.Add(buttons);
            var box = new TextBox { AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Text = string.Join(Environment.NewLine, rules.OrderBy(s => s)) };
            panel.Children.Add(box);
            var save = new Button { Content = "保存", Width = 82, Margin = new Thickness(0,0,8,0) };
            buttons.Children.Add(save);
            buttons.Children.Add(new Button { Content = "取消", Width = 82, IsCancel = true });
            save.Click += (sender, args) =>
            {
                var next = new HashSet<string>();
                int number = 0;
                foreach (var raw in box.Text.Split('\n'))
                {
                    number++;
                    var line = raw.Trim();
                    if (line.Length == 0) continue;
                    if (!Valid(line))
                    {
                        MessageBox.Show(dialog, $"第 {number} 行无效。请勿包含账号、查询参数、片段或通配符。");
                        return;
                    }
                    next.Add(new Uri(line).AbsoluteUri);
                }
                try
                {
                    File.WriteAllLines(FileName, next.OrderBy(s => s));
                    rules = next;
                    dialog.Close();
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    MessageBox.Show(dialog, "保存失败，请检查文件权限和可用空间。");
                }
            };
            dialog.ShowDialog();
        }
    }
}
