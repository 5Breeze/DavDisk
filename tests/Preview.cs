using System;
using System.Windows;

namespace DavDisk
{
    internal static class Preview
    {
        [STAThread]
        private static void Main()
        {
            Application app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            MainWindow window = new MainWindow(true, false);
            window.Title = "DavDisk · 界面预览（无真实连接）";
            window.Loaded += delegate {
                window.SetExpandedForPreview(true);
                ((System.Windows.Controls.Expander)window.Surface.FindName("LogExpander")).IsExpanded = true;
                ((System.Windows.Controls.TextBox)window.Surface.FindName("LogText")).Text = "界面检查：连接设置与运行记录同时展开。\r\n预览不会读取账号、连接服务器或挂载磁盘。\r\n右侧滚动条隐藏，鼠标滚轮可以继续查看内容。";
            };
            app.Run(window);
        }
    }
}
