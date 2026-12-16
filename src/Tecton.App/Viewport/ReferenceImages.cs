using SkiaSharp;

namespace Tecton.App.Viewport;

/// <summary>Decodes reference pictures once and keeps them until the file changes.</summary>
public static class ReferenceImages
{
    public sealed record Loaded(string Key, int Width, int Height, byte[] Rgba);

    private const int MaxSide = 4096;
    private static readonly Dictionary<string, Loaded?> Cache = [];

    /// <summary>The picture, or null when it can't be read.</summary>
    public static Loaded? Load(string fullPath)
    {
        if (!File.Exists(fullPath)) return null;
        var key = $"{fullPath}|{File.GetLastWriteTimeUtc(fullPath).Ticks}";
        if (Cache.TryGetValue(key, out var hit)) return hit;
        Loaded? loaded = null;
        try
        {
            using var src = SKBitmap.Decode(fullPath);
            if (src != null)
            {
                var scale = Math.Min(1.0, (double)MaxSide / Math.Max(src.Width, src.Height));
                var info = new SKImageInfo(Math.Max(1, (int)(src.Width * scale)), Math.Max(1, (int)(src.Height * scale)), SKColorType.Rgba8888, SKAlphaType.Unpremul);
                using var bmp = src.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)) ?? src.Copy(SKColorType.Rgba8888);
                using var rgba = bmp.ColorType == SKColorType.Rgba8888 ? bmp.Copy() : bmp.Copy(SKColorType.Rgba8888);
                loaded = new Loaded(key, rgba.Width, rgba.Height, rgba.Bytes);
            }
        }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException) { }
        Cache[key] = loaded;
        return loaded;
    }
}
