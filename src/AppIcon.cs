using System;
using System.IO;
using System.Reflection;
using System.Windows.Media.Imaging;

namespace DavDisk
{
    internal static class AppIcon
    {
        internal static BitmapSource Image()
        {
            using (Stream stream = Open("DavDisk.Icon.png"))
            {
                BitmapFrame frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                frame.Freeze(); return frame;
            }
        }
        internal static System.Drawing.Icon Tray() { return Tray(false); }
        internal static System.Drawing.Icon Tray(bool mounted)
        {
            using (Stream stream = Open(mounted ? "DavDisk.Mounted.ico" : "DavDisk.Unmounted.ico"))
            using (System.Drawing.Icon icon = new System.Drawing.Icon(stream, System.Windows.Forms.SystemInformation.SmallIconSize))
                return (System.Drawing.Icon)icon.Clone();
        }
        private static Stream Open(string resource)
        {
            Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
            if (stream == null) throw new InvalidOperationException("缺少品牌图标资源。");
            return stream;
        }
    }
}
