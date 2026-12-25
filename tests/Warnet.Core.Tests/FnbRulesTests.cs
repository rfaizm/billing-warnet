using Warnet.Core;

namespace Warnet.Core.Tests;

public class FnbRulesTests
{
    [Fact]
    public void Photo_file_names_are_matched_to_the_demo_products()
    {
        (int, string)[] products =
        [
            (1, "Indomie Goreng Telur"), (2, "Indomie Kuah Telur"), (3, "Nasi Goreng"), (4, "Roti Bakar Cokelat"), (5, "Es Teh Manis"),
            (6, "Kopi Susu"), (7, "Es Jeruk"), (8, "Air Mineral"), (9, "Kentang Goreng"), (10, "Chitato")
        ];
        string[] files = ["air mineral.png", "chitato.png", "Es jeruk.png", "Es kopi.png", "Indomie kuah.png", "kentang goreng.png",
            "Mie goreng.png", "Nasi goreng.png", "Roti bakar cokelat.png", "Teh manis.png", "foto liburan.jpg"];

        var m = FnbRules.MatchPhotos(files, products);

        Assert.Equal(8, m["air mineral.png"]);
        Assert.Equal(10, m["chitato.png"]);
        Assert.Equal(7, m["Es jeruk.png"]);
        Assert.Equal(6, m["Es kopi.png"]);
        Assert.Equal(2, m["Indomie kuah.png"]);
        Assert.Equal(9, m["kentang goreng.png"]);
        Assert.Equal(1, m["Mie goreng.png"]);
        Assert.Equal(3, m["Nasi goreng.png"]);
        Assert.Equal(4, m["Roti bakar cokelat.png"]);
        Assert.Equal(5, m["Teh manis.png"]);
        Assert.Null(m["foto liburan.jpg"]);
    }

    [Theory]
    [InlineData(118_000, 40, 4_000, 6_950L)]   // 2.950 + 4.000
    [InlineData(100_000, 30, 0, 3_334L)]       // 3.333,33 rounded UP
    [InlineData(115_000, 40, 0, 2_875L)]       // exact
    public void Carton_cost_per_piece(long price, int size, long extra, long expected) =>
        Assert.Equal(expected, FnbRules.CartonCost(new Carton(price, size, extra)));

    [Fact]
    public void Carton_errors()
    {
        Assert.Equal("Isi harga 1 kardus.", FnbRules.CartonError(new Carton(0, 40)));
        Assert.Equal("Isi kardus minimal 2 buah.", FnbRules.CartonError(new Carton(118_000, 1)));
        Assert.NotNull(FnbRules.CartonError(new Carton(118_000, 40, -1)));
        Assert.Null(FnbRules.CartonError(new Carton(118_000, 2)));
    }
}