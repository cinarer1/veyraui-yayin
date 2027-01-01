using System.IO.Compression;
using VeyraUI.Core.Icons;

namespace VeyraUI.Core.Imaging;

/// <summary>
/// Dependency-free PNG reader: all colour types (gray, RGB, palette, gray+alpha, RGBA), bit depths 1-16, tRNS transparency,
/// Adam7 interlacing, CRC verification and size limits (a hostile file cannot exhaust memory).
/// </summary>
public static class PngDecoder
{
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static bool LooksLikePng(ReadOnlySpan<byte> d) => d.Length >= 8 && d[..8].SequenceEqual(Signature);

    public static RgbaImage Decode(byte[] d)
    {
        if (!LooksLikePng(d)) throw new InvalidDataException("Not a PNG file.");
        int w = 0, h = 0, depth = 0, ctype = -1, interlace = 0;
        byte[]? plte = null, trns = null;
        using var idat = new MemoryStream();

        var p = 8; var sawEnd = false;
        while (p + 12 <= d.Length)
        {
            var len = (int)BE(d, p);
            if (len < 0 || (long)p + 12 + len > d.Length) throw new InvalidDataException("PNG is truncated.");
            var type = System.Text.Encoding.ASCII.GetString(d, p + 4, 4);
            if (BE(d, p + 8 + len) != PngWriter.Crc32(d.AsSpan(p + 4, 4 + len))) throw new InvalidDataException($"PNG chunk {type} is corrupt (CRC).");
            var data = d.AsSpan(p + 8, len);
            switch (type)
            {
                case "IHDR":
                    if (len != 13) throw new InvalidDataException("Bad IHDR.");
                    w = (int)BE(d, p + 8); h = (int)BE(d, p + 12); depth = d[p + 16]; ctype = d[p + 17]; interlace = d[p + 20];
                    if (d[p + 18] != 0 || d[p + 19] != 0 || interlace > 1) throw new InvalidDataException("Unsupported PNG method.");
                    break;
                case "PLTE": plte = data.ToArray(); break;
                case "tRNS": trns = data.ToArray(); break;
                case "IDAT": idat.Write(data); break;
            }
            p += 12 + len;
            if (type == "IEND") { sawEnd = true; break; }
        }
        if (ctype < 0 || !sawEnd) throw new InvalidDataException("PNG is incomplete.");
        var valid = ctype switch { 0 => new[] { 1, 2, 4, 8, 16 }, 3 => new[] { 1, 2, 4, 8 }, 2 or 4 or 6 => new[] { 8, 16 }, _ => throw new InvalidDataException("Unsupported PNG colour type.") };
        if (!valid.Contains(depth)) throw new InvalidDataException("Unsupported PNG bit depth.");
        if (ctype == 3 && plte == null) throw new InvalidDataException("Palette missing.");

        var img = new RgbaImage(w, h);   // validates size limits
        var channels = ctype switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
        var bitsPerPixel = channels * depth;
        var bpp = Math.Max(1, bitsPerPixel / 8);

        var passes = interlace == 0
            ? new[] { (0, 0, 1, 1) }
            : new[] { (0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2) };

        long expected = 0;
        foreach (var (x0, y0, dx, dy) in passes)
        {
            var pw = (w - x0 + dx - 1) / dx; var ph = (h - y0 + dy - 1) / dy;
            if (pw > 0 && ph > 0) expected += (long)ph * (1 + (((long)pw * bitsPerPixel + 7) / 8));
        }
        if (expected > 400_000_000) throw new InvalidDataException("PNG too large.");

        var raw = new byte[expected];
        idat.Position = 0;
        using (var z = new ZLibStream(idat, CompressionMode.Decompress))
        {
            var got = 0;
            while (got < raw.Length) { var n = z.Read(raw, got, raw.Length - got); if (n == 0) break; got += n; }
            if (got < raw.Length) throw new InvalidDataException("PNG image data is too short.");
        }

        var pos = 0;
        foreach (var (x0, y0, dx, dy) in passes)
        {
            var pw = (w - x0 + dx - 1) / dx; var ph = (h - y0 + dy - 1) / dy;
            if (pw <= 0 || ph <= 0) continue;
            var stride = (int)(((long)pw * bitsPerPixel + 7) / 8);
            var prev = new byte[stride]; var line = new byte[stride];
            for (var y = 0; y < ph; y++)
            {
                var filter = raw[pos++];
                Buffer.BlockCopy(raw, pos, line, 0, stride); pos += stride;
                Unfilter(filter, line, prev, bpp);
                for (var x = 0; x < pw; x++) WritePixel(img, x0 + x * dx, y0 + y * dy, line, x, ctype, depth, plte, trns);
                (prev, line) = (line, prev);
            }
        }
        return img;
    }

    private static uint BE(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);

    private static void Unfilter(byte filter, byte[] line, byte[] prev, int bpp)
    {
        switch (filter)
        {
            case 0: break;
            case 1: for (var i = bpp; i < line.Length; i++) line[i] += line[i - bpp]; break;
            case 2: for (var i = 0; i < line.Length; i++) line[i] += prev[i]; break;
            case 3: for (var i = 0; i < line.Length; i++) line[i] += (byte)(((i >= bpp ? line[i - bpp] : 0) + prev[i]) / 2); break;
            case 4:
                for (var i = 0; i < line.Length; i++)
                {
                    int a = i >= bpp ? line[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
                    var pa = Math.Abs(b - c); var pb = Math.Abs(a - c); var pc = Math.Abs(a + b - 2 * c);
                    line[i] += (byte)(pa <= pb && pa <= pc ? a : pb <= pc ? b : c);
                }
                break;
            default: throw new InvalidDataException("Bad PNG filter.");
        }
    }

    private static int Sample(byte[] line, int index, int depth)
    {
        if (depth == 8) return line[index];
        if (depth == 16) return line[2 * index] << 8 | line[2 * index + 1];
        var bit = index * depth;
        return (line[bit >> 3] >> (8 - depth - (bit & 7))) & ((1 << depth) - 1);
    }

    private static byte To8(int v, int depth) => depth switch { 8 => (byte)v, 16 => (byte)(v >> 8), _ => (byte)(v * 255 / ((1 << depth) - 1)) };

    private static void WritePixel(RgbaImage img, int x, int y, byte[] line, int i, int ctype, int depth, byte[]? plte, byte[]? trns)
    {
        var o = img.Offset(x, y); var px = img.Pixels;
        byte r, g, b, a = 255;
        switch (ctype)
        {
            case 0:
                var gs = Sample(line, i, depth); r = g = b = To8(gs, depth);
                if (trns is { Length: >= 2 } && gs == (trns[0] << 8 | trns[1])) a = 0;
                break;
            case 2:
                int rs = Sample(line, i * 3, depth), gg = Sample(line, i * 3 + 1, depth), bs = Sample(line, i * 3 + 2, depth);
                r = To8(rs, depth); g = To8(gg, depth); b = To8(bs, depth);
                if (trns is { Length: >= 6 } && rs == (trns[0] << 8 | trns[1]) && gg == (trns[2] << 8 | trns[3]) && bs == (trns[4] << 8 | trns[5])) a = 0;
                break;
            case 3:
                var idx = Sample(line, i, depth);
                if (idx * 3 + 2 >= plte!.Length) throw new InvalidDataException("Palette index out of range.");
                r = plte[idx * 3]; g = plte[idx * 3 + 1]; b = plte[idx * 3 + 2];
                if (trns != null && idx < trns.Length) a = trns[idx];
                break;
            case 4:
                r = g = b = To8(Sample(line, i * 2, depth), depth); a = To8(Sample(line, i * 2 + 1, depth), depth);
                break;
            default:
                r = To8(Sample(line, i * 4, depth), depth); g = To8(Sample(line, i * 4 + 1, depth), depth);
                b = To8(Sample(line, i * 4 + 2, depth), depth); a = To8(Sample(line, i * 4 + 3, depth), depth);
                break;
        }
        px[o] = r; px[o + 1] = g; px[o + 2] = b; px[o + 3] = a;
    }
}
