using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Warnet.Core;
using Warnet.Infrastructure;
using Warnet.Server;

namespace Warnet.Server.Tests;

// A fresh SQLite database in memory for each test, with Budi and Andi (password 1234),
// 24 PCs and the C3NeT packages. Midtrans is faked (no internet).
public sealed class TestDb : IDisposable
{
    public const string FakeServerKey = "SB-test-key";

    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly ServiceProvider _sp;

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 21, 3, 0, 0, TimeSpan.Zero)); // 10:00 WIB
    public FakeMidtrans Midtrans { get; } = new();
    public IDbContextFactory<WarnetDbContext> Factory { get; }
    public OperatorService Operators { get; }
    public ShiftService Shifts { get; }
    public SaleService Sales { get; }
    public DashboardService Dashboard { get; }
    public OpenPayments OpenPayments { get; } = new();
    public SessionTicker Ticker { get; }
    public OrderService Orders { get; }
    public AgentService Agents { get; }
    public MemberService Members { get; }
    public OwnerPinService OwnerPin { get; }
    public TransactionService Tx { get; }
    public ShiftCloseService ShiftClose { get; }
    public OwnerGate Gate { get; }
    public PcLive Live { get; }
    public PcControlService Control { get; }
    public RecordingWake Wake { get; } = new();
    public CashService Cash { get; }
    public PhotoStore Photos { get; } = new(Path.Combine(Path.GetTempPath(), "warnet-photos-" + Guid.NewGuid().ToString("N")));
    public FoodService Food { get; }
    public StockService Stock { get; }
    public QueueService Queue { get; }   // Alur 9
    public ConnectionService Connection { get; }   // Alur 10
    public InternetMonitor Internet { get; }
    public WriteLock WriteLock { get; }
    public MidtransClient MidtransClient { get; }   // Alur 11
    public SettingsService Settings { get; }
    public PairingService Pairing { get; }
    public QrisKeyService Qris { get; }
    public SetupService Setup { get; }
    public StartingDataService StartingData { get; }   // Alur 12
    public ReportService Reports { get; }
    public const string Pin = "123456";
    // Own clock that never moves: all 24 PCs stay online unless a test says otherwise.
    public HeartbeatMonitor Heartbeats { get; } = new(new FakeTimeProvider());

    // seed: false = a brand-new installation (no operators, no PIN): the Alur 11 setup wizard case.
    public TestDb(bool seed = true)
    {
        _conn.Open(); // the in-memory database lives as long as this connection is open
        _sp = new ServiceCollection().AddDbContextFactory<WarnetDbContext>(o => o.UseSqlite(_conn)).BuildServiceProvider();
        Factory = _sp.GetRequiredService<IDbContextFactory<WarnetDbContext>>();
        using (var db = Factory.CreateDbContext()) db.Database.Migrate();
        if (seed) DevSeed.AddDemoOperators(Factory);
        Operators = new OperatorService(Factory, Time);
        Shifts = new ShiftService(Factory, Time);
        var writeLock = new WriteLock();
        for (var pcId = 1; pcId <= 24; pcId++) Heartbeats.Beat(pcId);
        MidtransClient = new MidtransClient(new HttpClient(Midtrans), new MidtransOptions(FakeServerKey));
        Internet = new InternetMonitor(MidtransClient, Time);   // never started: online unless a test sets DevDown
        Settings = new SettingsService(Factory, Time, Photos.Folder);
        Sales = new SaleService(Factory, Time, MidtransClient, writeLock, Heartbeats, Internet, Settings);
        Dashboard = new DashboardService(Factory, Time, Heartbeats);
        Orders = new OrderService(Factory, Time);
        Members = new MemberService(Factory, Time);
        Food = new FoodService(Factory, Time, writeLock, Sales);
        Live = new PcLive(Time);
        Agents = new AgentService(Factory, Time, Sales, OpenPayments, writeLock, Members, Food, Live, Settings);
        Pairing = new PairingService(Factory, Time, writeLock, Heartbeats, Live, Agents);
        Qris = new QrisKeyService(Factory, Time, MidtransClient, new MidtransOptions(FakeServerKey));
        Setup = new SetupService(Factory, Time, MidtransClient, Qris);
        Queue = new QueueService(Factory, Time, writeLock, Heartbeats, Live, OpenPayments, Agents);
        Connection = new ConnectionService(Factory, Time, Heartbeats, Live);
        Ticker = new SessionTicker(Factory, Time, OpenPayments, writeLock, Orders, Queue, Connection, Settings);
        WriteLock = writeLock;
        OwnerPin = new OwnerPinService(Factory, Time);
        if (seed) OwnerPin.SetAsync(Pin).GetAwaiter().GetResult();
        Tx = new TransactionService(Factory, Time, OwnerPin, writeLock);
        ShiftClose = new ShiftCloseService(Factory, Time);
        Gate = new OwnerGate(Time);
        Dashboard = new DashboardService(Factory, Time, Heartbeats, Live, Queue, Connection);
        Control = new PcControlService(Factory, Time, writeLock, OwnerPin, Heartbeats, Live, Agents, Wake);
        Sales.Paid += p => Control.OnPaidAsync(p).GetAwaiter().GetResult();   // like AgentNotifier in the app
        Cash = new CashService(Factory, Time, OwnerPin, writeLock);
        Stock = new StockService(Factory, Time, writeLock, Gate, Photos);
        StartingData = new StartingDataService(Factory, Time, writeLock, Gate, Settings);
        Reports = new ReportService(Factory, Tx);
    }

    public WarnetDbContext Db() => Factory.CreateDbContext();

    public int IdOf(string username)
    {
        using var db = Db();
        return db.Operators.Single(o => o.Username == username).Id;
    }

    // Budi logged in with an open shift (Rp100.000 opening cash).
    public async Task<OperatorSession> BudiOnShiftAsync()
    {
        var session = new OperatorSession(Time);
        var op = (await Operators.LoginAsync("budi", "1234"))!;
        var shift = (await Shifts.OpenAsync(op.Id, 100_000, zeroConfirmed: false)).Shift!;
        session.SignIn(op, shift);
        return session;
    }

    // A member with some hours: (classId, minutes left, expires in).
    public int AddMember(string username, string password, params (int ClassId, int Minutes, TimeSpan ExpiresIn)[] batches)
    {
        using var db = Db();
        var now = Time.GetUtcNow().UtcDateTime;
        var member = new Member(username, SaleService.HashMemberPassword(password), now);
        db.Members.Add(member);
        db.SaveChanges();
        foreach (var (classId, minutes, expiresIn) in batches)
            db.HourBatches.Add(HourBatch.DevSeed(member.Id, classId, 10, minutes, now + expiresIn, now));
        db.SaveChanges();
        return member.Id;
    }

    // A product with stock (Alur 8).
    public int AddProduct(string name, long price, long cost, int stock, FnbCategory category = FnbCategory.Makanan)
    {
        using var db = Db();
        var p = new Product(name, category, price, cost, Product.DefaultLowLimit, Time.GetUtcNow().UtcDateTime);
        db.Products.Add(p);
        db.SaveChanges();
        if (stock > 0) db.StockMovements.Add(new StockMovement(p, stock, StockMoveType.StockIn, Time.GetUtcNow().UtcDateTime, null));
        db.SaveChanges();
        return p.Id;
    }

    public void Dispose()
    {
        if (Directory.Exists(Photos.Folder)) Directory.Delete(Photos.Folder, recursive: true);
        _sp.Dispose();
        _conn.Dispose();
    }
}

// Pretends to be Midtrans. Status answers can be set by the test.
public sealed class FakeMidtrans : HttpMessageHandler
{
    public string TransactionStatus { get; set; } = "pending";
    public bool BadSignature { get; set; }
    public string? QrActionsJson { get; set; } = """[{"name":"generate-qr-code","method":"GET","url":"https://api.sandbox.midtrans.com/v2/qris/test/qr-code"}]""";
    public bool Forbidden { get; set; }   // a Server Key without the needed permission (HTTP 403)
    // Optional: a whole status answer (orderId -> (HTTP, body)) and the cancel answer, like the real sandbox sends.
    public Func<string, (HttpStatusCode Http, string Body)>? Status { get; set; }
    public string CancelBody { get; set; } = """{"status_code":"200","status_message":"Success, transaction is canceled","transaction_status":"cancel"}""";
    public int StatusCalls { get; private set; }
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> _amounts = new();
    public HttpRequestMessage? AnsweredBy { get; set; }   // pretend another host answered (a redirect)

    // A realistic Midtrans QRIS sandbox status body with a correct signature.
    public static string RealisticStatus(string orderId, string statusCode, string transactionStatus, string gross = "8000.00", string key = TestDb.FakeServerKey)
    {
        var sig = Convert.ToHexStringLower(SHA512.HashData(Encoding.UTF8.GetBytes(orderId + statusCode + gross + key)));
        return $$"""{"status_code":"{{statusCode}}","status_message":"Success, transaction is found","transaction_id":"0d8f7f4a-1234-4c1e-9a57-3f0c2b9f1a11","order_id":"{{orderId}}","merchant_id":"G123456789","gross_amount":"{{gross}}","currency":"IDR","payment_type":"qris","transaction_time":"2026-12-21 10:00:05","transaction_status":"{{transactionStatus}}","fraud_status":"accept","acquirer":"gopay","expiry_time":"2026-12-21 10:10:05","signature_key":"{{sig}}"}""";
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        // Like the real handler: the response knows the request (the client checks which host answered).
        Task<HttpResponseMessage> Reply(HttpStatusCode http, string body) =>
            Task.FromResult(new HttpResponseMessage(http) { Content = new StringContent(body), RequestMessage = AnsweredBy ?? request });
        if (Forbidden) return Reply(HttpStatusCode.Forbidden, """{"status_code":"403","status_message":"forbidden"}""");
        string json;
        if (path.EndsWith("/charge"))
        {
            // Remember the amount of each order: the status answer reports it back, like Midtrans.
            var charge = System.Text.Json.Nodes.JsonNode.Parse(request.Content!.ReadAsStringAsync(ct).Result)!["transaction_details"]!;
            _amounts[(string)charge["order_id"]!] = (long)charge["gross_amount"]!;
            json = $$"""{"status_code":"201","qr_string":"00020101021226FAKEQR","transaction_status":"pending"{{(QrActionsJson is null ? "" : ",\"actions\":" + QrActionsJson)}}}""";
        }
        else if (path.Contains("KEYTEST"))   // Alur 11 key test: a known key gets "order not found"
            json = """{"status_code":"404","status_message":"Transaction doesn't exist."}""";
        else if (path.EndsWith("/status") && Status is not null)
        {
            StatusCalls++;
            var (http, body) = Status(path.Split('/')[2]);
            return Reply(http, body);
        }
        else if (path.EndsWith("/status"))
        {
            StatusCalls++;
            var orderId = path.Split('/')[2];
            const string code = "200";
            var gross = $"{_amounts.GetValueOrDefault(orderId, 79000)}.00";
            var sig = Convert.ToHexStringLower(SHA512.HashData(Encoding.UTF8.GetBytes(orderId + code + gross + TestDb.FakeServerKey)));
            if (BadSignature) sig = "bad";
            json = $$"""{"status_code":"{{code}}","order_id":"{{orderId}}","gross_amount":"{{gross}}","transaction_status":"{{TransactionStatus}}","signature_key":"{{sig}}"}""";
        }
        else json = CancelBody;

        return Reply(HttpStatusCode.OK, json);
    }
}

// Records Wake-on-LAN signals instead of sending UDP packets.
public sealed class RecordingWake : WakeOnLan
{
    public List<string> Sent { get; } = [];
    public override Task SendAsync(string mac)
    {
        Sent.Add(mac);
        return Task.CompletedTask;
    }
}
