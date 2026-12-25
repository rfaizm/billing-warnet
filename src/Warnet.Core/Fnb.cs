namespace Warnet.Core;

// Alur 8: food & drinks (F&B), stock, food orders.

public enum FnbCategory { Makanan, Minuman, Snack }

// Bought per carton (Faiz's prototype "Per kardus"): price of 1 carton, pieces in it (min 2), extra cost per piece (egg, gas, cup).
public sealed record Carton(long Price, int Size, long Extra = 0);

// One thing for sale, e.g. "Indomie Goreng Telur". Never deleted (only made inactive).
public sealed class Product
{
    public const int MinName = 2, MaxName = 30, DefaultLowLimit = 5;

    public int Id { get; private set; }
    public string Name { get; private set; } = "";
    public string NameKey { get; private set; } = "";   // lower case, for "unique ignoring case"
    public FnbCategory Category { get; private set; }
    public long Price { get; private set; }             // selling price
    public long CostPrice { get; private set; }         // harga modal: owner only, never sent to a customer PC
    public int LowStockLimit { get; private set; } = DefaultLowLimit;
    public bool Active { get; private set; } = true;
    public string? PhotoFile { get; private set; }      // "<32 hex>.jpg" in the photo folder; null = placeholder
    public bool PhotoChosen { get; private set; }       // the owner picked or removed a photo: never auto-imported again (Debug dev photos)
    public long? CartonPrice { get; private set; }      // "Per kardus" (owner only, like the cost); null = bought "Per buah"
    public int? CartonSize { get; private set; }        // pieces per carton: the operator may see it (Stok masuk per kardus)
    public long ExtraCost { get; private set; }         // extra cost per piece (owner only)
    public int Stock { get; private set; }               // pieces in the shop (kept equal to the sum of its StockMovements)
    public DateTime CreatedAtUtc { get; private set; }

    private Product() { } // for EF Core

    public Product(string name, FnbCategory category, long price, long costPrice, int lowLimit, DateTime nowUtc)
    {
        Set(name, category, price, costPrice, lowLimit);
        CreatedAtUtc = nowUtc;
    }

    public void Set(string name, FnbCategory category, long price, long costPrice, int lowLimit)
    {
        if (FnbRules.ProductError(name, price, costPrice, lowLimit) is { } error) throw new InvalidOperationException(error);
        Name = name.Trim();
        NameKey = FnbRules.Key(name);
        Category = category;
        Price = price;
        CostPrice = costPrice;
        LowStockLimit = lowLimit;
    }

    public void SetCost(long cost)
    {
        if (cost < 0) throw new InvalidOperationException("Harga modal tidak boleh minus.");
        CostPrice = cost;
    }

    // null = "Per buah" (clears the carton values). Otherwise the cost is calculated from the carton.
    public void SetCarton(Carton? c)
    {
        if (c is not null && FnbRules.CartonError(c) is { } error) throw new InvalidOperationException(error);
        CartonPrice = c?.Price;
        CartonSize = c?.Size;
        ExtraCost = c?.Extra ?? 0;
        if (c is not null) CostPrice = FnbRules.CartonCost(c);
    }

    public void SetActive(bool active) => Active = active;
    // byOwner: "Pilih / Ganti / Hapus foto" in Produk & harga. Auto (Debug dev photos) only fills an empty, never-chosen photo.
    public void SetPhoto(string? file, bool byOwner = true)
    {
        PhotoFile = file;
        if (byOwner) PhotoChosen = true;
    }

    // Only through a StockMovement (both saved together).
    public void ChangeStock(int delta) => Stock += delta;
}

public enum StockMoveType { Sold, StockIn, Adjust, VoidReturn }

// One change of stock. Append-only: never changed or deleted.
public sealed class StockMovement
{
    public long Id { get; private set; }
    public int ProductId { get; private set; }
    public DateTime AtUtc { get; private set; }
    public int Qty { get; private set; }                // + in, − out
    public StockMoveType Type { get; private set; }
    public string? Reason { get; private set; }         // Penyesuaian: Rusak / Kedaluwarsa / ...
    public string? Note { get; private set; }
    public int? OperatorId { get; private set; }
    public string? OrderNo { get; private set; }        // "P003" / "M012"
    public long? UnitCost { get; private set; }         // old rows only: Stok masuk no longer sets a cost (kept so old databases still read)
    public int StockAfter { get; private set; }

    private StockMovement() { } // for EF Core

    public StockMovement(Product p, int qty, StockMoveType type, DateTime nowUtc, int? operatorId,
        string? reason = null, string? note = null, string? orderNo = null, long? unitCost = null)
    {
        ProductId = p.Id;
        Qty = qty;
        Type = type;
        AtUtc = nowUtc;
        OperatorId = operatorId;
        Reason = reason;
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        OrderNo = orderNo;
        UnitCost = unitCost;
        p.ChangeStock(qty);
        StockAfter = p.Stock;
    }

    public string TypeText => Type switch
    {
        StockMoveType.Sold => "Terjual",
        StockMoveType.StockIn => "Stok masuk",
        StockMoveType.Adjust => "Penyesuaian",
        _ => "Batal"
    };
}

public enum FoodSource { Counter, Pc }   // P001.. / M001..

public enum FoodStatus
{
    AwaitingPayment,   // QRIS open (stock held while the payment is pending and not expired)
    New,               // "Baru"
    Cooking,           // "Diproses"
    Delivered,         // "Diantar"
    PickedUp,          // "Ambil di kasir": done at once
    NotServed,         // "Tidak bisa disajikan": money back in cash
    Voided             // cancelled in Transaksi (counter orders only)
}

public sealed class FoodOrder
{
    public int Id { get; private set; }
    public string? No { get; private set; }             // given when paid: "P003" / "M012"
    public FoodSource Source { get; private set; }
    public int? PcId { get; private set; }               // deliver to this PC (null = "Ambil di kasir")
    public string? Note { get; private set; }
    public FoodStatus Status { get; private set; }
    public int? PaymentId { get; private set; }
    public long Total { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? PaidAtUtc { get; private set; }
    public DateTime StatusAtUtc { get; private set; }
    public bool StockShort { get; private set; }        // paid after the hold ended and the stock was not enough
    public string? NotServedReason { get; private set; }
    public List<FoodOrderItem> Items { get; private set; } = [];

    private FoodOrder() { } // for EF Core

    public FoodOrder(FoodSource source, int? pcId, string? note, IEnumerable<FoodOrderItem> items, DateTime nowUtc)
    {
        Source = source;
        PcId = pcId;
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        Items = [.. items];
        Total = Items.Sum(i => i.Price * i.Qty);
        Status = FoodStatus.AwaitingPayment;
        CreatedAtUtc = StatusAtUtc = nowUtc;
    }

    public bool IsPickup => PcId is null;
    public bool IsActive => Status is FoodStatus.New or FoodStatus.Cooking;

    public void SetPayment(int paymentId) => PaymentId = paymentId;

    public void MarkPaid(string no, DateTime nowUtc, bool stockShort)
    {
        No = no;
        PaidAtUtc = nowUtc;
        StockShort = stockShort;
        SetStatus(IsPickup ? FoodStatus.PickedUp : FoodStatus.New, nowUtc);
    }

    // Baru -> Diproses -> Diantar.
    public void Advance(DateTime nowUtc)
    {
        var next = Status switch
        {
            FoodStatus.New => FoodStatus.Cooking,
            FoodStatus.Cooking => FoodStatus.Delivered,
            _ => throw new InvalidOperationException("Pesanan ini sudah selesai.")
        };
        SetStatus(next, nowUtc);
    }

    public void MarkNotServed(string reason, DateTime nowUtc)
    {
        if (!IsActive) throw new InvalidOperationException("Hanya pesanan Baru / Diproses yang bisa ditandai tidak bisa disajikan.");
        NotServedReason = reason;
        SetStatus(FoodStatus.NotServed, nowUtc);
    }

    public void MarkVoided(DateTime nowUtc) => SetStatus(FoodStatus.Voided, nowUtc);

    private void SetStatus(FoodStatus s, DateTime nowUtc)
    {
        Status = s;
        StatusAtUtc = nowUtc;
    }
}

// A copy of what was sold: name, quantity, selling price AND cost price at the time of the sale.
public sealed class FoodOrderItem
{
    public int Id { get; private set; }
    public int FoodOrderId { get; private set; }
    public int ProductId { get; private set; }
    public string Name { get; private set; } = "";
    public int Qty { get; private set; }
    public long Price { get; private set; }
    public long Cost { get; private set; }

    private FoodOrderItem() { } // for EF Core

    public FoodOrderItem(Product p, int qty)
    {
        if (qty <= 0) throw new ArgumentOutOfRangeException(nameof(qty));
        ProductId = p.Id;
        Name = p.Name;
        Qty = qty;
        Price = p.Price;
        Cost = p.CostPrice;
    }
}

public static class FnbRules
{
    public const int MaxNote = 100;
    public const string Other = "Lainnya";
    public static readonly string[] AdjustReasons = ["Rusak", "Kedaluwarsa", "Salah hitung", "Dipakai sendiri", Other];
    public static readonly string[] NotServedReasons = ["Stok habis", "Barang rusak", Other];

    public static string Key(string name) => (name ?? "").Trim().ToLowerInvariant();

    public static string? ProductError(string? name, long price, long cost, int lowLimit)
    {
        var n = (name ?? "").Trim();
        if (n.Length is < Product.MinName or > Product.MaxName) return $"Nama produk {Product.MinName}–{Product.MaxName} huruf.";
        if (price <= 0) return "Harga jual harus lebih dari Rp0.";
        if (cost < 0) return "Harga modal tidak boleh minus.";
        if (lowLimit < 0) return "Batas stok menipis tidak boleh minus.";
        return null;
    }

    // Warning only (does not block): selling at a loss.
    public static string? CostWarning(long price, long cost) =>
        cost >= price ? "Harga modal sama atau lebih dari harga jual: tidak ada laba." : null;

    public static string? ReasonError(string[] reasons, string? reason, string? note)
    {
        if (reason is null || !reasons.Contains(reason)) return "Pilih alasan.";
        if (reason == Other && (note ?? "").Trim().Length < 3) return "Tulis catatan (minimal 3 huruf).";
        return null;
    }

    public static string Text(string reason, string? note) => string.IsNullOrWhiteSpace(note) ? reason : $"{reason} ({note.Trim()})";

    // Aman / Menipis / Habis, from what is available (stock − held).
    public static string StockStatus(int available, int lowLimit) => available <= 0 ? "Habis" : available <= lowLimit ? "Menipis" : "Aman";

    public static string StatusText(FoodStatus s) => s switch
    {
        FoodStatus.AwaitingPayment => "Menunggu bayar",
        FoodStatus.New => "Baru",
        FoodStatus.Cooking => "Diproses",
        FoodStatus.Delivered => "Diantar",
        FoodStatus.PickedUp => "Diambil di kasir",
        FoodStatus.NotServed => "Tidak bisa disajikan",
        _ => "Dibatalkan"
    };

    public static string ItemsText(IEnumerable<FoodOrderItem> items) => string.Join(", ", items.Select(i => $"{i.Name} ×{i.Qty}"));

    // Photo file -> product, from the file name ("Mie goreng.png" -> "Indomie Goreng Telur"). Best score first; each product once.
    // Score: same words (1 each) + a file word inside a product word ("mie" in "indomie", 0.5). No shared word = no match.
    // "Per kardus": cost per piece = carton price / pieces, rounded UP (profit never shown too high), + extra cost per piece.
    public static long CartonCost(Carton c) => (c.Price + c.Size - 1) / c.Size + c.Extra;

    public static string? CartonError(Carton c) =>
        c.Price <= 0 ? "Isi harga 1 kardus."
        : c.Size < 2 ? "Isi kardus minimal 2 buah."
        : c.Extra < 0 ? "Biaya tambahan tidak boleh minus."
        : null;

    public static Dictionary<string, int?> MatchPhotos(IEnumerable<string> fileNames, IEnumerable<(int Id, string Name)> products)
    {
        static string[] Words(string s) => s.ToLowerInvariant().Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries);
        var files = fileNames.ToList();
        var list = products.ToList();
        var scores = (from f in files
                      let fw = Words(Path.GetFileNameWithoutExtension(f))
                      from p in list
                      let pw = Words(p.Name)
                      let score = fw.Count(pw.Contains) + 0.5 * fw.Count(w => w.Length >= 3 && pw.Any(x => x != w && x.Contains(w)))
                      where score >= 1
                      orderby score descending, Math.Abs(fw.Length - pw.Length)
                      select (File: f, p.Id, Score: score)).ToList();
        var result = files.ToDictionary(f => f, _ => (int?)null);
        var used = new HashSet<int>();
        foreach (var (file, id, _) in scores)
            if (result[file] is null && used.Add(id)) result[file] = id;
        return result;
    }

    // "7", "07", "PC 7", "pc07" -> 7; "M012" -> null
    public static int? PcNumber(string? search)
    {
        var q = (search ?? "").Trim().ToLowerInvariant().Replace("pc", "").Trim();
        return int.TryParse(q, out var n) ? n : null;
    }
}
