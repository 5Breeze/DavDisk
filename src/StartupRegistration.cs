using System;
using Microsoft.Win32;

namespace DavDisk
{
    internal static class StartupRegistration
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        internal static string CommandLine(string executable, bool silent)
        {
            return Backend.Quote(executable) + " --startup" + (silent ? " --silent" : "");
        }
        internal static void Apply(Settings settings, string executable)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (key == null) throw new InvalidOperationException("无法访问当前用户的登录启动项。");
                if (settings.StartAtLogin) key.SetValue("DavDisk", CommandLine(executable, settings.SilentStart), RegistryValueKind.String);
                else key.DeleteValue("DavDisk", false);
            }
        }
    }
}
