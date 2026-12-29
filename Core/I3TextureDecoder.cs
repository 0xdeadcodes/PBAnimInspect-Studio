using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PBAnimStudio.Core;

/// <summary>
/// Pure C# decoder for Point Blank 3.123 I3IB textures (DXT1 / BC1) into WPF BitmapSource.
/// Also handles RAW/unencrypted .i3i entries (such as M4_AzureDragon_Dragon_Norm.i3i).
/// </summary>
public static class I3TextureDecoder
{
    public static BitmapSource? DecodeI3iToBitmap(byte[] bytes)
    {
        if (bytes.Length < 64) return null;

        // If the buffer is not yet I3IB (e.g., raw pack entry), check if header starts with I3IB
        if (bytes[0] != 'I' || bytes[1] != '3' || bytes[2] != 'I' || bytes[3] != 'B')
            return null;

        ushort width = BitConverter.ToUInt16(bytes, 6);
        ushort height = BitConverter.ToUInt16(bytes, 8);
        ushort nameLen = BitConverter.ToUInt16(bytes, 26);
        int dataOffset = 60 + nameLen;
        if (width == 0 || height == 0 || width > 4096 || height > 4096 || dataOffset >= bytes.Length)
            return null;

        int blockW = (width + 3) / 4;
        int blockH = (height + 3) / 4;
        int dxt1Bytes = blockW * blockH * 8;
        if (dataOffset + dxt1Bytes > bytes.Length)
            return null;

        byte[] bgra = DecodeDxt1ToBgra32(bytes.AsSpan(dataOffset, dxt1Bytes), width, height);
        var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bgra, width * 4);
        bmp.Freeze();
        return bmp;
    }

    private static byte[] DecodeDxt1ToBgra32(ReadOnlySpan<byte> dxt, int width, int height)
    {
        int blockW = (width + 3) / 4;
        int blockH = (height + 3) / 4;
        var outBgra = new byte[width * height * 4];
        var palette = new (byte b, byte g, byte r, byte a)[4];

        int srcOff = 0;
        for (int by = 0; by < blockH; by++)
        {
            for (int bx = 0; bx < blockW; bx++)
            {
                ushort c0 = (ushort)(dxt[srcOff] | (dxt[srcOff + 1] << 8));
                ushort c1 = (ushort)(dxt[srcOff + 2] | (dxt[srcOff + 3] << 8));
                uint idxBits = (uint)(dxt[srcOff + 4] | (dxt[srcOff + 5] << 8) | (dxt[srcOff + 6] << 16) | (dxt[srcOff + 7] << 24));
                srcOff += 8;

                var rgb0 = Rgb565ToRgb(c0);
                var rgb1 = Rgb565ToRgb(c1);
                palette[0] = (rgb0.b, rgb0.g, rgb0.r, 255);
                palette[1] = (rgb1.b, rgb1.g, rgb1.r, 255);

                if (c0 > c1)
                {
                    palette[2] = (
                        (byte)((2 * rgb0.b + rgb1.b) / 3),
                        (byte)((2 * rgb0.g + rgb1.g) / 3),
                        (byte)((2 * rgb0.r + rgb1.r) / 3),
                        255);
                    palette[3] = (
                        (byte)((rgb0.b + 2 * rgb1.b) / 3),
                        (byte)((rgb0.g + 2 * rgb1.g) / 3),
                        (byte)((rgb0.r + 2 * rgb1.r) / 3),
                        255);
                }
                else
                {
                    palette[2] = (
                        (byte)((rgb0.b + rgb1.b) / 2),
                        (byte)((rgb0.g + rgb1.g) / 2),
                        (byte)((rgb0.r + rgb1.r) / 2),
                        255);
                    palette[3] = (0, 0, 0, 0);
                }

                for (int py = 0; py < 4; py++)
                {
                    int y = by * 4 + py;
                    if (y >= height) break;
                    for (int px = 0; px < 4; px++)
                    {
                        int x = bx * 4 + px;
                        if (x >= width) break;
                        int pi = (int)((idxBits >> ((py * 4 + px) * 2)) & 0x3);
                        var col = palette[pi];
                        int dst = (y * width + x) * 4;
                        outBgra[dst + 0] = col.b;
                        outBgra[dst + 1] = col.g;
                        outBgra[dst + 2] = col.r;
                        outBgra[dst + 3] = col.a;
                    }
                }
            }
        }
        return outBgra;
    }

    private static (byte r, byte g, byte b) Rgb565ToRgb(ushort c)
    {
        int r = (c >> 11) & 0x1F;
        int g = (c >> 5) & 0x3F;
        int b = c & 0x1F;
        return (
            (byte)((r * 255 + 15) / 31),
            (byte)((g * 255 + 31) / 63),
            (byte)((b * 255 + 15) / 31));
    }
}
