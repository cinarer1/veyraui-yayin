namespace VeyraUI.Core.Imaging;

/// <summary>8-bit RGBA image, straight (non-premultiplied) alpha, row-major.</summary>
public sealed class RgbaImage
{
    public const int MaxDimension = 16384;
    public const long MaxPixels = 40_000_000;

    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }

    public RgbaImage(int width, int height)
    {
        if (width <= 0 || height <= 0 || width > MaxDimension || height > MaxDimension || (long)width * height > MaxPixels)
            throw new InvalidDataException($"Unsupported image size {width}x{height}.");
        Width = width; Height = height; Pixels = new byte[width * height * 4];
    }

    public RgbaImage(int width, int height, byte[] pixels) : this(width, height)
    {
        if (pixels.Length != Pixels.Length) throw new ArgumentException("Pixel buffer size mismatch.");
        Buffer.BlockCopy(pixels, 0, Pixels, 0, pixels.Length);
    }

    public int Offset(int x, int y) => (y * Width + x) * 4;

    /// <summary>Share of pixels that are not fully transparent (0..1). Useful to detect an empty/blank extraction.</summary>
    public double OpaqueShare()
    {
        var n = 0;
        for (var i = 3; i < Pixels.Length; i += 4) if (Pixels[i] > 0) n++;
        return (double)n / (Width * Height);
    }
}
