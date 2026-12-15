using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Localization.DiscordBot.Services;

/// <summary>
/// Збільшує невеликі PNG-іконки до <c>minSize</c> по більшій стороні без розмиття (nearest-neighbor).
/// Непідтримані або вже великі зображення повертаються без змін.
/// </summary>
public static class PngIconScaler
{
    private static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] Upscale(byte[] png, int minSize = 256)
    {
        if (png is null || png.Length < 33 || minSize <= 0 || !png.AsSpan(0, 8).SequenceEqual(Signature))
            return png ?? Array.Empty<byte>();

        try
        {
            return TryUpscale(png, minSize) ?? png;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException)
        {
            return png;
        }
    }

    private static byte[]? TryUpscale(byte[] png, int minSize)
    {
        int width = 0, height = 0;
        int bitDepth = 0, colorType = 0;
        byte[]? palette = null;
        byte[]? transparency = null;
        using var idat = new MemoryStream();

        int pos = 8;
        while (pos + 12 <= png.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(pos, 4));
            if (length < 0 || pos + 12 + length > png.Length)
                return null;

            string type = Encoding.ASCII.GetString(png, pos + 4, 4);
            int dataPos = pos + 8;

            switch (type)
            {
                case "IHDR":
                    if (length < 13)
                        return null;
                    width = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(dataPos, 4));
                    height = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(dataPos + 4, 4));
                    bitDepth = png[dataPos + 8];
                    colorType = png[dataPos + 9];
                    if (png[dataPos + 10] != 0 || png[dataPos + 11] != 0 || png[dataPos + 12] != 0)
                        return null; // interlaced або невідомий метод
                    break;
                case "PLTE":
                    palette = png.AsSpan(dataPos, length).ToArray();
                    break;
                case "tRNS":
                    transparency = png.AsSpan(dataPos, length).ToArray();
                    break;
                case "IDAT":
                    idat.Write(png, dataPos, length);
                    break;
                case "IEND":
                    pos = png.Length;
                    break;
            }

            if (type == "IEND")
                break;
            pos += 12 + length;
        }

        if (width <= 0 || height <= 0 || width * height > 4_000_000)
            return null;
        if (Math.Max(width, height) >= minSize)
            return null;

        int channels = colorType switch
        {
            0 => 1, // grayscale
            2 => 3, // RGB
            3 => 1, // indexed
            4 => 2, // grayscale + alpha
            6 => 4, // RGBA
            _ => -1,
        };
        if (channels < 0)
            return null;
        if (colorType == 3 && bitDepth is not (1 or 2 or 4 or 8))
            return null;
        if (colorType is 0 or 4 && bitDepth is not (1 or 2 or 4 or 8 or 16))
            return null;
        if (colorType is 2 or 6 && bitDepth is not (8 or 16))
            return null;

        int bitsPerPixel = channels * bitDepth;
        int rowBytes = (width * bitsPerPixel + 7) / 8;
        int filterSize = rowBytes + 1;
        if (idat.Length == 0 || idat.Length > 16 * 1024 * 1024)
            return null;

        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        z.CopyTo(raw);
        byte[] filtered = raw.ToArray();
        if (filtered.Length < filterSize * height)
            return null;

        byte[] rows = Unfilter(filtered, width, height, rowBytes, Math.Max(1, bitsPerPixel / 8));
        byte[]? pixels = DecodePixels(rows, width, height, rowBytes, bitDepth, colorType, palette, transparency);
        if (pixels is null)
            return null;

        int scale = (minSize + Math.Max(width, height) - 1) / Math.Max(width, height);
        if (scale <= 1)
            return null;

        int outWidth = width * scale;
        int outHeight = height * scale;
        return EncodePng(pixels, width, height, outWidth, outHeight, scale);
    }

    private static byte[] Unfilter(byte[] filtered, int width, int height, int rowBytes, int bpp)
    {
        byte[] rows = new byte[height * rowBytes];
        int filterSize = rowBytes + 1;
        for (int y = 0; y < height; y++)
        {
            int src = y * filterSize;
            byte filter = filtered[src];
            int dst = y * rowBytes;
            int prev = dst - rowBytes;
            for (int x = 0; x < rowBytes; x++)
            {
                int left = x >= bpp ? rows[dst + x - bpp] : 0;
                int up = y > 0 ? rows[prev + x] : 0;
                int upLeft = y > 0 && x >= bpp ? rows[prev + x - bpp] : 0;
                byte value = filtered[src + 1 + x];
                rows[dst + x] = filter switch
                {
                    0 => value,
                    1 => unchecked((byte)(value + left)),
                    2 => unchecked((byte)(value + up)),
                    3 => unchecked((byte)(value + ((left + up) >> 1))),
                    4 => unchecked((byte)(value + Paeth(left, up, upLeft))),
                    _ => throw new InvalidDataException("Невідомий PNG-фільтр."),
                };
            }
        }
        return rows;
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc)
            return a;
        return pb <= pc ? b : c;
    }

    private static byte[]? DecodePixels(byte[] rows, int width, int height, int rowBytes,
        int bitDepth, int colorType, byte[]? palette, byte[]? transparency)
    {
        byte[] pixels = new byte[width * height * 4];
        int dst = 0;

        for (int y = 0; y < height; y++)
        {
            int row = y * rowBytes;
            for (int x = 0; x < width; x++)
            {
                if (colorType == 3 && bitDepth < 8)
                {
                    int sample = ReadSample(rows, row, x, bitDepth);
                    if (!WritePalette(pixels, dst, palette, transparency, sample))
                        return null;
                    dst += 4;
                    continue;
                }

                if (bitDepth < 8)
                {
                    int sample = ReadSample(rows, row, x, bitDepth);
                    byte gray = (byte)(sample * 255 / ((1 << bitDepth) - 1));
                    pixels[dst++] = gray;
                    pixels[dst++] = gray;
                    pixels[dst++] = gray;
                    pixels[dst++] = 255;
                    continue;
                }

                if (bitDepth == 16)
                {
                    int offset = row + x * 2 * colorTypeChannels(colorType);
                    switch (colorType)
                    {
                        case 0:
                        {
                            byte g = rows[offset];
                            pixels[dst++] = g; pixels[dst++] = g; pixels[dst++] = g; pixels[dst++] = 255;
                            break;
                        }
                        case 2:
                        {
                            byte r = rows[offset], g = rows[offset + 2], b = rows[offset + 4];
                            pixels[dst++] = r; pixels[dst++] = g; pixels[dst++] = b; pixels[dst++] = 255;
                            break;
                        }
                        case 4:
                        {
                            byte g = rows[offset], a = rows[offset + 2];
                            pixels[dst++] = g; pixels[dst++] = g; pixels[dst++] = g; pixels[dst++] = a;
                            break;
                        }
                        case 6:
                        {
                            byte r = rows[offset], g = rows[offset + 2], b = rows[offset + 4], a = rows[offset + 6];
                            pixels[dst++] = r; pixels[dst++] = g; pixels[dst++] = b; pixels[dst++] = a;
                            break;
                        }
                        default:
                            return null;
                    }
                    continue;
                }

                int p = row + x * colorTypeChannels(colorType);
                switch (colorType)
                {
                    case 0:
                    {
                        byte g = rows[p];
                        pixels[dst++] = g; pixels[dst++] = g; pixels[dst++] = g; pixels[dst++] = 255;
                        break;
                    }
                    case 2:
                    {
                        pixels[dst++] = rows[p]; pixels[dst++] = rows[p + 1]; pixels[dst++] = rows[p + 2];
                        pixels[dst++] = 255;
                        break;
                    }
                    case 3:
                    {
                        if (!WritePalette(pixels, dst, palette, transparency, rows[p]))
                            return null;
                        dst += 4;
                        break;
                    }
                    case 4:
                    {
                        byte g = rows[p];
                        pixels[dst++] = g; pixels[dst++] = g; pixels[dst++] = g; pixels[dst++] = rows[p + 1];
                        break;
                    }
                    case 6:
                    {
                        pixels[dst++] = rows[p]; pixels[dst++] = rows[p + 1]; pixels[dst++] = rows[p + 2];
                        pixels[dst++] = rows[p + 3];
                        break;
                    }
                    default:
                        return null;
                }
            }
        }

        return pixels;
    }

    private static int colorTypeChannels(int colorType) => colorType switch
    {
        0 => 1,
        2 => 3,
        4 => 2,
        6 => 4,
        _ => 1,
    };

    private static int ReadSample(byte[] rows, int row, int x, int bitDepth)
    {
        int bitOffset = x * bitDepth;
        int value = rows[row + bitOffset / 8];
        int shift = 8 - bitDepth - (bitOffset % 8);
        return (value >> shift) & ((1 << bitDepth) - 1);
    }

    private static bool WritePalette(byte[] pixels, int dst, byte[]? palette, byte[]? transparency, int index)
    {
        if (palette is null || index * 3 + 2 >= palette.Length)
            return false;

        int p = index * 3;
        pixels[dst] = palette[p];
        pixels[dst + 1] = palette[p + 1];
        pixels[dst + 2] = palette[p + 2];
        pixels[dst + 3] = transparency is not null && index < transparency.Length ? transparency[index] : (byte)255;
        return true;
    }

    private static byte[] EncodePng(byte[] pixels, int width, int height, int outWidth, int outHeight, int scale)
    {
        int lineBytes = outWidth * 4;
        byte[] line = new byte[lineBytes + 1];
        using var output = new MemoryStream();
        output.Write(Signature);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, outWidth);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..], outHeight);
        ihdr[8] = 8;  // bit depth
        ihdr[9] = 6;  // RGBA
        WriteChunk(output, "IHDR", ihdr);

        using (var compressed = new MemoryStream())
        {
            using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            {
                for (int y = 0; y < outHeight; y++)
                {
                    int srcY = y / scale;
                    for (int x = 0; x < outWidth; x++)
                    {
                        int srcX = x / scale;
                        int src = (srcY * width + srcX) * 4;
                        int dst = 1 + x * 4;
                        line[dst] = pixels[src];
                        line[dst + 1] = pixels[src + 1];
                        line[dst + 2] = pixels[src + 2];
                        line[dst + 3] = pixels[src + 3];
                    }
                    line[0] = 0;
                    z.Write(line);
                }
            }
            WriteChunk(output, "IDAT", compressed.ToArray());
        }

        WriteChunk(output, "IEND", ReadOnlySpan<byte>.Empty);
        return output.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, data.Length);
        stream.Write(buffer);

        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);

        uint crc = ComputeCrc(typeBytes, data);
        BinaryPrimitives.WriteUInt32BigEndian(buffer, crc);
        stream.Write(buffer);
    }

    private static uint ComputeCrc(byte[] type, ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in type)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        foreach (byte b in data)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFF;
    }

    private static uint[] BuildCrcTable()
    {
        uint[] table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
