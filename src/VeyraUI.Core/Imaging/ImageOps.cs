namespace VeyraUI.Core.Imaging;

public static class ImageLoader
{
    /// <summary>Loads PNG or ICO. SVG is recognised and rejected with a clear message (support needs a vector library; planned).</summary>
    public static RgbaImage Load(byte[] data)
    {
        if (PngDecoder.LooksLikePng(data)) return PngDecoder.Decode(data);
        if (IcoDecoder.LooksLikeIco(data)) return IcoDecoder.DecodeLargest(data);
        var head = System.Text.Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 512)).TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        if (head.StartsWith("<svg", StringComparison.OrdinalIgnoreCase) || (head.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) && head.Contains("<svg", StringComparison.OrdinalIgnoreCase)))
            throw new NotSupportedException("SVG logos are not supported yet. Use PNG or ICO for now.");
        throw new InvalidDataException("Unrecognised image format (PNG and ICO are supported).");
    }
}

public static class ImageOps
{
    /// <summary>High-quality resize: area averaging when shrinking, bilinear when enlarging. Alpha-correct (premultiplied math).</summary>
    public static RgbaImage Resize(RgbaImage src, int width, int height)
    {
        if (width == src.Width && height == src.Height) return new RgbaImage(width, height, src.Pixels);
        var dst = new RgbaImage(width, height);
        double sx = (double)src.Width / width, sy = (double)src.Height / height;
        var shrink = sx >= 1 && sy >= 1;

        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                double r = 0, g = 0, b = 0, a = 0, wsum = 0;
                if (shrink)
                {
                    double x0 = x * sx, x1 = (x + 1) * sx, y0 = y * sy, y1 = (y + 1) * sy;
                    for (var yy = (int)y0; yy < Math.Ceiling(y1) && yy < src.Height; yy++)
                    {
                        var wy = Math.Min(y1, yy + 1) - Math.Max(y0, yy);
                        for (var xx = (int)x0; xx < Math.Ceiling(x1) && xx < src.Width; xx++)
                        {
                            var wgt = wy * (Math.Min(x1, xx + 1) - Math.Max(x0, xx));
                            Acc(src, xx, yy, wgt, ref r, ref g, ref b, ref a);
                            wsum += wgt;
                        }
                    }
                }
                else
                {
                    double fx = Math.Clamp((x + 0.5) * sx - 0.5, 0, src.Width - 1), fy = Math.Clamp((y + 0.5) * sy - 0.5, 0, src.Height - 1);
                    int ix = (int)fx, iy = (int)fy, jx = Math.Min(ix + 1, src.Width - 1), jy = Math.Min(iy + 1, src.Height - 1);
                    double tx = fx - ix, ty = fy - iy;
                    foreach (var (px, py, wgt) in new[] { (ix, iy, (1 - tx) * (1 - ty)), (jx, iy, tx * (1 - ty)), (ix, jy, (1 - tx) * ty), (jx, jy, tx * ty) })
                    { Acc(src, px, py, wgt, ref r, ref g, ref b, ref a); wsum += wgt; }
                }
                var o = dst.Offset(x, y);
                if (a > 0 && wsum > 0)
                {
                    dst.Pixels[o] = (byte)Math.Clamp(Math.Round(r / a), 0, 255);
                    dst.Pixels[o + 1] = (byte)Math.Clamp(Math.Round(g / a), 0, 255);
                    dst.Pixels[o + 2] = (byte)Math.Clamp(Math.Round(b / a), 0, 255);
                    dst.Pixels[o + 3] = (byte)Math.Clamp(Math.Round(a / wsum), 0, 255);
                }
            }
        return dst;
    }

    private static void Acc(RgbaImage s, int x, int y, double w, ref double r, ref double g, ref double b, ref double a)
    {
        var o = s.Offset(x, y); double al = s.Pixels[o + 3] * w;      // premultiplied accumulation
        r += s.Pixels[o] * al; g += s.Pixels[o + 1] * al; b += s.Pixels[o + 2] * al; a += al;
    }

    /// <summary>Scales to fit inside maxW×maxH keeping the aspect ratio.</summary>
    public static RgbaImage Fit(RgbaImage src, int maxW, int maxH)
    {
        var scale = Math.Min((double)maxW / src.Width, (double)maxH / src.Height);
        return Resize(src, Math.Max(1, (int)Math.Round(src.Width * scale)), Math.Max(1, (int)Math.Round(src.Height * scale)));
    }

    public static byte[] ToPng(RgbaImage img) => Icons.PngWriter.EncodeRgba(img.Width, img.Height, img.Pixels);

    /// <summary>Source-over compositing of <paramref name="top"/> onto <paramref name="dst"/> at (x0,y0).</summary>
    public static void Draw(RgbaImage dst, RgbaImage top, int x0, int y0)
    {
        for (var y = 0; y < top.Height; y++)
        {
            var dy = y0 + y; if (dy < 0 || dy >= dst.Height) continue;
            for (var x = 0; x < top.Width; x++)
            {
                var dx = x0 + x; if (dx < 0 || dx >= dst.Width) continue;
                var s = top.Offset(x, y); var d = dst.Offset(dx, dy);
                Blend(dst.Pixels, d, top.Pixels[s], top.Pixels[s + 1], top.Pixels[s + 2], top.Pixels[s + 3] / 255.0);
            }
        }
    }

    public static void Blend(byte[] px, int o, double r, double g, double b, double a)
    {
        if (a <= 0) return;
        var da = px[o + 3] / 255.0;
        var oa = a + da * (1 - a);
        px[o] = (byte)Math.Clamp(Math.Round((r * a + px[o] * da * (1 - a)) / oa), 0, 255);
        px[o + 1] = (byte)Math.Clamp(Math.Round((g * a + px[o + 1] * da * (1 - a)) / oa), 0, 255);
        px[o + 2] = (byte)Math.Clamp(Math.Round((b * a + px[o + 2] * da * (1 - a)) / oa), 0, 255);
        px[o + 3] = (byte)Math.Clamp(Math.Round(oa * 255), 0, 255);
    }
}

/// <summary>Gets the real icon of a program file. Windows: the shell/GDI; tests: a fake.</summary>
public interface IIconExtractor
{
    RgbaImage? Extract(string path, int index = 0, int size = 256);
}
