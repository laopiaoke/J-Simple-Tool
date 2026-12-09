using System;
using System.IO;
using System.IO.Compression;

namespace Miyoushe.Plugin.Protocol;

/// <summary>
/// 把二维码矩阵变成 PNG 字节。
///
/// <para>
/// <b>为什么不引图像库。</b>插件工程是 <c>net8.0</c>（不带 <c>-windows</c>），
/// <c>System.Drawing.Common</c> 在 .NET 8 上只剩 Windows 实现、还要额外引包，
/// 而我们要画的东西只有一个单色点阵——为它引一个图像栈，等于给插件包加了
/// 一个将来会变成安全隐患的依赖。
/// </para>
///
/// <para>
/// PNG 的最小可用子集是三个块：<c>IHDR</c>（尺寸与色型）、<c>IDAT</c>（zlib 压缩的扫描线）、
/// <c>IEND</c>。灰度 8 位、无隔行、无调色板，一个像素一个字节。手写这三十行，
/// 比引包划算。
/// </para>
/// </summary>
public static class QrPng
{
    /// <summary>每个模块画几个像素。默认 8——手机上扫得动，文件也不会太大。</summary>
    public const int DefaultScale = 8;

    /// <summary>四周留几个模块的白边。二维码规范要求至少 4。</summary>
    public const int DefaultQuiet = 4;

    /// <summary>
    /// 把 <paramref name="matrix"/> 画成 PNG。<paramref name="matrix"/> 为 null 时返回空数组
    /// （编码失败，调用方据此提示「这个码生成不出来」）。
    /// </summary>
    public static byte[] Render(bool[,]? matrix, int scale = DefaultScale, int quiet = DefaultQuiet)
    {
        if (matrix == null) return Array.Empty<byte>();

        int modules = matrix.GetLength(0);
        int pixels = (modules + quiet * 2) * scale;

        // 扫描线：每行开头一个滤波字节（0 = 不过滤），后面是灰度值。
        // 白 = 255（底色），黑 = 0（模块）。
        var raw = new byte[pixels * (pixels + 1)];
        int at = 0;
        for (int y = 0; y < pixels; y++)
        {
            raw[at++] = 0;
            int my = y / scale - quiet;
            for (int x = 0; x < pixels; x++)
            {
                int mx = x / scale - quiet;
                bool dark = my >= 0 && my < modules && mx >= 0 && mx < modules && matrix[mx, my];
                raw[at++] = dark ? (byte)0 : (byte)255;
            }
        }

        using var output = new MemoryStream();
        output.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }); // 签名

        var ihdr = new byte[13];
        WriteBigEndian(ihdr, 0, pixels);
        WriteBigEndian(ihdr, 4, pixels);
        ihdr[8] = 8;   // 位深
        ihdr[9] = 0;   // 色型 0 = 灰度
        ihdr[10] = 0;  // 压缩方式
        ihdr[11] = 0;  // 滤波方式
        ihdr[12] = 0;  // 不隔行
        WriteChunk(output, "IHDR", ihdr);

        WriteChunk(output, "IDAT", Zlib(raw));
        WriteChunk(output, "IEND", Array.Empty<byte>());

        return output.ToArray();
    }

    /// <summary>zlib 包一层：2 字节头 + deflate 数据 + 4 字节 adler32。</summary>
    private static byte[] Zlib(byte[] data)
    {
        using var buffer = new MemoryStream();
        buffer.WriteByte(0x78); // CMF：deflate, 32K 窗口
        buffer.WriteByte(0x9C); // FLG：默认压缩等级，校验位合法

        using (var deflate = new DeflateStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(data, 0, data.Length);
        }

        uint adler = Adler32(data);
        buffer.WriteByte((byte)(adler >> 24));
        buffer.WriteByte((byte)(adler >> 16));
        buffer.WriteByte((byte)(adler >> 8));
        buffer.WriteByte((byte)adler);

        return buffer.ToArray();
    }

    private static uint Adler32(byte[] data)
    {
        const uint mod = 65521;
        uint a = 1, b = 0;
        foreach (byte value in data)
        {
            a = (a + value) % mod;
            b = (b + a) % mod;
        }
        return (b << 16) | a;
    }

    private static void WriteChunk(Stream output, string type, byte[] payload)
    {
        var length = new byte[4];
        WriteBigEndian(length, 0, payload.Length);
        output.Write(length);

        var typeBytes = new byte[4];
        for (int i = 0; i < 4; i++) typeBytes[i] = (byte)type[i];
        output.Write(typeBytes);
        output.Write(payload);

        uint crc = Crc32(typeBytes, payload);
        var crcBytes = new byte[4];
        WriteBigEndian(crcBytes, 0, crc);
        output.Write(crcBytes);
    }

    private static void WriteBigEndian(byte[] target, int offset, int value)
    {
        target[offset] = (byte)(value >> 24);
        target[offset + 1] = (byte)(value >> 16);
        target[offset + 2] = (byte)(value >> 8);
        target[offset + 3] = (byte)value;
    }

    private static void WriteBigEndian(byte[] target, int offset, uint value)
    {
        target[offset] = (byte)(value >> 24);
        target[offset + 1] = (byte)(value >> 16);
        target[offset + 2] = (byte)(value >> 8);
        target[offset + 3] = (byte)value;
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static uint Crc32(byte[] first, byte[] second)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte value in first) crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        foreach (byte value in second) crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }
}
