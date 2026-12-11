using System.IO.Compression;

namespace PlyProcessor.Core;

/// <summary>
/// 不依賴 System.Drawing 的簡易 RGBA 畫布與 PNG 編碼（Linux 容器用）。
/// System.Drawing.Common 自 .NET 7 起只支援 Windows；預覽 PNG 在非 Windows 改由此類別產生。
/// 只提供預覽所需的功能：填色、畫點、填矩形、矩形外框、5×7 點陣字（數字、英文大寫、少數符號）。
/// </summary>
public sealed class PortablePng
{
    private readonly byte[] _rgba;

    public PortablePng(int width, int height, (byte R, byte G, byte B) background)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        Width = width;
        Height = height;
        _rgba = new byte[width * height * 4];
        Clear(background);
    }

    public int Width { get; }

    public int Height { get; }

    public void Clear((byte R, byte G, byte B) c)
    {
        for (var i = 0; i < _rgba.Length; i += 4)
        {
            _rgba[i] = c.R; _rgba[i + 1] = c.G; _rgba[i + 2] = c.B; _rgba[i + 3] = 255;
        }
    }

    /// <summary>畫一點；<paramref name="alpha"/> 小於 255 時與底色混色。</summary>
    public void SetPixel(int x, int y, (byte R, byte G, byte B) c, byte alpha = 255)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return;
        var i = (y * Width + x) * 4;
        if (alpha == 255)
        {
            _rgba[i] = c.R; _rgba[i + 1] = c.G; _rgba[i + 2] = c.B;
            return;
        }
        var a = alpha / 255.0;
        _rgba[i] = (byte)(c.R * a + _rgba[i] * (1 - a));
        _rgba[i + 1] = (byte)(c.G * a + _rgba[i + 1] * (1 - a));
        _rgba[i + 2] = (byte)(c.B * a + _rgba[i + 2] * (1 - a));
    }

    public void FillRect(float x, float y, float w, float h, (byte R, byte G, byte B) c)
    {
        var x0 = (int)MathF.Floor(x); var y0 = (int)MathF.Floor(y);
        var x1 = (int)MathF.Ceiling(x + w); var y1 = (int)MathF.Ceiling(y + h);
        for (var yy = y0; yy < y1; yy++)
            for (var xx = x0; xx < x1; xx++)
                SetPixel(xx, yy, c);
    }

    public void DrawRect(float x, float y, float w, float h, (byte R, byte G, byte B) c, byte alpha = 255)
    {
        int x0 = (int)x, y0 = (int)y, x1 = (int)(x + w), y1 = (int)(y + h);
        for (var xx = x0; xx <= x1; xx++) { SetPixel(xx, y0, c, alpha); SetPixel(xx, y1, c, alpha); }
        for (var yy = y0 + 1; yy < y1; yy++) { SetPixel(x0, yy, c, alpha); SetPixel(x1, yy, c, alpha); }
    }

    /// <summary>以 5×7 點陣字寫字（放大 <paramref name="scale"/> 倍）；不認得的字元畫成空白。</summary>
    public void DrawText(string text, float x, float y, (byte R, byte G, byte B) c, int scale = 2)
    {
        var cx = (int)x;
        foreach (var ch in text.ToUpperInvariant())
        {
            if (Glyphs.TryGetValue(ch, out var rows))
            {
                for (var r = 0; r < 7; r++)
                    for (var col = 0; col < 5; col++)
                        if ((rows[r] & (1 << (4 - col))) != 0)
                            FillRect(cx + col * scale, y + r * scale, scale, scale, c);
            }
            cx += 6 * scale;
        }
    }

    /// <summary>編碼為 PNG（RGBA 8-bit，zlib 壓縮，每列 filter 0）。</summary>
    public byte[] ToPng()
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var ihdr = new byte[13];
        WriteBe(ihdr, 0, (uint)Width);
        WriteBe(ihdr, 4, (uint)Height);
        ihdr[8] = 8;   // bit depth
        ihdr[9] = 6;   // color type RGBA
        WriteChunk(ms, "IHDR", ihdr);

        using (var raw = new MemoryStream())
        {
            using (var z = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
            {
                var stride = Width * 4;
                for (var row = 0; row < Height; row++)
                {
                    z.WriteByte(0);
                    z.Write(_rgba, row * stride, stride);
                }
            }
            WriteChunk(ms, "IDAT", raw.ToArray());
        }
        WriteChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    public void Save(string path) => File.WriteAllBytes(path, ToPng());

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        WriteBe(len, 0, (uint)data.Length);
        s.Write(len);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(data);
        var crc = Crc32(typeBytes, data);
        var crcBytes = new byte[4];
        WriteBe(crcBytes, 0, crc);
        s.Write(crcBytes);
    }

    private static void WriteBe(byte[] b, int o, uint v)
    {
        b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v;
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }

    private static uint Crc32(byte[] a, byte[] b)
    {
        var c = 0xFFFFFFFFu;
        foreach (var x in a) c = CrcTable[(c ^ x) & 0xFF] ^ (c >> 8);
        foreach (var x in b) c = CrcTable[(c ^ x) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    // 5×7 點陣：每列 5 位元（高位在左）
    private static readonly Dictionary<char, byte[]> Glyphs = new()
    {
        ['0'] = [0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E],
        ['1'] = [0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E],
        ['2'] = [0x0E, 0x11, 0x01, 0x02, 0x04, 0x08, 0x1F],
        ['3'] = [0x1F, 0x02, 0x04, 0x02, 0x01, 0x11, 0x0E],
        ['4'] = [0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02],
        ['5'] = [0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E],
        ['6'] = [0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E],
        ['7'] = [0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08],
        ['8'] = [0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E],
        ['9'] = [0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C],
        ['.'] = [0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C],
        [':'] = [0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x0C, 0x00],
        ['-'] = [0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00],
        ['X'] = [0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11],
        ['Y'] = [0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04],
        ['Z'] = [0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F],
        ['M'] = [0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11],
    };
}
