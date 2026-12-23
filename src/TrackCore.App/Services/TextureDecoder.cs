using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using TrackCore.App.Rendering;

namespace TrackCore.App.Services;

/// <summary>PNG/JPEG-Texturen importierter 3D-Modelle mit Avalonia dekodieren (BGRA, verkleinert).</summary>
public static class TextureDecoder
{
    private const int MaxSize = 1024;

    public static TextureImage? Decode(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            using var stream = new MemoryStream(data);
            using var bitmap = WriteableBitmap.DecodeToWidth(stream, MaxSize, BitmapInterpolationMode.MediumQuality);
            using var buffer = bitmap.Lock();
            var w = buffer.Size.Width;
            var h = buffer.Size.Height;
            var pixels = new int[w * h];
            for (var y = 0; y < h; y++)
            {
                Marshal.Copy(buffer.Address + (y * buffer.RowBytes), pixels, y * w, w);
            }

            if (buffer.Format == PixelFormat.Rgba8888)
            {
                for (var i = 0; i < pixels.Length; i++)
                {
                    var p = pixels[i];
                    pixels[i] = (p & unchecked((int)0xFF00FF00)) | ((p >> 16) & 0xFF) | ((p & 0xFF) << 16);
                }
            }

            return new TextureImage(w, h, pixels);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or ArgumentException or IOException)
        {
            return null;
        }
    }
}
