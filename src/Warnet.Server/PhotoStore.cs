using System.Text.RegularExpressions;
using SkiaSharp;

namespace Warnet.Server;

// Product photos (Alur 8): saved as small JPEG files in a folder beside the database ("product-photos").
// The uploaded file name is never used: the file gets a random name. Only jpg / png / webp, checked by the real file content.
public sealed partial class PhotoStore(string folder)
{
    public const long MaxBytes = 5 * 1024 * 1024;
    public const int MaxSide = 480;

    public string Folder => folder;

    // Checks + resizes + saves. Returns the new file name ("<32 hex>.jpg").
    public string Save(byte[] data)
    {
        if (data.Length == 0) throw new InvalidOperationException("File foto kosong.");
        if (data.Length > MaxBytes) throw new InvalidOperationException("Foto terlalu besar (maksimal 5 MB).");
        if (!IsImage(data)) throw new InvalidOperationException("File bukan foto JPG, PNG, atau WEBP.");

        using var codec = SKCodec.Create(new SKMemoryStream(data)) ?? throw new InvalidOperationException("Foto rusak / tidak bisa dibaca.");
        using var decoded = SKBitmap.Decode(codec) ?? throw new InvalidOperationException("Foto rusak / tidak bisa dibaca.");
        using var original = Upright(decoded, codec.EncodedOrigin);   // phone photos: keep them upright (EXIF)

        Directory.CreateDirectory(Path.Combine(folder, "t"));
        var name = Guid.NewGuid().ToString("N") + ".jpg";
        File.WriteAllBytes(Path.Combine(folder, name), Jpeg(original, MaxSide));
        File.WriteAllBytes(Path.Combine(folder, "t", name), Jpeg(original, ThumbSide));   // small copy, made once
        return name;
    }

    public const int ThumbSide = 128;   // tables, cart, pop-ups (36-64 px on screen, sharp up to 2x zoom)

    private static byte[] Jpeg(SKBitmap src, int maxSide)
    {
        var scale = Math.Min(1.0, (double)maxSide / Math.Max(src.Width, src.Height));
        var info = new SKImageInfo(Math.Max(1, (int)(src.Width * scale)), Math.Max(1, (int)(src.Height * scale)));
        using var small = src.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
            ?? throw new InvalidOperationException("Foto tidak bisa diperkecil.");
        using var image = SKImage.FromBitmap(small);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 82);
        return jpeg.ToArray();
    }

    // The small copy; made once on first use for photos saved before the small copies existed. null = no such photo.
    public string? ThumbPathOf(string? file)
    {
        if (PathOf(file) is not { } full) return null;
        var thumb = Path.Combine(folder, "t", file!);
        if (File.Exists(thumb)) return thumb;
        lock (_thumbLock)
        {
            if (File.Exists(thumb)) return thumb;
            try
            {
                using var bmp = SKBitmap.Decode(full);
                if (bmp is null) return null;
                Directory.CreateDirectory(Path.Combine(folder, "t"));
                var tmp = thumb + ".tmp";
                File.WriteAllBytes(tmp, Jpeg(bmp, ThumbSide));
                File.Move(tmp, thumb, overwrite: true);
                return thumb;
            }
            catch (IOException) { return null; }
        }
    }

    private readonly object _thumbLock = new();

    // Where the operator screens load photos from: this app's own web server (set at start), e.g. "http://127.0.0.1:5000".
    // A changed photo has a new file name, so the browser cache can keep each file forever.
    public string BaseUrl { get; set; } = "";

    // URL of a photo (thumb = the small copy), or null -> the icon.
    public string? Url(string? file, bool thumb = false) =>
        PathOf(file) is null ? null : $"{BaseUrl}/photos/{(thumb ? "t/" : "")}{file}";

    // Full path of a stored photo, or null (also for any name that is not ours: no "..\" tricks).
    public string? PathOf(string? file)
    {
        if (file is null || !NamePattern().IsMatch(file)) return null;
        var path = Path.Combine(folder, file);
        return File.Exists(path) ? path : null;
    }

    // Rotate by the EXIF orientation (90 / 180 / 270). Mirrored variants are treated as their rotation.
    private static SKBitmap Upright(SKBitmap b, SKEncodedOrigin origin)
    {
        var deg = origin switch
        {
            SKEncodedOrigin.RightTop or SKEncodedOrigin.LeftTop => 90,
            SKEncodedOrigin.BottomRight or SKEncodedOrigin.BottomLeft => 180,
            SKEncodedOrigin.LeftBottom or SKEncodedOrigin.RightBottom => 270,
            _ => 0
        };
        if (deg == 0) return b.Copy();
        var (w, h) = deg == 180 ? (b.Width, b.Height) : (b.Height, b.Width);
        var r = new SKBitmap(w, h);
        using var c = new SKCanvas(r);
        c.Translate(w / 2f, h / 2f);
        c.RotateDegrees(deg);
        c.Translate(-b.Width / 2f, -b.Height / 2f);
        c.DrawBitmap(b, 0, 0);
        return r;
    }

    // JPEG (FF D8 FF), PNG (89 50 4E 47), WEBP ("RIFF" .... "WEBP").
    public static bool IsImage(byte[] d) =>
        d.Length > 12 && (
            (d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF)
            || (d[0] == 0x89 && d[1] == 0x50 && d[2] == 0x4E && d[3] == 0x47)
            || (d[0] == 'R' && d[1] == 'I' && d[2] == 'F' && d[3] == 'F' && d[8] == 'W' && d[9] == 'E' && d[10] == 'B' && d[11] == 'P'));

    [GeneratedRegex("^[0-9a-f]{32}\\.jpg$")]
    private static partial Regex NamePattern();
}
