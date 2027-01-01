using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

// Draw the same 3.5-inch disk at native taskbar, tray and dashboard sizes.
internal static class IconMaker
{
    static Color Ink(string hex) { return ColorTranslator.FromHtml("#" + hex); }

    static void Fill(Graphics g, string color, int x, int y, int w, int h, int r)
    {
        using (Brush b = new SolidBrush(Ink(color)))
        using (GraphicsPath p = new GraphicsPath())
        {
            if (r == 0) { g.FillRectangle(b, x, y, w, h); return; }
            int d = 2 * r;
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            g.FillPath(b, p);
        }
    }
    static byte[] Draw(int size)
    {
        using (Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        using (Graphics g = Graphics.FromImage(bmp))
        using (MemoryStream png = new MemoryStream())
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(size / 256f, size / 256f);
            using (GraphicsPath shell = new GraphicsPath())
            {
                shell.AddArc(10, 9, 20, 20, 180, 90);
                shell.AddLine(20, 9, 210, 9);
                shell.AddLine(210, 9, 246, 45);
                shell.AddArc(226, 221, 20, 20, 0, 90);
                shell.AddArc(10, 221, 20, 20, 90, 90);
                shell.CloseFigure();
                g.TranslateTransform(0, 6);
                using (var side = new SolidBrush(Ink("403391"))) g.FillPath(side, shell);
                g.TranslateTransform(0, -6);
                using (var surface = new LinearGradientBrush(new Point(15, 2), new Point(170, 250),
                    Ink("B5ABFF"), Ink("6957D9"))) g.FillPath(surface, shell);
                if (size >= 48)
                    using (var edge = new Pen(Ink("C7BEFF"), 2)) g.DrawPath(edge, shell);
            }
            Fill(g, "4E41A5", 50, 9, 150, 93, 6);
            Fill(g, "28234E", 56, 9, 140, 89, 5);
            Fill(g, "DAE0F0", 76, 9, 119, 87, 4);
            Fill(g, "24233D", 148, 21, 30, 64, 3);
            if (size >= 48)
            {
                Fill(g, "B7BFD5", 80, 89, 111, 4, 2);
                Fill(g, "FDFDFF", 82, 13, 109, 3, 1);
                Fill(g, "37305F", 22, 207, 13, 15, 2);
                Fill(g, "37305F", 221, 207, 13, 15, 2);
                Fill(g, "C5B9FF", 23, 61, 12, 4, 2);
                g.FillPolygon(Brushes.White, new Point[] {new Point(20, 51), new Point(29, 39), new Point(38, 51)});
            }
            Fill(g, "4C409D", 40, 117, 176, 124, 8);
            Fill(g, "FFF9EF", 45, 121, 166, 118, 5);
            Fill(g, "FF9371", 45, 121, 166, 25, 4);
            Fill(g, "FF9371", 45, 133, 166, 13, 0);
            Fill(g, "716B91", 62, 164, 132, 6, 3);
            Fill(g, "AAA6BB", 62, 185, 109, 6, 3);
            if (size >= 32) Fill(g, "C3BCCB", 62, 206, 132, 5, 2);
            bmp.Save(png, ImageFormat.Png);
            return png.ToArray();
        }
    }
    public static void Main(string[] args)
    {
        int[] sizes = {16, 20, 24, 32, 40, 48, 64, 128, 256};
        byte[][] frames = Array.ConvertAll(sizes, Draw);
        using (var w = new BinaryWriter(File.Create(args[0])))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)sizes[i]); w.Write((byte)sizes[i]); w.Write((short)0);
                w.Write((short)1); w.Write((short)32); w.Write(frames[i].Length);
                w.Write(offset);
                offset += frames[i].Length;
            }
            foreach (byte[] frame in frames) w.Write(frame);
        }
    }
}
