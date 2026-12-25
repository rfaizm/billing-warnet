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
    [InlineData(115_000, 40, 2_875L)]   // exact
    [InlineData(100_000, 3, 33_334L)]   // rounded up
    [InlineData(0, 40, null)]
    [InlineData(115_000, 0, null)]
    public void Cost_per_piece_from_a_pack(long packPrice, int pieces, long? expected) =>
        Assert.Equal(expected, FnbRules.UnitCost(packPrice, pieces));
}