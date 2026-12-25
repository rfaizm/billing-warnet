using Warnet.Core;

namespace Warnet.Core.Tests;

// Alur 9: antrean rules without a database.
public class QueueRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 25, 3, 0, 0, DateTimeKind.Utc);   // 10:00 WIB

    private static QueueEntry Entry(string name = "Rizal") => new(name, null, 3, QueueSource.WalkIn, 1, Now, 1);

    [Theory]
    [InlineData("", "Isi nama (min. 2 huruf).")]
    [InlineData("  R  ", "Isi nama (min. 2 huruf).")]
    [InlineData("Rizal", null)]
    [InlineData("Ri", null)]
    [InlineData("12345678901234567890", null)]
    [InlineData("123456789012345678901", "Nama maksimal 20 huruf.")]
    public void Name_rules(string name, string? error) => Assert.Equal(error, QueueRules.NameError(name));

    [Fact]
    public void Name_is_trimmed_and_spaces_collapsed() => Assert.Equal("Rizal 2", Entry("  Rizal    2 ").Name);

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("0812-0000 1111", null)]
    [InlineData("08123", "No HP terlalu pendek. Boleh dikosongkan.")]
    [InlineData("081234567", null)]                     // 9 digits
    [InlineData("08123456789012", null)]                // 14 digits
    [InlineData("081234567890123", "No HP terlalu panjang (maksimal 14 angka).")]
    [InlineData("0812abc4567", "No HP hanya angka. Boleh dikosongkan.")]
    public void Phone_rules(string? phone, string? error) => Assert.Equal(error, QueueRules.PhoneError(phone));

    [Fact]
    public void Phone_is_stored_as_digits_and_shown_with_dashes()
    {
        var e = new QueueEntry("Siti", "0812-0000 2222", 1, QueueSource.WhatsApp, 1, Now, 1);
        Assert.Equal("081200002222", e.Phone);
        Assert.Equal("0812-0000-2222", QueueRules.FormatPhone(e.Phone!));
        Assert.Null(new QueueEntry("Andre", "  ", 1, QueueSource.WalkIn, 1, Now, 1).Phone);
    }

    [Fact]
    public void Same_name_ignores_case_and_spaces()
    {
        Assert.True(QueueRules.SameName("rizal", " RIZAL "));
        Assert.False(QueueRules.SameName("Rizal", "Rizal 2"));
        Assert.Equal("\"Rizal\" sudah ada di antrean VIP. Tambahkan pembeda, contoh: Rizal 2.", QueueRules.DuplicateText("Rizal", "VIP"));
    }

    [Fact]
    public void Call_arrive_finish()
    {
        var e = Entry();
        e.Call(22, Now, 300);
        Assert.Equal(QueueStatus.Called, e.Status);
        Assert.Equal(300, e.SecondsLeft(Now));
        e.Arrive(Now.AddSeconds(200), 300);   // full hold time again
        Assert.Equal(300, e.SecondsLeft(Now.AddSeconds(200)));
        e.Finish(Now.AddSeconds(260));
        Assert.Equal(QueueStatus.Done, e.Status);
        Assert.Equal(22, e.PcId);   // kept for "main di PC 22"
    }

    [Fact]
    public void Extend_only_once_per_call()
    {
        var e = Entry();
        e.Call(22, Now, 300);
        e.Extend(300);
        Assert.Equal(600, e.SecondsLeft(Now));
        Assert.Throws<InvalidOperationException>(() => e.Extend(300));
        // A new call (back to the front, called again) may extend again.
        e.BackToFront(0);
        e.Call(23, Now, 300);
        e.Extend(300);
        Assert.True(e.Extended);
    }

    [Fact]
    public void Miss_then_requeue_goes_to_the_end()
    {
        var e = Entry();
        e.Call(22, Now, 300);
        e.Miss(Now.AddMinutes(5), "waktu tahan habis");
        Assert.Equal(QueueStatus.Missed, e.Status);
        Assert.False(e.IsActive);
        e.Requeue(Now.AddMinutes(9), 99);
        Assert.Equal(QueueStatus.Waiting, e.Status);
        Assert.Equal(99, e.Order);
        Assert.Equal(Now.AddMinutes(9), e.QueuedAtUtc);
        Assert.Null(e.PcId);
    }

    [Fact]
    public void Back_to_front_waits_again_without_a_pc()
    {
        var e = Entry();
        e.Call(22, Now, 300);
        e.BackToFront(-3);
        Assert.Equal((QueueStatus.Waiting, (int?)null, -3L), (e.Status, e.PcId, e.Order));
    }

    [Fact]
    public void Pause_moves_the_end_of_the_hold()
    {
        var e = Entry();
        e.Call(22, Now, 300);
        e.PauseHold(TimeSpan.FromSeconds(40));
        Assert.Equal(300, e.SecondsLeft(Now.AddSeconds(40)));
    }

    [Fact]
    public void Fresh_hold_after_restart_only_when_expired()
    {
        var e = Entry();
        e.Call(22, Now, 300);
        Assert.False(e.FreshHoldAfterRestart(Now.AddSeconds(100), 300));
        Assert.True(e.FreshHoldAfterRestart(Now.AddMinutes(30), 300));
        Assert.Equal(300, e.SecondsLeft(Now.AddMinutes(30)));
        Assert.Equal(QueueStatus.Called, e.Status);
    }

    [Fact]
    public void Remove_only_while_waiting_unless_end_of_day()
    {
        var e = Entry();
        e.Call(22, Now, 300);
        Assert.Throws<InvalidOperationException>(() => e.Remove(Now, "dihapus operator"));
        e.Remove(Now, "tutup hari", endOfDay: true);
        Assert.Equal(QueueStatus.Removed, e.Status);
    }

    [Fact]
    public void Wrong_steps_are_refused()
    {
        var e = Entry();
        Assert.Throws<InvalidOperationException>(() => e.Arrive(Now, 300));
        Assert.Throws<InvalidOperationException>(() => e.Finish(Now));
        Assert.Throws<InvalidOperationException>(() => e.Miss(Now, "x"));
        Assert.Throws<InvalidOperationException>(() => e.Requeue(Now, 2));
    }

    [Fact]
    public void Day_is_over_after_23_59_59_wib()
    {
        var created = Now;                                           // 25 Dec 10:00 WIB
        Assert.False(QueueRules.DayIsOver(created, new DateTime(2026, 12, 25, 16, 59, 59, DateTimeKind.Utc)));   // 23:59:59 WIB
        Assert.True(QueueRules.DayIsOver(created, new DateTime(2026, 12, 25, 17, 0, 0, DateTimeKind.Utc)));      // 00:00 WIB
        Assert.Equal(new DateTime(2026, 12, 24, 17, 0, 0, DateTimeKind.Utc), QueueRules.DayStartUtc(Now));
    }

    [Fact]
    public void Hold_options_and_texts()
    {
        Assert.True(QueueRules.HoldSecondsAllowed(300));
        Assert.False(QueueRules.HoldSecondsAllowed(120));
        Assert.Equal("5 menit", QueueRules.HoldText(300));
        Assert.Equal("10 detik", QueueRules.HoldText(10));
    }

    [Fact]
    public void Tv_promo_from_real_prices() =>
        Assert.Equal("Paket 100 Jam Regular Rp600.000 · Hemat Rp200.000 · Khusus member", QueueRules.PromoText("Regular", 600_000, 8_000));
}
