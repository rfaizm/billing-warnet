using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Warnet.Core;

namespace Warnet.Infrastructure;

// Midtrans settings. Keys come ONLY from configuration (dotnet user-secrets), never from a file in git.
public sealed record MidtransOptions(string? ServerKey, bool IsProduction = false, int QrisExpiryMinutes = 10)
{
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ServerKey);
    public string BaseUrl => IsProduction ? "https://api.midtrans.com" : "https://api.sandbox.midtrans.com";

    // Never print the key (logs, exceptions, debugger).
    public override string ToString() => $"MidtransOptions {{ Configured = {IsConfigured}, IsProduction = {IsProduction} }}";
}

// A QRIS from Midtrans: the text to draw, and (when Midtrans sends it) the link to its QR picture.
// The picture link is what the Midtrans sandbox QRIS simulator needs (test mode only, see SaleService).
public sealed record QrisCharge(string QrString, string? ImageUrl);

// What Midtrans answered to "is it paid?" (never the key or the signature value).
// Error null = a trustworthy answer. Paid only with a valid signature.
public sealed record MidtransCheck(PaymentStatus Status, int Http, string? StatusCode, string? TransactionStatus, string? Error)
{
    public bool Trusted => Error is null;
}

// Talks to the Midtrans Core API for dynamic QRIS (TRD §11).
public sealed class MidtransClient(HttpClient http, MidtransOptions options)
{
    // Alur 11: the key can be set in Pengaturan → QRIS while the app runs (stored DPAPI-protected, never in a file).
    public MidtransOptions Options { get; private set; } = options;
    public void Use(MidtransOptions newOptions) => Options = newOptions;
    public bool IsConfigured => Options.IsConfigured;
    public string BaseUrl => Options.BaseUrl;

    // "Tes & simpan": asks the status of an order id that cannot exist (no payment is made).
    // A valid key gets "404 not found", a wrong key "401". null = OK; otherwise the reason (never the key).
    public async Task<string?> TestKeyAsync(string serverKey, bool production, CancellationToken ct = default)
    {
        var test = new MidtransOptions(serverKey, production);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{test.BaseUrl}/v2/C3NET-KEYTEST-{Guid.NewGuid():N}/status");
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(serverKey + ":")));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        try
        {
            using var response = await http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            var code = (string?)JsonNode.Parse(body)?["status_code"];
            if (code == "403" || response.StatusCode == System.Net.HttpStatusCode.Forbidden) return NoPermissionText;
            return code == "404" ? null : code == "401" || response.StatusCode == System.Net.HttpStatusCode.Unauthorized
                ? "Kunci ditolak Midtrans. Cek lagi (dan cek mode Uji coba / Asli)." : $"Midtrans menjawab kode {code}. Coba lagi.";
        }
        catch (HttpRequestException) { return "Internet mati. Kunci belum bisa dites."; }
        catch (TaskCanceledException) { return "Midtrans tidak menjawab. Coba lagi."; }
        catch (System.Text.Json.JsonException) { return "Jawaban Midtrans tidak dikenali. Coba lagi."; }
    }

    // Newer Midtrans Server Keys have permissions (dashboard → Settings → Access Keys). The app needs the Core API
    // transaction calls: create (charge), read the status, cancel. A key without one of them gets HTTP 403.
    public const string NoPermissionText =
        "Kunci ini tidak punya izin untuk transaksi QRIS (buat, cek status, batalkan). Di dashboard Midtrans → Settings → Access Keys, beri izinnya atau pakai kunci lain.";

    // Ask Midtrans for a QRIS code for this amount: the text to draw as a QR image + the picture link (if any).
    public async Task<QrisCharge> CreateQrisAsync(string orderId, long amount, CancellationToken ct = default)
    {
        var body = new
        {
            payment_type = "qris",
            transaction_details = new { order_id = orderId, gross_amount = amount },
            custom_expiry = new { expiry_duration = Options.QrisExpiryMinutes, unit = "minute" }
        };
        using var request = NewRequest(HttpMethod.Post, "/v2/charge");
        request.Content = JsonContent.Create(body);
        var json = await SendAsync(request, ct);

        var status = (string?)json["status_code"];
        var qr = (string?)json["qr_string"];
        if (status == "403") throw new InvalidOperationException(NoPermissionText);
        if (status != "201" || string.IsNullOrEmpty(qr))
            throw new InvalidOperationException($"Midtrans menolak QRIS: {(string?)json["status_message"]}");
        return new QrisCharge(qr, QrImageUrl(json));
    }

    // The "generate-qr-code-v2" action (newer), else "generate-qr-code". Only https links on midtrans.com.
    public static string? QrImageUrl(JsonNode json)
    {
        if (json["actions"] is not JsonArray actions) return null;
        foreach (var name in new[] { "generate-qr-code-v2", "generate-qr-code" })
        {
            var url = actions.OfType<JsonObject>().FirstOrDefault(a => (string?)a["name"] == name)?["url"]?.ToString();
            if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
                && (u.Host == "midtrans.com" || u.Host.EndsWith(".midtrans.com", StringComparison.OrdinalIgnoreCase)))
                return u.ToString();
        }
        return null;
    }

    // Ask Midtrans if the QRIS was paid.
    public async Task<PaymentStatus> GetStatusAsync(string orderId, long expectedAmount, CancellationToken ct = default) =>
        (await CheckAsync(orderId, expectedAmount, ct)).Status;

    // The full answer. Network down: HttpRequestException (nothing may change). Any doubt -> Pending + Error (never silent).
    // Trust (we never take webhooks, we ask Midtrans ourselves): HTTPS with normal certificate checks to the exact host of
    // the mode, authenticated with our Server Key, and the answer must be about OUR order: same order id, same amount,
    // IDR, QRIS. signature_key is not used: since 28 Oct 2026 Midtrans signs with a separate "Signature Secret Key"
    // (docs.midtrans.com/docs/access-keys) and the official libraries also trust the status they fetch themselves.
    public async Task<MidtransCheck> CheckAsync(string orderId, long expectedAmount, CancellationToken ct = default)
    {
        using var request = NewRequest(HttpMethod.Get, $"/v2/{orderId}/status");
        using var response = await http.SendAsync(request, ct);
        var code = (int)response.StatusCode;
        // A redirect to anywhere else is never trusted.
        var answeredBy = response.RequestMessage?.RequestUri;
        if (answeredBy is null || answeredBy.Scheme != Uri.UriSchemeHttps || answeredBy.Host != new Uri(Options.BaseUrl).Host)
            return new MidtransCheck(PaymentStatus.Pending, code, null, null, $"Jawaban bukan dari {new Uri(Options.BaseUrl).Host}.");
        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
            return new MidtransCheck(PaymentStatus.Pending, code, "403", null, NoPermissionText);
        JsonNode? json;
        try { json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)); }
        catch (System.Text.Json.JsonException) { json = null; }
        if (json is null) return new MidtransCheck(PaymentStatus.Pending, code, null, null, $"Jawaban Midtrans tidak dikenali (HTTP {code}).");
        var statusCode = (string?)json["status_code"];
        var tx = (string?)json["transaction_status"];
        string? error = statusCode switch
        {
            "401" => "Kunci ditolak Midtrans (401).",
            "403" => NoPermissionText,
            "404" => "Midtrans belum kenal transaksi ini (404).",
            _ when code >= 500 || (statusCode?.StartsWith("5") ?? false) => $"Midtrans sedang bermasalah ({statusCode ?? code.ToString()}).",
            _ => null,
        };
        if (error is not null) return new MidtransCheck(PaymentStatus.Pending, code, statusCode, tx, error);
        var status = MapStatus(tx);
        if (AnswerMismatch(json, orderId, expectedAmount) is { } mismatch)
            return new MidtransCheck(PaymentStatus.Pending, code, statusCode, tx, mismatch);
        return new MidtransCheck(status, code, statusCode, tx, null);
    }

    // The answer is about another order / amount / currency / payment type: never trusted (shown on screen).
    public static string? AnswerMismatch(JsonNode json, string orderId, long expectedAmount)
    {
        if ((string?)json["order_id"] != orderId) return "Jawaban Midtrans untuk order lain.";
        var gross = json["gross_amount"]?.ToString();
        if (!decimal.TryParse(gross, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var amount) || amount != expectedAmount)
            return $"Jumlah di Midtrans ({gross}) beda dengan di kasir ({expectedAmount}).";
        if (json["currency"] is { } cur && (string?)cur != "IDR") return "Mata uang di Midtrans bukan IDR.";
        if (json["payment_type"] is { } pt && (string?)pt != "qris") return "Jenis pembayaran di Midtrans bukan QRIS.";
        if (json["fraud_status"] is { } fs && (string?)fs is not ("accept" or null)) return $"Midtrans menandai transaksi ini ({(string?)fs}).";
        return null;
    }

    // true = cancelled at Midtrans (or it is already cancelled / expired there). false = refused, e.g. already paid.
    public async Task<bool> CancelAsync(string orderId, CancellationToken ct = default)
    {
        using var request = NewRequest(HttpMethod.Post, $"/v2/{orderId}/cancel");
        var json = await SendAsync(request, ct);
        var tx = (string?)json["transaction_status"];
        return (string?)json["status_code"] == "200" || tx is "cancel" or "expire";
    }

    // Midtrans status -> our status. Unknown / not found yet -> still Pending.
    public static PaymentStatus MapStatus(string? transactionStatus) => transactionStatus switch
    {
        "settlement" or "capture" => PaymentStatus.Paid,
        "expire" => PaymentStatus.Expired,
        "cancel" => PaymentStatus.Cancelled,
        "deny" or "failure" => PaymentStatus.Failed,
        _ => PaymentStatus.Pending
    };

    private HttpRequestMessage NewRequest(HttpMethod method, string path)
    {
        if (!IsConfigured) throw new InvalidOperationException("QRIS belum diatur (Midtrans ServerKey kosong).");
        var request = new HttpRequestMessage(method, Options.BaseUrl + path);
        var auth = Convert.ToBase64String(Encoding.UTF8.GetBytes(Options.ServerKey + ":"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", auth);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return request;
    }

    private async Task<JsonNode> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden) throw new InvalidOperationException(NoPermissionText);
        var text = await response.Content.ReadAsStringAsync(ct);
        return JsonNode.Parse(text) ?? throw new InvalidOperationException("Jawaban Midtrans kosong.");
    }
}
