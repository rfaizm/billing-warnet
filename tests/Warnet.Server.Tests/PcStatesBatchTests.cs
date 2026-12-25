using Warnet.Core;

namespace Warnet.Server.Tests;

// The per-second push reads all online PCs at once: it must give exactly what one-PC-at-a-time gives.
public class PcStatesBatchTests
{
    [Fact]
    public async Task All_pcs_at_once_equals_one_by_one()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, 1, 2, PcId: 7), 1_000_000);
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, 1, 1, PcId: 8), 1_000_000);
        t.Time.Advance(TimeSpan.FromMinutes(3));
        await t.Ticker.TickOnceAsync();

        int[] pcs = [7, 8, 9];
        var batch = await t.Agents.GetStatesAsync(pcs);
        foreach (var pc in pcs)
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(await t.Agents.GetStateAsync(pc)), System.Text.Json.JsonSerializer.Serialize(batch[pc]));
        Assert.True(batch[7].SecondsLeft > batch[8].SecondsLeft);
    }
}
