using System.IO.Compression;
using System.Text;
using VeyraUI.Core.Icons;
using VeyraUI.Core.Imaging;
using VeyraUI.Core.Settings;
using static VeyraUI.Tests.T;

namespace VeyraUI.Tests;

public static class ImagingTests
{
    private static string Fx(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    private static RgbaImage Solid(int w, int h, byte r, byte g, byte b, byte a = 255)
    {
        var img = new RgbaImage(w, h);
        for (var i = 0; i < img.Pixels.Length; i += 4) { img.Pixels[i] = r; img.Pixels[i + 1] = g; img.Pixels[i + 2] = b; img.Pixels[i + 3] = a; }
        return img;
    }

    private static byte[] Png(RgbaImage i) => ImageOps.ToPng(i);

    public static void Register()
    {
        Add("images: decoder output equals Pillow's for palette, gray, 16-bit, tRNS, Adam7 PNGs and BMP/PNG icons", () =>
        {
            var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures")).Where(f => f.EndsWith(".png") || f.EndsWith(".ico")).ToList();
            True(files.Count >= 10, "fixtures present: " + files.Count);
            foreach (var f in files)
            {
                var expected = File.ReadAllBytes(Path.ChangeExtension(f, ".rgba"));
                var img = ImageLoader.Load(File.ReadAllBytes(f));
                Eq(expected.Length, img.Pixels.Length, Path.GetFileName(f) + " size");
                for (var i = 0; i < expected.Length; i += 4)
                {
                    if (expected[i + 3] == 0 && img.Pixels[i + 3] == 0) continue;       // colour of a fully transparent pixel is irrelevant
                    for (var k = 0; k < 4; k++) if (expected[i + k] != img.Pixels[i + k]) throw new Exception($"{Path.GetFileName(f)}: pixel {i / 4} channel {k}: expected {expected[i + k]} got {img.Pixels[i + k]}");
                }
            }
        });

        Add("images: hostile or damaged PNGs fail cleanly (bad CRC, truncation, absurd size, missing data)", () =>
        {
            var good = Png(Solid(4, 4, 1, 2, 3));
            var badCrc = (byte[])good.Clone(); badCrc[31] ^= 0xFF;          // only the stored CRC of the IHDR chunk is wrong; the image data itself is intact
            Throws<InvalidDataException>(() => PngDecoder.Decode(badCrc), e => e.Message.Contains("CRC"));
            var badData = (byte[])good.Clone(); badData[40] ^= 0xFF;         // damaged compressed data
            Throws<InvalidDataException>(() => PngDecoder.Decode(badData));
            Throws<InvalidDataException>(() => PngDecoder.Decode(good[..(good.Length - 20)]));
            Throws<InvalidDataException>(() => PngDecoder.Decode([1, 2, 3, 4]));

            // IHDR claiming 100000×100000 pixels, with a correct CRC: must be refused BEFORE any big allocation
            var huge = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            byte[] ihdr = [0, 1, 0x86, 0xA0, 0, 1, 0x86, 0xA0, 8, 6, 0, 0, 0];
            void Chunk(string type, byte[] data)
            {
                huge.AddRange([(byte)(data.Length >> 24), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length]);
                var t = Encoding.ASCII.GetBytes(type); huge.AddRange(t); huge.AddRange(data);
                var crc = PngWriter.Crc32([.. t, .. data]); huge.AddRange([(byte)(crc >> 24), (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc]);
            }
            Chunk("IHDR", ihdr); Chunk("IEND", []);
            Throws<InvalidDataException>(() => PngDecoder.Decode([.. huge]));
        });

        Add("images: SVG is recognised and refused with a clear message; garbage is rejected", () =>
        {
            Throws<NotSupportedException>(() => ImageLoader.Load(Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><svg xmlns=\"http://www.w3.org/2000/svg\"/>")), e => e.Message.Contains("SVG"));
            Throws<NotSupportedException>(() => ImageLoader.Load(Encoding.UTF8.GetBytes("  <svg></svg>")));
            Throws<InvalidDataException>(() => ImageLoader.Load(new byte[200]));
        });

        Add("images: ICO reader picks the largest entry and falls back when it is damaged", () =>
        {
            var ico = IcoWriter.Build([(16, Png(Solid(16, 16, 255, 0, 0))), (32, Png(Solid(32, 32, 0, 255, 0))), (64, Png(Solid(64, 64, 0, 0, 255)))]);
            var big = IcoDecoder.DecodeLargest(ico); Eq(64, big.Width); Eq((byte)255, big.Pixels[2]);
            var broken = (byte[])ico.Clone();
            var off = BitConverter.ToInt32(broken, 6 + 16 * 2 + 12);          // the 64×64 entry's data
            broken[off + 1] = 0;                                              // destroy its PNG signature
            var fb = IcoDecoder.DecodeLargest(broken); Eq(32, fb.Width);
        });

        Add("images: resizing is alpha-correct (no dark fringes), keeps colours, and Fit keeps the aspect ratio", () =>
        {
            var solid = ImageOps.Resize(Solid(64, 64, 10, 200, 30), 16, 16);
            Eq((byte)10, solid.Pixels[0]); Eq((byte)200, solid.Pixels[1]); Eq((byte)30, solid.Pixels[2]); Eq((byte)255, solid.Pixels[3]);

            var one = new RgbaImage(2, 2);              // one opaque red pixel, three fully transparent (black) pixels
            one.Pixels[0] = 255; one.Pixels[3] = 255;
            var px = ImageOps.Resize(one, 1, 1);
            Eq((byte)255, px.Pixels[0], "red stays pure red");
            True(Math.Abs(px.Pixels[3] - 64) <= 1, "alpha is the average coverage: " + px.Pixels[3]);

            var up = ImageOps.Resize(Solid(2, 2, 100, 100, 100), 8, 8); Eq(8, up.Width); Eq((byte)100, up.Pixels[4 * (3 * 8 + 3)]);
            var fit = ImageOps.Fit(Solid(400, 100, 0, 0, 0), 80, 80); Eq(80, fit.Width); Eq(20, fit.Height);
        });

        Add("images: compositing blends source-over", () =>
        {
            var dst = Solid(1, 1, 0, 0, 0, 255);
            ImageOps.Draw(dst, Solid(1, 1, 255, 255, 255, 128), 0, 0);
            True(Math.Abs(dst.Pixels[0] - 128) <= 1 && dst.Pixels[3] == 255, $"{dst.Pixels[0]},{dst.Pixels[3]}");
            ImageOps.Draw(dst, Solid(1, 1, 9, 9, 9, 255), 5, 5);   // outside: must not throw
        });

        Add("folder icon renderer: all ICO sizes, folder shape with transparent corners, logo placement, deterministic output", () =>
        {
            var logo = Solid(100, 100, 255, 0, 255);
            var master = FolderIconRenderer.Render(logo, FolderIconStyle.BadgeOnFolder);
            Eq(256, master.Width); Eq((byte)0, master.Pixels[3], "corner is transparent");
            var body = master.Offset(60, 190); True(master.Pixels[body + 3] == 255 && master.Pixels[body] > 200, "folder body is solid yellow");
            var badge = master.Offset(180, 165); True(master.Pixels[badge] > 200 && master.Pixels[badge + 2] > 200 && master.Pixels[badge + 1] < 80, "logo colour is visible on the plate");

            var only = FolderIconRenderer.Render(logo, FolderIconStyle.LogoOnly);
            var centre = only.Offset(128, 128); Eq((byte)255, only.Pixels[centre]); Eq((byte)255, only.Pixels[centre + 2]);
            Eq((byte)0, only.Pixels[3], "no folder behind a logo-only icon");

            var ico = FolderIconRenderer.BuildIco(logo, FolderIconStyle.BadgeOnFolder);
            Eq(7, ico[4]); Eq(256, IcoDecoder.DecodeLargest(ico).Width);
            True(ico.SequenceEqual(FolderIconRenderer.BuildIco(logo, FolderIconStyle.BadgeOnFolder)), "same input → byte-identical icon (so the content hash is stable)");
            True(FolderIconRenderer.BuildIco(null, FolderIconStyle.BadgeOnFolder).Length > 1000, "a plain folder without a logo also renders");
        });
    }
}
