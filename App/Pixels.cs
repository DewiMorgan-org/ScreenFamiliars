using System.Buffers.Binary;
using AssetRipper.Conversions.UnityCrunch;
using AssetRipper.TextureDecoder.Bc;
using AssetRipper.TextureDecoder.Rgb.Formats;
namespace ScreenFamiliars;

static class Pixels
{
    // UnityCrunch uses shared decoder state. Library thumbnails can load concurrently.
    static readonly object CrunchGate = new();

    static byte[] UnpackDxt5(int w, int h, ReadOnlySpan<byte> data, int expected)
    {
        // Limit the decoder to single-face, single-level DXT5 exports matching the bundle.
        if (data.Length < 74 || !data.StartsWith("Hx"u8) ||
            BinaryPrimitives.ReadUInt16BigEndian(data[2..]) != 74 ||
            BinaryPrimitives.ReadUInt32BigEndian(data[6..]) != data.Length ||
            BinaryPrimitives.ReadUInt16BigEndian(data[12..]) != w ||
            BinaryPrimitives.ReadUInt16BigEndian(data[14..]) != h ||
            data[16] != 1 || data[17] != 1 || data[18] != 2)
            throw new InvalidDataException("Unsupported Crunch header");
        lock (CrunchGate)
        {
            if (!UnityCrunch.TryDecompress(data, out var blocks) || blocks.Length != expected)
                throw new InvalidDataException("Invalid Crunch texture");
            return blocks;
        }
    }

    // Unity stores rows bottom up. The renderer consumes premultiplied BGRA.
    public static Texture Decode(int w, int h, int format, ReadOnlySpan<byte> data, bool pma)
    {
        if (w < 1 || h < 1 || w > 8192 || h > 8192 || (long)w * h > 16777216) throw new InvalidDataException("Bad texture size");
        int blockBytes = ((w + 3) / 4) * ((h + 3) / 4) * 16;
        if (format == 29)
        {
            data = UnpackDxt5(w, h, data, blockBytes);
            format = 12;
        }
        else if (format == 25)
        {
            if (data.Length < blockBytes ||
                Bc7.Decompress<ColorRGBA<byte>, byte>(data[..blockBytes], w, h, out byte[] rgba) != blockBytes ||
                rgba.Length != w * h * 4)
                throw new InvalidDataException("Invalid BC7 texture");
            data = rgba;
            format = 4;
        }
        var pixels = new byte[w * h * 4];
        void Set(int x, int y, int r, int g, int b, int a)
        {
            int at = ((h - y - 1) * w + x) * 4;
            byte Channel(int v) => (byte)(pma ? Math.Min(a, v) : (v * a + 127) / 255);
            pixels[at] = Channel(b); pixels[at + 1] = Channel(g); pixels[at + 2] = Channel(r); pixels[at + 3] = (byte)a;
        }
        if (format is 4 or 3 or 14)
        {
            int stride = format == 3 ? 3 : 4;
            for (int y = 0, i = 0; y < h; y++) for (int x = 0; x < w; x++, i += stride)
                Set(x, y, data[i + (format == 14 ? 2 : 0)], data[i + 1], data[i + (format == 14 ? 0 : 2)], stride == 4 ? data[i + 3] : 255);
        }
        else if (format is 10 or 12)
        {
            Span<int> alpha = stackalloc int[8];
            int pos = 0;
            for (int y = 0; y < h; y += 4) for (int x = 0; x < w; x += 4)
            {
                ulong mask = 0; alpha[0] = 255;
                if (format == 12)
                {
                    mask = BinaryPrimitives.ReadUInt64LittleEndian(data[pos..]) >> 16;
                    int a = alpha[0] = data[pos], b = alpha[1] = data[pos + 1]; pos += 8;
                    int steps = a > b ? 7 : 5; alpha[6] = 0; alpha[7] = 255;
                    for (int i = 1; i < steps; i++) alpha[i + 1] = ((steps - i) * a + i * b) / steps;
                }
                int c = BinaryPrimitives.ReadUInt16LittleEndian(data[pos..]);
                int d = BinaryPrimitives.ReadUInt16LittleEndian(data[(pos + 2)..]);
                uint indices = BinaryPrimitives.ReadUInt32LittleEndian(data[(pos + 4)..]); pos += 8;
                bool three = format == 10 && c <= d;
                for (int j = 0; j < 16; j++, mask >>= 3, indices >>= 2)
                {
                    int px = x + j % 4, py = y + j / 4; if (px >= w || py >= h) continue;
                    int idx = (int)(indices & 3);
                    int Mix(int shift, int bits)
                    {
                        int left = ((c >> shift) & bits) * 255 / bits, right = ((d >> shift) & bits) * 255 / bits;
                        return idx switch { 0 => left, 1 => right, 2 when three => (left + right) / 2, 2 => (2 * left + right) / 3, _ => (left + 2 * right) / 3 };
                    }
                    Set(px, py, Mix(11, 31), Mix(5, 63), Mix(0, 31), three && idx == 3 ? 0 : alpha[(int)(mask & 7)]);
                }
            }
        }
        else throw new InvalidDataException($"Unsupported texture format {format}");
        return new Texture(w, h, pixels);
    }
}
