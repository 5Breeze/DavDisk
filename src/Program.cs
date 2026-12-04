using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

[assembly: System.Reflection.AssemblyTitle("DavDisk")]
[assembly: System.Reflection.AssemblyDescription("轻量 WebDAV 磁盘挂载工具")]
[assembly: System.Reflection.AssemblyVersion("1.2.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace DavDisk
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool silent = Array.Exists(args, value => value == "--silent");
            bool preview = Array.Exists(args, value => value == "--preview");
            bool created;
            using (Mutex instance = new Mutex(true, "Local\\DavDisk-" + System.Security.Principal.WindowsIdentity.GetCurrent().User.Value, out created))
            {
                if (!created) { if (!silent) MessageBox.Show("DavDisk 已在运行，请从系统托盘打开窗口。", "DavDisk"); return; }
                Application app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                MainWindow window = new MainWindow(preview, silent); app.MainWindow = window;
                app.DispatcherUnhandledException += delegate(object sender, DispatcherUnhandledExceptionEventArgs e) {
                    if (!silent || window.IsVisible) MessageBox.Show("操作失败：" + e.Exception.GetType().Name + "。请重试或重新打开程序。", "DavDisk");
                    e.Handled = true;
                };
                app.SessionEnding += delegate { window.EndSession(); };
                if (preview) window.Closed += delegate { app.Shutdown(); };
                if (!silent) window.Show();
                window.Dispatcher.BeginInvoke(new Action(async delegate { await window.InitializeAsync(); }));
                app.Run();
                GC.KeepAlive(instance);
            }
        }
        internal static void Open(string location)
        {
            Process.Start(new ProcessStartInfo(location) { UseShellExecute = true });
        }
    }
}
