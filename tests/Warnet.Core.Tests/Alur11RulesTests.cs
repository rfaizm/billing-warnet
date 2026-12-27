using Warnet.Core;

namespace Warnet.Core.Tests;

// Alur 11: setup, prices, pairing, backup and banner rules.
public class Alur11RulesTests
{
    [Theory]
    [InlineData("123456", true)]
    [InlineData("654321", true)]
    [InlineData("000000", true)]
    [InlineData("135790", false)]
    public void Weak_pins_are_refused(string pin, bool weak)
    {
        Assert.Equal(weak, SetupRules.WeakPin(pin));
        Assert.Equal(weak, SetupRules.PinError(pin, pin) is not null);
    }

    [Theory]
    [InlineData("budi", true)]
    [InlineData("budi_01.k", true)]
    [InlineData("BUDI", true)]   // made lowercase
    [InlineData("bu", false)]
    [InlineData("budi santoso", false)]
    [InlineData("abcdefghijklmnopqrstu", false)]
    public void Username_3_to_20_simple_characters(string username, bool ok) => Assert.Equal(ok, SetupRules.UsernameError(username) is null);

    [Fact]
    public void Go_live_today_up_to_31_days()
    {
        var today = new DateOnly(2026, 12, 27);
        Assert.Null(SetupRules.GoLiveError(today, today));
        Assert.Null(SetupRules.GoLiveError(today.AddDays(31), today));
        Assert.NotNull(SetupRules.GoLiveError(today.AddDays(32), today));
        Assert.Null(SetupRules.GoLiveError(today.AddDays(-1), today));     // a few days back is fine (started earlier)
        Assert.NotNull(SetupRules.GoLiveError(today.AddDays(-32), today));
    }

    [Fact]
    public void Price_min_500_step_500_with_warnings()
    {
        Assert.NotNull(PriceRules.PriceError(0));
        Assert.NotNull(PriceRules.PriceError(7_250));
        Assert.Null(PriceRules.PriceError(500));
        Assert.NotNull(PriceRules.Warning(5, 40_000, 35_000, 8_000));   // same as 5 x single hours
        Assert.NotNull(PriceRules.Warning(5, 70_000, 35_000, 8_000));   // +100%
        Assert.Null(PriceRules.Warning(5, 36_000, 35_000, 8_000));
    }

    [Fact]
    public void Validity_round_trip()
    {
        var v = PriceRules.ParseValidity(PriceRules.FormatValidity(new Dictionary<int, int> { [5] = 48, [10] = 72, [100] = 1440 }));
        Assert.Equal(48, v[5]);
        Assert.Equal(1440, v[100]);
        Assert.Equal(PriceRules.DefaultValidity[10], PriceRules.ParseValidity(null)[10]);
    }

    [Fact]
    public void Split_uses_only_sold_packages()
    {
        Assert.Equal([(5, 1), (1, 2)], PackagePricing.SplitHours(7));
        Assert.Equal([(1, 7)], PackagePricing.SplitHours(7, [1, 10]));
        Assert.Equal([(10, 1), (1, 2)], PackagePricing.SplitHours(12, [10]));   // 1 h always included
    }

    [Fact]
    public void Pairing_code_and_key()
    {
        for (var i = 0; i < 50; i++) Assert.True(PairingRules.IsCode(PairingRules.NewCode()));
        Assert.False(PairingRules.IsCode("12345"));
        Assert.False(PairingRules.IsCode("12a456"));
        var token = PairingRules.NewToken();
        Assert.Equal(64, PairingRules.Hash(token).Length);
        Assert.NotEqual(PairingRules.Hash(token), PairingRules.Hash(PairingRules.NewToken()));
        Assert.NotNull(PairingRules.NumberError(0));
        Assert.NotNull(PairingRules.NumberError(100));
        Assert.Null(PairingRules.NumberError(99));
    }

    [Fact]
    public void Backup_names_are_recognised()
    {
        var at = new DateTime(2026, 12, 27, 4, 0, 0);
        Assert.Equal("warnet-backup-20261227-0400.db", BackupRules.FileName(at));
        Assert.True(BackupRules.IsOurs(BackupRules.FileName(at, 2)));
        Assert.Equal(at, BackupRules.DateOf(BackupRules.FileName(at, 2)));
        Assert.False(BackupRules.IsOurs("warnet-backup-catatan.db"));
        Assert.False(BackupRules.IsOurs("warnet-backup-20261227-0400.db.bak"));
        Assert.Equal("warnet-backup-20261227-0400.media", BackupRules.MediaFolderName(BackupRules.FileName(at)));
        Assert.True(BackupRules.IsOurMedia("warnet-backup-20261227-0400-2.media"));
        Assert.False(BackupRules.IsOurMedia("warnet-backup-catatan.media"));
        Assert.False(BackupRules.IsOurMedia("foto-saya"));
        Assert.True(BackupRules.SameDrive(@"E:\coba\a.db", @"e:\WarnetBackup"));
        Assert.False(BackupRules.SameDrive(@"E:\coba\a.db", @"D:\WarnetBackup"));
    }

    [Fact]
    public void Banner_image_is_known_by_its_bytes()
    {
        Assert.Equal("png", BannerRules.ImageKind([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]));
        Assert.Equal("jpg", BannerRules.ImageKind([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Null(BannerRules.ImageKind("GIF89a"u8));
        Assert.NotNull(BannerRules.ImageError(new byte[BannerRules.MaxBytes + 1]));
    }

    [Fact]
    public void Warnings_come_from_the_list()
    {
        Assert.Equal(RuleOptions.DefaultWarnings, RuleOptions.ParseWarnings(null));
        Assert.Equal([15, 3], RuleOptions.ParseWarnings("3,15,7"));
    }
}
