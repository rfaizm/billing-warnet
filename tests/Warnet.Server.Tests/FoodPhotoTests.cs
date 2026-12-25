using System.Text;
using SkiaSharp;
using Warnet.Core;

namespace Warnet.Server.Tests;

// Alur 8: product photos (upload, replace, remove, fallback, dev import of Faiz's f&b folder).
public class FoodPhotoTests
{
    private static byte[] Png(int w, int h, SKColor color)
    {
        using var bmp = new SKBitmap(w, h);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(color);
        return SKImage.FromBitmap(bmp).Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    [Fact]
    public void A_rotated_phone_photo_is_saved_upright()
    {
        using var t = new TestDb();
        using var bmp = new SKBitmap(400, 200);
        using (var canvas = new SKCanvas(bmp)) canvas.Clear(SKColors.Teal);
        var jpeg = SKImage.FromBitmap(bmp).Encode(SKEncodedImageFormat.Jpeg, 90).ToArray();
        // EXIF APP1 with Orientation = 6 ("turn 90°"), as a phone writes it.
        byte[] tiff = [0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, 0x01, 0x00, 0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];
        byte[] exif = [.. "Exif\0\0"u8.ToArray(), .. tiff];
        var len = exif.Length + 2;
        byte[] withExif = [jpeg[0], jpeg[1], 0xFF, 0xE1, (byte)(len >> 8), (byte)len, .. exif, .. jpeg.Skip(2)];

        using var saved = SKBitmap.Decode(t.Photos.PathOf(t.Photos.Save(withExif)));
        Assert.Equal((200, 400), (saved.Width, saved.Height));   // portrait now
    }

    [Fact]
    public async Task Owner_can_replace_and_remove_a_photo_and_a_missing_file_falls_back_to_the_icon()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var teh = t.AddProduct("Es Teh Manis", 5_000, 1_500, 10, FnbCategory.Minuman);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Stock.SetPhotoAsync(op, teh, Png(50, 50, SKColors.Red)));   // owner only

        t.Gate.Open(StockService.ProductArea);
        await t.Stock.SetPhotoAsync(op, teh, Png(50, 50, SKColors.Red));
        var first = (await t.Food.MenuAsync()).Single().PhotoFile;
        await t.Stock.SetPhotoAsync(op, teh, Png(50, 50, SKColors.Blue));   // "Ganti foto"
        var second = (await t.Food.MenuAsync()).Single().PhotoFile;
        Assert.NotEqual(first, second);   // new file name -> no stale cache anywhere
        Assert.Equal($"/photos/{second}", (await t.Agents.FoodMenuAsync(7)).Items.Single().PhotoUrl);

        File.Delete(t.Photos.PathOf(second)!);
        Assert.Null(t.Photos.Url(second));   // missing file -> icon, not a broken image
        Assert.Null(t.Photos.ThumbPathOf(second));

        await t.Stock.SetPhotoAsync(op, teh, null);   // "Hapus foto"
        Assert.Null((await t.Food.MenuAsync()).Single().PhotoFile);
        Assert.Throws<InvalidOperationException>(() => t.Photos.Save(Encoding.UTF8.GetBytes("bukan foto, cuma diganti .jpg")));
        foreach (var bad in new[] { @"..\warnet.db", "../x.jpg", @"C:\Windows\win.ini", "ABC.jpg", null }) Assert.Null(t.Photos.PathOf(bad));
    }

    [Fact]
    public async Task Dev_photos_fill_only_empty_never_chosen_products_and_a_removed_photo_does_not_come_back()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var mie = t.AddProduct("Indomie Goreng Telur", 12_000, 7_000, 5);
        var teh = t.AddProduct("Es Teh Manis", 5_000, 1_500, 5, FnbCategory.Minuman);
        var nasi = t.AddProduct("Nasi Goreng", 18_000, 10_000, 5);
        var folder = Path.Combine(Path.GetTempPath(), "warnet-devphotos-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "Mie goreng.png"), Png(60, 40, SKColors.Orange));
            File.WriteAllBytes(Path.Combine(folder, "Teh manis.png"), Png(60, 40, SKColors.Brown));
            File.WriteAllBytes(Path.Combine(folder, "catatan.txt"), "bukan foto"u8.ToArray());
            t.Gate.Open(StockService.ProductArea);
            await t.Stock.SetPhotoAsync(op, teh, Png(30, 30, SKColors.Red));   // the owner chose his own photo

            var done = FoodService.ImportDevPhotos(t.Factory, t.Photos, folder);

            Assert.Equal(["Mie goreng.png -> Indomie Goreng Telur"], done);   // Teh: owner's photo kept; Nasi: no file
            var photos = (await t.Food.MenuAsync()).ToDictionary(m => m.ProductId, m => m.PhotoFile);
            Assert.NotNull(photos[mie]);
            Assert.Null(photos[nasi]);

            await t.Stock.SetPhotoAsync(op, mie, null);   // "Hapus foto"
            Assert.Empty(FoodService.ImportDevPhotos(t.Factory, t.Photos, folder));   // next start: stays removed
            Assert.Null((await t.Food.MenuAsync()).Single(m => m.ProductId == mie).PhotoFile);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
