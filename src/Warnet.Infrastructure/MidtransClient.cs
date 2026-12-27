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
            return code == "404" ? null : code == "401" || response.StatusCode == System.Net.HttpStatusCode.Unauthorized
                ? "Kunci ditolak Midtrans. Cek lagi (dan cek mode Uji coba / Asli)." : $"Midtrans menjawab kode {code}. Coba lagi.";
        }
        catch (HttpRequestException) { return "Internet mati. Kunci belum bisa dites."; }
        catch (TaskCanceledException) { return "Midtrans tidak menjawab. Coba lagi."; }
        catch (System.Text.Json.JsonException) { return "Jawaban Midtrans tidak dikenali. Coba lagi."; }
    }

    // Ask Midtrans for a QRIS code for this amount. Returns the text to draw as a QR image.
    public async Task<string> CreateQrisAsync(string orderId, long amount, CancellationToken ct = default)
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
        if (status != "201" || string.IsNullOrEmpty(qr))
            throw new InvalidOperationException($"Midtrans menolak QRIS: {(string?)json["status_message"]}");
        return qr;
    }

    // Ask Midtrans if the QRIS was paid.
    public async Task<PaymentStatus> GetStatusAsync(string orderId, CancellationToken ct = default)
    {
        using var request = NewRequest(HttpMethod.Get, $"/v2/{orderId}/status");
        var json = await SendAsync(request, ct);
        var status = MapStatus((string?)json["transaction_status"]);

        // Only trust "paid" when the signature matches (proves the answer is from Midtrans).
        if (status == PaymentStatus.Paid && !SignatureIsValid(json)) return PaymentStatus.Pending;
        return status;
    }

    public async Task CancelAsync(string orderId, CancellationToken ct = default)
    {
        using var request = NewRequest(HttpMethod.Post, $"/v2/{orderId}/cancel");
        await SendAsync(request, ct);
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

    // signature_key = SHA512(order_id + status_code + gross_amount + ServerKey)
    private bool SignatureIsValid(JsonNode json)
    {
        var raw = $"{json["order_id"]}{json["status_code"]}{json["gross_amount"]}{Options.ServerKey}";
        var expected = Convert.ToHexStringLower(SHA512.HashData(Encoding.UTF8.GetBytes(raw)));
        return string.Equals(expected, (string?)json["signature_key"], StringComparison.OrdinalIgnoreCase);
    }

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
        var text = await response.Content.ReadAsStringAsync(ct);
        return JsonNode.Parse(text) ?? throw new InvalidOperationException("Jawaban Midtrans kosong.");
    }
}
