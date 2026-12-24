using System.Collections.Concurrent;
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
        var scale = Math.Min(1.0, (double)MaxSide / Math.Max(original.Width, original.Height));
        var info = new SKImageInfo(Math.Max(1, (int)(original.Width * scale)), Math.Max(1, (int)(original.Height * scale)));
        using var small = original.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
            ?? throw new InvalidOperationException("Foto tidak bisa diperkecil.");
        using var image = SKImage.FromBitmap(small);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 82);

        Directory.CreateDirectory(folder);
        var name = Guid.NewGuid().ToString("N") + ".jpg";
        File.WriteAllBytes(Path.Combine(folder, name), jpeg.ToArray());
        return name;
    }

    // Full path of a stored photo, or null (also for any name that is not ours: no "..\" tricks).
    public string? PathOf(string? file)
    {
        if (file is null || !NamePattern().IsMatch(file)) return null;
        var path = Path.Combine(folder, file);
        return File.Exists(path) ? path : null;
    }

    // For the operator screens (Blazor): "data:image/jpeg;base64,...", or null -> the icon. A new photo = a new file name, so never stale.
    public string? DataUrl(string? file)
    {
        if (PathOf(file) is not { } p) return null;
        try { return _dataUrls.GetOrAdd(file!, _ => "data:image/jpeg;base64," + Convert.ToBase64String(File.ReadAllBytes(p))); }
        catch (IOException) { return null; }   // missing / locked file -> icon, never a broken image
    }

    private readonly ConcurrentDictionary<string, string> _dataUrls = new();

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
