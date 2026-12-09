using System.Windows.Media;
using System.Windows.Media.Imaging;
using DragonButler.Core.Miyoushe;

namespace DragonButler.App.Miyoushe;

/// <summary>
/// 把 <see cref="QrCode"/> 出来的矩阵画成一张图（v2 / B1）。
///
/// <para>
/// 单独一个文件、只依赖 WPF 的 Media：<see cref="QrCode"/> 本身是纯算法、住在 Core 里不碰 UI，
/// 这样它能被单元测试逐格断言，而「画成图」这件事只在界面层做一次。
/// </para>
/// </summary>
internal static class QrBitmap
{
    /// <summary>
    /// 每个模块放大 <paramref name="scale"/> 像素，四周留 <paramref name="quiet"/> 个模块的白边。
    ///
    /// <para>
    /// 白边不是装饰：没有它读码器找不到二维码的边界，扫不出来。
    /// </para>
    /// </summary>
    public static BitmapSource? Render(string text, int scale = 6, int quiet = 4)
    {
        bool[,]? matrix = QrCode.Encode(text);
        if (matrix == null) return null;

        int size = matrix.GetLength(0);
        int pixels = (size + quiet * 2) * scale;
        int stride = pixels * 4;

        // 白底黑块，手工填 Bgra32。不引入任何绘图库。
        var buffer = new byte[stride * pixels];
        for (int i = 0; i < buffer.Length; i += 4)
        {
            buffer[i] = 0xFF;
            buffer[i + 1] = 0xFF;
            buffer[i + 2] = 0xFF;
            buffer[i + 3] = 0xFF;
        }

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                if (!matrix[y, x]) continue;
                int py0 = (y + quiet) * scale;
                int px0 = (x + quiet) * scale;
                for (int dy = 0; dy < scale; dy++)
                {
                    int row = (py0 + dy) * stride;
                    for (int dx = 0; dx < scale; dx++)
                    {
                        int idx = row + (px0 + dx) * 4;
                        buffer[idx] = 0x00;
                        buffer[idx + 1] = 0x00;
                        buffer[idx + 2] = 0x00;
                    }
                }
            }
        }

        BitmapSource bmp = BitmapSource.Create(
            pixels, pixels, 96, 96, PixelFormats.Bgra32, null, buffer, stride);
        bmp.Freeze();
        return bmp;
    }
}
