using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Warnet.Contracts;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server.Tests;

// Alur 8 "Per kardus": cost from a carton (server side), Stok masuk per carton, nothing of it for the operator / PC.
public class CartonTests
{
    [Fact]
    public async Task The_server_calculates_the_cost_from_the_carton_and_per_buah_clears_it()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>   // owner only
            t.Stock.SaveProductAsync(op, null, "Indomie Goreng", FnbCategory.Makanan, 12_000, 0, 5, carton: new Carton(118_000, 40, 4_000)));

        t.Gate.Open(StockService.ProductArea);
        Assert.Null(await t.Stock.SaveProductAsync(op, null, "Indomie Goreng", FnbCategory.Makanan, 12_000, 1, 5, carton: new Carton(118_000, 40, 4_000)));
        var p = (await t.Stock.ProductsAsync()).Single();
        Assert.Equal(6_950, p.Cost);                                   // 2.950 + 4.000, not the 1 the screen sent
        Assert.Equal(new Carton(118_000, 40, 4_000), p.Carton);         // "Ubah" shows the saved values again
        Assert.Equal(5_050, p.Profit);

        Assert.Equal("Isi kardus minimal 2 buah.", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            t.Stock.SaveProductAsync(op, p.Id, p.Name, p.Category, 12_000, 0, 5, carton: new Carton(118_000, 1)))).Message);
        Assert.Equal("Isi harga 1 kardus.", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            t.Stock.SaveProductAsync(op, p.Id, p.Name, p.Category, 12_000, 0, 5, carton: new Carton(0, 40)))).Message);
        Assert.NotNull(await t.Stock.SaveProductAsync(op, p.Id, p.Name, p.Category, 3_000, 0, 5, carton: new Carton(118_000, 40, 4_000)));   // warn, not block

        await t.Stock.SaveProductAsync(op, p.Id, p.Name, p.Category, 12_000, 6_950, 5);   // back to "Per buah"
        p = (await t.Stock.ProductsAsync()).Single();
        Assert.Null(p.Carton);
        Assert.Equal(6_950, p.Cost);
        Assert.Null((await t.Stock.ListAsync()).Single().CartonSize);
    }

    [Fact]
    public async Task Stock_in_per_carton_counts_pieces_and_old_history_stays_when_the_size_changes()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var air = t.AddProduct("Air Mineral", 4_000, 2_200, 20, FnbCategory.Minuman);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Stock.StockInAsync(op, air, 2, perCarton: true));   // no carton yet

        t.Gate.Open(StockService.ProductArea);
        await t.Stock.SaveProductAsync(op, air, "Air Mineral", FnbCategory.Minuman, 4_000, 0, 5, carton: new Carton(52_800, 24));
        t.Gate.Lock();   // the operator again

        var row = (await t.Stock.ListAsync()).Single();
        Assert.Equal(24, row.CartonSize);
        Assert.Equal(68, (await t.Stock.StockInAsync(op, air, 2, perCarton: true)).Stock);   // 20 + 2 x 24
        Assert.Equal(71, (await t.Stock.StockInAsync(op, air, 3)).Stock);                     // per buah still works

        t.Gate.Open(StockService.ProductArea);
        await t.Stock.SaveProductAsync(op, air, "Air Mineral", FnbCategory.Minuman, 4_000, 0, 5, carton: new Carton(60_000, 30));
        var first = (await t.Stock.HistoryAsync()).Single(h => h.Note == "2 kardus x 24");
        Assert.Equal(48, first.Qty);   // not changed by the new size
    }

    [Fact]
    public async Task Operator_and_pc_never_get_carton_price_extra_or_cost()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var mie = t.AddProduct("Indomie Goreng", 12_000, 7_000, 10);
        t.Gate.Open(StockService.ProductArea);
        await t.Stock.SaveProductAsync(op, mie, "Indomie Goreng", FnbCategory.Makanan, 12_000, 0, 5, carton: new Carton(118_000, 40, 4_000));

        string[] secret = ["Cost", "CostPrice", "CartonPrice", "ExtraCost", "Extra", "Carton", "Profit"];
        foreach (var type in new[] { typeof(StockRow), typeof(FoodMenuItemDto) })
            Assert.DoesNotContain(type.GetProperties(), pr => secret.Contains(pr.Name));
        var menu = await t.Agents.FoodMenuAsync(7);
        Assert.DoesNotContain("118000", System.Text.Json.JsonSerializer.Serialize(menu));
        Assert.DoesNotContain("6950", System.Text.Json.JsonSerializer.Serialize(menu));
    }

    [Fact]
    public void An_old_database_keeps_its_products_as_per_buah()
    {
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<WarnetDbContext>().UseSqlite(conn).Options;
        using (var db = new WarnetDbContext(options))
        {
            db.GetService<IMigrator>().Migrate("20261224155342_Alur8PhotoChosen");   // the database before "Per kardus"
            db.Database.ExecuteSqlRaw("""
                INSERT INTO Products (Name, NameKey, Category, Price, CostPrice, LowStockLimit, Active, PhotoFile, PhotoChosen, Stock, CreatedAtUtc)
                VALUES ('Kopi Susu', 'kopi susu', 1, 8000, 3500, 5, 1, NULL, 0, 12, '2026-12-24 10:00:00')
                """);
            db.Database.Migrate();
        }
        using (var db = new WarnetDbContext(options))
        {
            var p = db.Products.Single();
            Assert.Equal((null, null, 0L, 3_500L, 12), (p.CartonPrice, p.CartonSize, p.ExtraCost, p.CostPrice, p.Stock));
        }
    }
}
