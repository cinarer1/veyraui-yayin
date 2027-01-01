using VeyraUI.Core.Icons;
using VeyraUI.Core.Settings;

namespace VeyraUI.Core.Imaging;

/// <summary>
/// Draws the folder icon: a Windows-11-style yellow folder with the logo on a small plate (default), or the logo alone.
/// Everything is drawn procedurally (no artwork files) at 256×256 and scaled down for the smaller ICO sizes.
/// </summary>
public static class FolderIconRenderer
{
    public const int Master = 256;
    public static readonly int[] IcoSizes = [16, 24, 32, 48, 64, 128, 256];

    public static RgbaImage Render(RgbaImage? logo, FolderIconStyle style)
    {
        var img = new RgbaImage(Master, Master);
        if (logo != null && style == FolderIconStyle.LogoOnly)
        {
            var fit = ImageOps.Fit(logo, 236, 236);
            ImageOps.Draw(img, fit, (Master - fit.Width) / 2, (Master - fit.Height) / 2);
            return img;
        }

        DrawFolder(img);
        if (logo != null)
        {
            const double bx0 = 126, by0 = 112, bx1 = 232, by1 = 218, br = 22;
            Shape(img, (x, y) => Sdf(x, y, bx0, by0 + 4, bx1, by1 + 4, br), 0, 0, 0, 0.28, soft: 9);           // plate shadow
            Shape(img, (x, y) => Sdf(x, y, bx0, by0, bx1, by1, br), 255, 255, 255, 0.94, soft: 0);              // plate
            var fit = ImageOps.Fit(logo, 78, 78);
            ImageOps.Draw(img, fit, (int)((bx0 + bx1) / 2 - fit.Width / 2.0), (int)((by0 + by1) / 2 - fit.Height / 2.0));
        }
        return img;
    }

    public static byte[] BuildIco(RgbaImage? logo, FolderIconStyle style)
    {
        var master = Render(logo, style);
        var entries = IcoSizes.Select(s => (s, ImageOps.ToPng(s == Master ? master : ImageOps.Resize(master, s, s)))).ToList();
        return IcoWriter.Build(entries);
    }

    private static void DrawFolder(RgbaImage img)
    {
        // soft shadow under the whole folder
        Shape(img, (x, y) => Sdf(x, y, 14, 90, 242, 226, 16), 0, 0, 0, 0.26, soft: 12);

        // back panel + tab (darker amber, vertical gradient)
        double Back(double x, double y) => Math.Min(Sdf(x, y, 14, 58, 242, 214, 16), Sdf(x, y, 14, 36, 116, 84, 13));
        Gradient(img, Back, (222, 150, 18), (196, 124, 8), 36, 214);

        // front panel (light yellow, gradient) with a thin highlight along the top edge
        double Front(double x, double y) => Sdf(x, y, 14, 82, 242, 220, 16);
        Gradient(img, Front, (255, 218, 110), (244, 182, 52), 82, 220);
        Shape(img, (x, y) => Math.Max(Front(x, y), Math.Max(y - 87.0, 82.0 - y)), 255, 255, 255, 0.35, soft: 0);   // intersection: inside the panel AND within 5px of its top edge
    }

    private static double Sdf(double px, double py, double x0, double y0, double x1, double y1, double r)
    {
        double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2, hx = (x1 - x0) / 2 - r, hy = (y1 - y0) / 2 - r;
        double qx = Math.Abs(px - cx) - hx, qy = Math.Abs(py - cy) - hy;
        return Math.Sqrt(Math.Max(qx, 0) * Math.Max(qx, 0) + Math.Max(qy, 0) * Math.Max(qy, 0)) + Math.Min(Math.Max(qx, qy), 0) - r;
    }

    /// <summary>Fills where sdf &lt; 0. With soft &gt; 0 the edge fades over that many pixels (used for shadows).</summary>
    private static void Shape(RgbaImage img, Func<double, double, double> sdf, double r, double g, double b, double alpha, double soft)
    {
        for (var y = 0; y < img.Height; y++)
            for (var x = 0; x < img.Width; x++)
            {
                var d = sdf(x + 0.5, y + 0.5);
                double cov = soft > 0 ? Math.Clamp(0.5 - d / (2 * soft), 0, 1) : Math.Clamp(0.5 - d, 0, 1);
                if (cov > 0) ImageOps.Blend(img.Pixels, img.Offset(x, y), r, g, b, cov * alpha);
            }
    }

    private static void Gradient(RgbaImage img, Func<double, double, double> sdf, (int R, int G, int B) top, (int R, int G, int B) bottom, double y0, double y1)
    {
        for (var y = 0; y < img.Height; y++)
        {
            var t = Math.Clamp((y + 0.5 - y0) / (y1 - y0), 0, 1);
            double r = top.R + (bottom.R - top.R) * t, g = top.G + (bottom.G - top.G) * t, b = top.B + (bottom.B - top.B) * t;
            for (var x = 0; x < img.Width; x++)
            {
                var cov = Math.Clamp(0.5 - sdf(x + 0.5, y + 0.5), 0, 1);
                if (cov > 0) ImageOps.Blend(img.Pixels, img.Offset(x, y), r, g, b, cov);
            }
        }
    }
}
