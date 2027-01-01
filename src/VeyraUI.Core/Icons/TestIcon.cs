namespace VeyraUI.Core.Icons;

/// <summary>Generates a simple coloured badge so folder-icon experiments need no external image files.</summary>
public static class TestIcon
{
    public static byte[] RenderPng(int size, (byte R, byte G, byte B) c1, (byte R, byte G, byte B) c2)
    {
        var px = new byte[size * size * 4];
        var half = size / 2.0;
        var edge = half - 0.5;
        var ringR = size * 0.28;
        var ringW = Math.Max(1.0, size * 0.045);

        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            double dx = x + 0.5 - half, dy = y + 0.5 - half;
            var d = Math.Sqrt(dx * dx + dy * dy);
            var alpha = Math.Clamp(edge - d + 0.5, 0, 1);
            var t = (x + y) / (2.0 * size);
            double r = c1.R + (c2.R - c1.R) * t, g = c1.G + (c2.G - c1.G) * t, b = c1.B + (c2.B - c1.B) * t;
            var ring = Math.Clamp(1 - Math.Abs(d - ringR) / ringW, 0, 1) * 0.9;
            r += (255 - r) * ring; g += (255 - g) * ring; b += (255 - b) * ring;
            var i = (y * size + x) * 4;
            px[i] = (byte)r; px[i + 1] = (byte)g; px[i + 2] = (byte)b; px[i + 3] = (byte)(alpha * 255);
        }
        return PngWriter.EncodeRgba(size, size, px);
    }

    /// <summary>A 256×256 sample logo as PNG bytes (used by self-tests and diagnostics).</summary>
    public static byte[] RenderPngBytes() => RenderPng(256, (30, 90, 200), (90, 200, 255));

    public static byte[] BuildIco((byte R, byte G, byte B) c1, (byte R, byte G, byte B) c2)
        => IcoWriter.Build(IcoWriter.StandardSizes.Select(s => (s, RenderPng(s, c1, c2))).ToList());
}
