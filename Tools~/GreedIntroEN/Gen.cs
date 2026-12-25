// 產生「貪_機制說明圖_EN.png」：以中文原圖為底，蓋掉中文、寫上英文。
// 用法：powershell -File run.ps1 Gen.cs <中文原圖> <輸出> <京華老宋體 ttf>
// 輸出最後一行會印出三個按鍵圖示（LevelIntroPanel 的 Glyph_*）在英文版該放的位置（錨點比例）。
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

public static class GreedGen
{
    static Bitmap src, outp;
    static Graphics g;
    static FontFamily fam;
    static StringFormat fmt;

    static int Cl(double v) { return v < 0 ? 0 : v > 255 ? 255 : (int)Math.Round(v); }

    // 逐列：用左右兩端的原圖顏色線性內插補底
    static void LerpRows(int x0, int x1, int y0, int y1, int sl, int sr)
    {
        for (int y = y0; y <= y1; y++)
        {
            Color a = src.GetPixel(sl, y), b = src.GetPixel(sr, y);
            for (int x = x0; x <= x1; x++)
            {
                double t = (x - sl) / (double)(sr - sl);
                outp.SetPixel(x, y, Color.FromArgb(255, Cl(a.R + (b.R - a.R) * t), Cl(a.G + (b.G - a.G) * t), Cl(a.B + (b.B - a.B) * t)));
            }
        }
    }
    static void CopyPatch(int sx, int sy, int w, int h, int dx, int dy)
    {
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) outp.SetPixel(dx + x, dy + y, src.GetPixel(sx + x, sy + y));
    }
    static void BlendSeam(int x, int y0, int y1, int band)
    {
        for (int y = y0; y <= y1; y++)
        {
            Color l = outp.GetPixel(x - band, y), r = outp.GetPixel(x + band, y);
            for (int i = -band; i <= band; i++)
            {
                double t = (i + band) / (2.0 * band), k = 1 - Math.Abs(i) / (double)band;
                Color c = outp.GetPixel(x + i, y);
                double mr = l.R + (r.R - l.R) * t, mg = l.G + (r.G - l.G) * t, mb = l.B + (r.B - l.B) * t;
                outp.SetPixel(x + i, y, Color.FromArgb(255, Cl(c.R + (mr - c.R) * k), Cl(c.G + (mg - c.G) * k), Cl(c.B + (mb - c.B) * k)));
            }
        }
    }
    static double[] Avg(Bitmap b, int x0, int x1, int y0, int y1)
    {
        double[] s = new double[3]; int n = 0;
        for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) { var c = b.GetPixel(x, y); s[0] += c.R; s[1] += c.G; s[2] += c.B; n++; }
        return new[] { s[0] / n, s[1] / n, s[2] / n };
    }
    static void Shift(int x, int y, double r, double gg, double b)
    {
        var c = outp.GetPixel(x, y); outp.SetPixel(x, y, Color.FromArgb(255, Cl(c.R + r), Cl(c.G + gg), Cl(c.B + b)));
    }
    // 補丁亮度校正：左右邊緣（逐列）＋上下邊緣（逐欄）對齊原圖
    static void MatchEdges(int x0, int x1, int y0, int y1)
    {
        for (int y = y0; y <= y1; y++)
        {
            var sl = Avg(src, x0 - 9, x0 - 1, y - 3, y + 3); var ol = Avg(outp, x0, x0 + 8, y - 3, y + 3);
            var sr = Avg(src, x1 + 1, x1 + 9, y - 3, y + 3); var or = Avg(outp, x1 - 8, x1, y - 3, y + 3);
            for (int x = x0; x <= x1; x++)
            {
                double t = (x - x0) / (double)(x1 - x0);
                Shift(x, y, (sl[0] - ol[0]) * (1 - t) + (sr[0] - or[0]) * t, (sl[1] - ol[1]) * (1 - t) + (sr[1] - or[1]) * t, (sl[2] - ol[2]) * (1 - t) + (sr[2] - or[2]) * t);
            }
        }
        for (int x = x0; x <= x1; x++)
        {
            var st = Avg(src, x - 6, x + 6, y0 - 7, y0 - 1); var ot = Avg(outp, x - 6, x + 6, y0, y0 + 6);
            var sb = Avg(src, x - 6, x + 6, y1 + 1, y1 + 7); var ob = Avg(outp, x - 6, x + 6, y1 - 6, y1);
            for (int y = y0; y <= y1; y++)
            {
                double t = (y - y0) / (double)(y1 - y0);
                Shift(x, y, (st[0] - ot[0]) * (1 - t) + (sb[0] - ob[0]) * t, (st[1] - ot[1]) * (1 - t) + (sb[1] - ob[1]) * t, (st[2] - ot[2]) * (1 - t) + (sb[2] - ob[2]) * t);
            }
        }
    }

    static Font F(float px) { return new Font(fam, px, FontStyle.Regular, GraphicsUnit.Pixel); }
    static float SpaceW(Font f) { return f.Size * 0.28f; }
    static float Measure(string text, float size)
    {
        using (var f = F(size))
        {
            float w = 0; var words = text.Split(' ');
            for (int i = 0; i < words.Length; i++) { w += g.MeasureString(words[i], f, 10000, fmt).Width; if (i < words.Length - 1) w += SpaceW(f); }
            return w;
        }
    }
    static float FitSize(string text, float size, float maxW) { while (size > 10 && Measure(text, size) > maxW) size -= 1; return size; }
    // 回傳文字寬度
    static float Draw(string text, float size, float x, float yCenter, Brush brush, float shadow, bool center)
    {
        using (var f = F(size))
        {
            float w = Measure(text, size);
            float h = g.MeasureString("Ag", f, 10000, fmt).Height;
            if (center) x -= w / 2;
            float y = yCenter - h / 2, cx = x;
            foreach (var word in text.Split(' '))
            {
                if (shadow > 0)
                    using (var sb = new SolidBrush(Color.FromArgb(60, 0, 0, 0)))
                        foreach (var o in new[] { new PointF(1, 2), new PointF(2, 3), new PointF(3, 4), new PointF(0, 3), new PointF(3, 1), new PointF(4, 5) })
                            g.DrawString(word, f, sb, cx + o.X * shadow / 3f, y + o.Y * shadow / 3f, fmt);
                g.DrawString(word, f, brush, cx, y, fmt);
                cx += g.MeasureString(word, f, 10000, fmt).Width + SpaceW(f);
            }
            return w;
        }
    }
    static Brush Grad(float y0, float y1) { return new LinearGradientBrush(new PointF(0, y0), new PointF(0, y1), Color.FromArgb(255, 0xFA, 0xEE, 0xCF), Color.FromArgb(255, 0xC9, 0xA9, 0x70)); }
    static string Anchor(float cx, float cy, float w, float h, int W, int H)
    {
        // Unity 錨點：x 由左到右、y 由下到上
        return string.Format("min=({0:F4},{1:F4}) max=({2:F4},{3:F4})", (cx - w / 2) / W, 1 - (cy + h / 2) / H, (cx + w / 2) / W, 1 - (cy - h / 2) / H);
    }

    public static string Run(string srcPath, string dstPath, string fontPath)
    {
        src = new Bitmap(srcPath);
        outp = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        using (var g0 = Graphics.FromImage(outp)) g0.DrawImage(src, 0, 0, src.Width, src.Height);

        // ---- 清除中文 ----
        CopyPatch(1290, 84, 500, 92, 262, 84);
        CopyPatch(1290, 84, 500, 92, 762, 84);
        BlendSeam(762, 84, 175, 20);
        MatchEdges(262, 1261, 84, 175);
        LerpRows(128, 590, 612, 782, 122, 597);
        LerpRows(728, 1190, 612, 782, 722, 1197);
        LerpRows(1328, 1790, 612, 782, 1322, 1797);
        LerpRows(137, 207, 431, 460, 134, 210);
        LerpRows(737, 807, 417, 446, 734, 810);
        LerpRows(918, 1002, 808, 846, 914, 1006);
        LerpRows(410, 1250, 884, 986, 404, 1300);

        // ---- 寫英文 ----
        g = Graphics.FromImage(outp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var pfc = new PrivateFontCollection(); pfc.AddFontFile(fontPath); fam = pfc.Families[0];
        fmt = (StringFormat)StringFormat.GenericTypographic.Clone();
        fmt.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;

        var white = new SolidBrush(Color.FromArgb(255, 0xEE, 0xE8, 0xDE));
        var orange = new SolidBrush(Color.FromArgb(255, 0xF0, 0x96, 0x3C));
        var cream = new SolidBrush(Color.FromArgb(255, 0xF2, 0xE6, 0xC8));

        string head = "Keep the scale balanced, then strike the demon!";
        Draw(head, FitSize(head, 62, 1480), 282, 132, Grad(100, 165), 4, false);
        Draw("G R E E D", 22, 173, 194, Grad(184, 204), 2, true);

        // 卡片：卡 1、2 標題後面要接按鍵圖示（84px 寬，前面留 12px），全部要收在卡片內框（x+450）
        const float icon = 84, gap = 12, cardW = 448;
        string[] titles = { "Collect Money Bags", "Attack the Demon", "Demon Flips the Scale" };
        string[] descs = { "Put money bags on the right pan", "Once balanced, 12 seconds to strike", "Money bags respawn. Go again!" };
        float ts = Math.Min(FitSize(titles[0], 60, cardW - gap - icon), FitSize(titles[1], 60, cardW - gap - icon));
        ts = Math.Min(ts, FitSize(titles[2], 60, cardW));
        float ds = 32; foreach (var d in descs) ds = Math.Min(ds, FitSize(d, 32, cardW));
        int[] xs = { 150, 750, 1350 };
        float[] titleEnd = new float[3];
        for (int i = 0; i < 3; i++)
        {
            titleEnd[i] = xs[i] + Draw(titles[i], ts, xs[i], 664, Grad(640, 692), 4, false);
            Draw(descs[i], ds, xs[i], 748, white, 2, false);
        }
        float ss = FitSize("Statue", 22, 62);
        Draw("Statue", ss, 172, 446, cream, 0, true);
        Draw("Statue", ss, 772, 432, cream, 0, true);
        Draw("Loop", FitSize("Loop", 28, 76), 960, 828, cream, 0, true);

        // 警告條：第二行「Hit the scale [圖示] 5 times to reset it.」中間留 42px 圖示空位
        string w1 = "Scale tilted toward the money bags?", w2 = "The demon becomes nearly invulnerable.";
        float wa = Draw(w1, 36, 422, 908, orange, 2, false);
        Draw(w2, FitSize(w2, 32, 1770 - 422 - wa - 20), 422 + wa + 20, 910, white, 2, false);
        const float wIcon = 42, wGap = 10;
        float a3 = Draw("Hit the scale", 32, 422, 958, white, 2, false);
        float iconX = 422 + a3 + wGap + wIcon / 2;
        Draw("5 times to reset it.", 32, 422 + a3 + wGap + wIcon + wGap, 958, white, 2, false);

        g.Dispose();
        outp.Save(dstPath, ImageFormat.Png);
        int W = outp.Width, H = outp.Height;
        outp.Dispose(); src.Dispose();
        return "titleSize=" + ts + " descSize=" + ds
            + "\nCard1 " + Anchor(titleEnd[0] + gap + icon / 2, 666, icon, icon, W, H)
            + "\nCard2 " + Anchor(titleEnd[1] + gap + icon / 2, 666, icon, icon, W, H)
            + "\nWarning " + Anchor(iconX, 958, wIcon, wIcon, W, H);
    }
}
