using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;

internal static class IconBuilder
{
    private static double Number(XmlElement e, string key) { return double.Parse(e.GetAttribute(key), CultureInfo.InvariantCulture); }
    private static Brush Paint(XmlElement e, string key, Brush gradient)
    {
        string value = e.GetAttribute(key);
        if (value == "none" || value == "") return null;
        if (value == "url(#tile)") return gradient;
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
    }
    private static byte[] Render(XmlDocument source, int size, string theme)
    {
        XmlNamespaceManager ns = new XmlNamespaceManager(source.NameTable); ns.AddNamespace("s", "http://www.w3.org/2000/svg");
        LinearGradientBrush tile = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        foreach (XmlElement stop in source.SelectNodes("/s:svg/s:defs/s:linearGradient/s:stop", ns))
            tile.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(stop.GetAttribute("stop-color")), Number(stop, "offset")));
        if (theme != null) {
            tile.GradientStops.Clear();
            tile.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(theme == "mounted" ? "#2CA784" : "#8591A3"), 0));
            tile.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(theme == "mounted" ? "#14775E" : "#5F6B7F"), 1));
        }
        DrawingVisual drawing = new DrawingVisual();
        using (DrawingContext context = drawing.RenderOpen())
        {
            context.PushTransform(new ScaleTransform(size / 64.0, size / 64.0));
            foreach (XmlNode node in source.DocumentElement.ChildNodes)
            {
                XmlElement e = node as XmlElement; if (e == null || e.LocalName == "defs") continue;
                Brush fill = Paint(e, "fill", tile), stroke = Paint(e, "stroke", tile);
                Pen pen = stroke == null ? null : new Pen(stroke, Number(e, "stroke-width")) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                if (e.LocalName == "rect") context.DrawRoundedRectangle(fill, pen, new Rect(Number(e, "x"), Number(e, "y"), Number(e, "width"), Number(e, "height")), Number(e, "rx"), Number(e, "rx"));
                else if (e.LocalName == "path") context.DrawGeometry(fill, pen, Geometry.Parse(e.GetAttribute("d")));
                else if (e.LocalName == "circle") context.DrawEllipse(fill, pen, new Point(Number(e, "cx"), Number(e, "cy")), Number(e, "r"), Number(e, "r"));
            }
            context.Pop();
        }
        RenderTargetBitmap bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32); bitmap.Render(drawing);
        PngBitmapEncoder png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
        using (MemoryStream output = new MemoryStream()) { png.Save(output); return output.ToArray(); }
    }
    [STAThread]
    private static int Main(string[] args)
    {
        XmlDocument source = new XmlDocument { XmlResolver = null }; source.Load(args[0]);
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        string directory = Path.GetDirectoryName(args[0]);
        foreach (string theme in new string[] { null, "mounted", "unmounted" }) WriteIcon(source, directory, sizes, theme);
        Console.WriteLine("Drawn original SVG icon and green/gray tray states at " + string.Join(", ", sizes) + " px.");
        return 0;
    }
    private static void WriteIcon(XmlDocument source, string directory, int[] sizes, string theme)
    {
        List<byte[]> frames = new List<byte[]>(); foreach (int size in sizes) frames.Add(Render(source, size, theme));
        string name = theme == null ? "DavDisk" : "DavDisk-" + theme;
        File.WriteAllBytes(Path.Combine(directory, name + ".png"), frames[frames.Count - 1]);
        using (BinaryWriter ico = new BinaryWriter(File.Create(Path.Combine(directory, name + ".ico"))))
        {
            ico.Write((ushort)0); ico.Write((ushort)1); ico.Write((ushort)sizes.Length);
            int offset = 6 + sizes.Length * 16;
            for (int i = 0; i < sizes.Length; i++)
            {
                ico.Write((byte)(sizes[i] == 256 ? 0 : sizes[i])); ico.Write((byte)(sizes[i] == 256 ? 0 : sizes[i])); ico.Write((byte)0); ico.Write((byte)0);
                ico.Write((ushort)1); ico.Write((ushort)32); ico.Write(frames[i].Length); ico.Write(offset); offset += frames[i].Length;
            }
            foreach (byte[] frame in frames) ico.Write(frame);
        }
    }
}
