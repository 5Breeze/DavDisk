using System;

namespace DavDisk
{
    internal static class UiErrors
    {
        internal static bool MissingWinFsp(Exception error)
        {
            string message = error.Message;
            return message.IndexOf("cannot find winfsp", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        internal static string Message(Exception error)
        {
            if (MissingWinFsp(error)) return "尚未安装 WinFsp 挂载组件。安装后重新打开 DavDisk，再点击挂载。";
            if (error is OperationCanceledException) return "连接超时。请检查网络与地址；后台保留尚未确认的挂载。";
            return error.Message;
        }
    }
}
