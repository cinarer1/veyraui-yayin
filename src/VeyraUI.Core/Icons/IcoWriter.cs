namespace VeyraUI.Core.Icons;

/// <summary>Builds a multi-resolution .ico whose images are PNG-compressed (supported by Windows Vista and later).</summary>
public static class IcoWriter
{
    public static byte[] Build(IReadOnlyList<(int Size, byte[] Png)> images)
    {
        if (images.Count == 0) throw new ArgumentException("At least one image is required.");
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((ushort)0);
        w.Write((ushort)1);
        w.Write((ushort)images.Count);

        var offset = 6 + 16 * images.Count;
        foreach (var (size, png) in images)
        {
            if (size is < 1 or > 256) throw new ArgumentOutOfRangeException(nameof(images), "ICO sizes must be 1..256.");
            w.Write((byte)(size == 256 ? 0 : size));
            w.Write((byte)(size == 256 ? 0 : size));
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((ushort)1);
            w.Write((ushort)32);
            w.Write((uint)png.Length);
            w.Write((uint)offset);
            offset += png.Length;
        }
        foreach (var (_, png) in images) w.Write(png);
        w.Flush();
        return ms.ToArray();
    }

    public static readonly int[] StandardSizes = [16, 24, 32, 48, 64, 128, 256];
}
