namespace VeyraUI.Core.Imaging;

/// <summary>Reads .ico files (PNG-compressed and classic DIB entries) and returns the largest, best-quality image.</summary>
public static class IcoDecoder
{
    public static bool LooksLikeIco(ReadOnlySpan<byte> d) => d.Length >= 6 && d[0] == 0 && d[1] == 0 && d[2] == 1 && d[3] == 0;

    public static RgbaImage DecodeLargest(byte[] d)
    {
        if (!LooksLikeIco(d)) throw new InvalidDataException("Not an ICO file.");
        int count = d[4] | d[5] << 8;
        if (count == 0 || 6 + count * 16 > d.Length) throw new InvalidDataException("ICO directory is invalid.");

        var entries = new List<(int Size, int Bits, int Len, int Off)>();
        for (var i = 0; i < count; i++)
        {
            var e = 6 + i * 16;
            var size = d[e] == 0 ? 256 : d[e];
            var bits = d[e + 6] | d[e + 7] << 8;
            var len = BitConverter.ToInt32(d, e + 8); var off = BitConverter.ToInt32(d, e + 12);
            if (len <= 0 || off < 0 || (long)off + len > d.Length) continue;
            entries.Add((size, bits, len, off));
        }
        foreach (var e in entries.OrderByDescending(x => x.Size).ThenByDescending(x => x.Bits))
        {
            try
            {
                var data = d.AsSpan(e.Off, e.Len).ToArray();
                return PngDecoder.LooksLikePng(data) ? PngDecoder.Decode(data) : DecodeDib(data);
            }
            catch (InvalidDataException) { /* try the next entry */ }
        }
        throw new InvalidDataException("ICO contains no readable image.");
    }

    private static RgbaImage DecodeDib(byte[] d)
    {
        if (d.Length < 40 || BitConverter.ToInt32(d, 0) < 40) throw new InvalidDataException("Unsupported DIB header.");
        var hdr = BitConverter.ToInt32(d, 0);
        var w = BitConverter.ToInt32(d, 4); var h2 = BitConverter.ToInt32(d, 8);
        var bits = BitConverter.ToUInt16(d, 14); var comp = BitConverter.ToInt32(d, 16);
        var colors = BitConverter.ToInt32(d, 32);
        if (comp != 0 && comp != 3) throw new InvalidDataException("Compressed DIB icons are not supported.");
        var h = Math.Abs(h2) / 2;                    // an icon DIB stores XOR bitmap + AND mask, so the height is doubled
        if (w <= 0 || h <= 0) throw new InvalidDataException("Bad DIB size.");
        var img = new RgbaImage(w, h);

        var palCount = bits <= 8 ? (colors != 0 ? colors : 1 << bits) : 0;
        var palOff = hdr; var pixOff = palOff + palCount * 4;
        var rowBytes = ((w * bits + 31) / 32) * 4;
        if (pixOff + (long)rowBytes * h > d.Length) throw new InvalidDataException("DIB is truncated.");

        var hasAlpha = false;
        for (var y = 0; y < h; y++)
        {
            var row = pixOff + (h - 1 - y) * rowBytes;   // bottom-up
            for (var x = 0; x < w; x++)
            {
                byte r, g, b, a = 255;
                switch (bits)
                {
                    case 32: b = d[row + x * 4]; g = d[row + x * 4 + 1]; r = d[row + x * 4 + 2]; a = d[row + x * 4 + 3]; if (a != 0) hasAlpha = true; break;
                    case 24: b = d[row + x * 3]; g = d[row + x * 3 + 1]; r = d[row + x * 3 + 2]; break;
                    case 8: case 4: case 1:
                        var idx = bits == 8 ? d[row + x] : bits == 4 ? (d[row + x / 2] >> (x % 2 == 0 ? 4 : 0)) & 0xF : (d[row + x / 8] >> (7 - x % 8)) & 1;
                        var po = palOff + idx * 4; if (po + 3 >= d.Length) throw new InvalidDataException("Bad palette index.");
                        b = d[po]; g = d[po + 1]; r = d[po + 2]; break;
                    default: throw new InvalidDataException("Unsupported DIB bit depth.");
                }
                var o = img.Offset(x, y); img.Pixels[o] = r; img.Pixels[o + 1] = g; img.Pixels[o + 2] = b; img.Pixels[o + 3] = a;
            }
        }

        if (bits != 32 || !hasAlpha)   // transparency comes from the AND mask
        {
            var maskOff = pixOff + rowBytes * h; var maskRow = ((w + 31) / 32) * 4;
            if (maskOff + (long)maskRow * h <= d.Length)
                for (var y = 0; y < h; y++)
                    for (var x = 0; x < w; x++)
                    {
                        var bit = (d[maskOff + (h - 1 - y) * maskRow + x / 8] >> (7 - x % 8)) & 1;
                        img.Pixels[img.Offset(x, y) + 3] = (byte)(bit == 1 ? 0 : 255);
                    }
        }
        return img;
    }
}
