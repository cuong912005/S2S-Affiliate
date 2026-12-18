using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace S2S.Infrastructure.Authentication;

// Đầu ra chỉ là ảnh raster. Đáp án không xuất hiện trong HTML, văn bản SVG, siêu dữ liệu ảnh hay trạng thái phía máy khách.
// Phông chữ nhúng nhỏ giúp container Linux không phụ thuộc vào thư viện đồ họa gốc hay phông chữ của máy chủ.
internal static class LoginCaptchaImage
{
    private const int Width = 224, Height = 72;
    private static readonly Dictionary<char, string> Glyphs = new()
    {
        ['2'] = "01110/10001/00001/00010/00100/01000/11111", ['3'] = "11110/00001/00001/01110/00001/00001/11110",
        ['4'] = "00010/00110/01010/10010/11111/00010/00010", ['5'] = "11111/10000/10000/11110/00001/00001/11110",
        ['6'] = "01110/10000/10000/11110/10001/10001/01110", ['7'] = "11111/00001/00010/00100/01000/01000/01000",
        ['8'] = "01110/10001/10001/01110/10001/10001/01110", ['9'] = "01110/10001/10001/01111/00001/00001/01110",
        ['A'] = "01110/10001/10001/11111/10001/10001/10001", ['B'] = "11110/10001/10001/11110/10001/10001/11110",
        ['C'] = "01111/10000/10000/10000/10000/10000/01111", ['D'] = "11110/10001/10001/10001/10001/10001/11110",
        ['E'] = "11111/10000/10000/11110/10000/10000/11111", ['F'] = "11111/10000/10000/11110/10000/10000/10000",
        ['G'] = "01111/10000/10000/10111/10001/10001/01111", ['H'] = "10001/10001/10001/11111/10001/10001/10001",
        ['J'] = "00111/00010/00010/00010/00010/10010/01100", ['K'] = "10001/10010/10100/11000/10100/10010/10001",
        ['M'] = "10001/11011/10101/10101/10001/10001/10001", ['N'] = "10001/11001/11001/10101/10011/10011/10001",
        ['P'] = "11110/10001/10001/11110/10000/10000/10000", ['Q'] = "01110/10001/10001/10001/10101/10010/01101",
        ['R'] = "11110/10001/10001/11110/10100/10010/10001", ['S'] = "01111/10000/10000/01110/00001/00001/11110",
        ['T'] = "11111/00100/00100/00100/00100/00100/00100", ['U'] = "10001/10001/10001/10001/10001/10001/01110",
        ['V'] = "10001/10001/10001/10001/10001/01010/00100", ['W'] = "10001/10001/10001/10101/10101/11011/10001",
        ['X'] = "10001/10001/01010/00100/01010/10001/10001", ['Y'] = "10001/10001/01010/00100/00100/00100/00100",
        ['Z'] = "11111/00001/00010/00100/01000/10000/11111",
    };

    public static byte[] Render(string answer)
    {
        var pixels = new byte[Width * Height * 3];
        Array.Fill(pixels, (byte)247);
        void Pixel(int x, int y, byte r, byte g, byte b)
        {
            if (x < 0 || x >= Width || y < 0 || y >= Height)
            {
                return;
            }
            var offset = (y * Width + x) * 3;
            pixels[offset] = r; pixels[offset + 1] = g; pixels[offset + 2] = b;
        }

        for (var i = 0; i < 350; i++)
        {
            Pixel(RandomNumberGenerator.GetInt32(Width), RandomNumberGenerator.GetInt32(Height), 145, 180, 177);
        }
        for (var index = 0; index < answer.Length; index++)
        {
            var rows = Glyphs[answer[index]].Split('/');
            var angle = RandomNumberGenerator.GetInt32(-15, 16) * Math.PI / 180;
            var top = RandomNumberGenerator.GetInt32(14, 22);
            var phase = RandomNumberGenerator.GetInt32(100) / 10.0;
            var red = (byte)RandomNumberGenerator.GetInt32(20, 70);
            for (var y = 0; y < 35; y++)
            {
                for (var x = 0; x < 20; x++)
                {
                    if (rows[y / 5][x / 4] != '1')
                    {
                        continue;
                    }
                    var dx = x - 10; var dy = y - 17;
                    var px = 22 + index * 35 + (int)Math.Round(dx * Math.Cos(angle) - dy * Math.Sin(angle) + 1.5 * Math.Sin(y / 7.0 + phase));
                    var py = top + 17 + (int)Math.Round(dx * Math.Sin(angle) + dy * Math.Cos(angle));
                    Pixel(px, py, red, 65, 85);
                    Pixel(px + 1, py, red, 65, 85);
                }
            }
        }
        for (var line = 0; line < 3; line++)
        {
            var phase = RandomNumberGenerator.GetInt32(100) / 10.0;
            for (var x = 0; x < Width; x++)
            {
                Pixel(x, 16 + line * 18 + (int)(7 * Math.Sin(x / 27.0 + phase)), 125, 160, 160);
            }
        }

        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), Height);
        header[8] = 8; header[9] = 2; // RGB 8 bit, không xen kẽ.
        WriteChunk(png, "IHDR", header);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            for (var row = 0; row < Height; row++)
            {
                zlib.WriteByte(0); // Dòng quét PNG không dùng bộ lọc.
                zlib.Write(pixels.AsSpan(row * Width * 3, Width * 3));
            }
        }
        WriteChunk(png, "IDAT", compressed.ToArray());
        WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        stream.Write(number);
        var tag = Encoding.ASCII.GetBytes(type);
        stream.Write(tag); stream.Write(data);
        var crc = uint.MaxValue;
        foreach (var value in tag.Concat(data))
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0);
            }
        }
        BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
        stream.Write(number);
    }
}
