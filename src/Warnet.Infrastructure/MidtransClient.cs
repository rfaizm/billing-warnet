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
}

// Talks to the Midtrans Core API for dynamic QRIS (TRD §11).
public sealed class MidtransClient(HttpClient http, MidtransOptions options)
{
    public bool IsConfigured => options.IsConfigured;

    // Ask Midtrans for a QRIS code for this amount. Returns the text to draw as a QR image.
    public async Task<string> CreateQrisAsync(string orderId, long amount, CancellationToken ct = default)
    {
        var body = new
        {
            payment_type = "qris",
            transaction_details = new { order_id = orderId, gross_amount = amount },
            custom_expiry = new { expiry_duration = options.QrisExpiryMinutes, unit = "minute" }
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
        var raw = $"{json["order_id"]}{json["status_code"]}{json["gross_amount"]}{options.ServerKey}";
        var expected = Convert.ToHexStringLower(SHA512.HashData(Encoding.UTF8.GetBytes(raw)));
        return string.Equals(expected, (string?)json["signature_key"], StringComparison.OrdinalIgnoreCase);
    }

    private HttpRequestMessage NewRequest(HttpMethod method, string path)
    {
        if (!IsConfigured) throw new InvalidOperationException("QRIS belum diatur (Midtrans ServerKey kosong).");
        var request = new HttpRequestMessage(method, options.BaseUrl + path);
        var auth = Convert.ToBase64String(Encoding.UTF8.GetBytes(options.ServerKey + ":"));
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
