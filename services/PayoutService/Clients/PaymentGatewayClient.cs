using System.Net;
using System.Net.Http.Json;
using PayoutService.Contracts;
using Shared.Errors;
using Shared.Json;

namespace PayoutService.Clients;

/// <summary>
/// Клиент внешнего платёжного шлюза. В лабораторной вместо реального провайдера
/// используется mocks/PaymentGatewayMock.
/// </summary>
public sealed class PaymentGatewayClient
{
    private readonly HttpClient _http;

    public PaymentGatewayClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<PaymentResult> PayAsync(
        string paymentId,
        Guid userId,
        decimal amount,
        string currency,
        string paymentMethod,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await _http.PostAsJsonAsync("/payments", new
            {
                paymentId,
                userId,
                amount,
                currency,
                paymentMethod
            }, JsonDefaults.Options, cancellationToken);

            if (response.StatusCode == HttpStatusCode.PaymentRequired)
            {
                throw new DomainException(402, "PAYMENT_DECLINED",
                    "Платёжный шлюз отклонил операцию.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new DomainException(502, "PAYMENT_GATEWAY_ERROR",
                    $"Платёжный шлюз вернул код {(int)response.StatusCode}.");
            }

            var result = await response.Content.ReadFromJsonAsync<PaymentResult>(JsonDefaults.Options, cancellationToken);
            if (result is null || !string.Equals(result.Status, "SUCCEEDED", StringComparison.OrdinalIgnoreCase))
            {
                throw new DomainException(502, "PAYMENT_FAILED", "Платёж не был подтверждён шлюзом.");
            }

            return result;
        }
        catch (DomainException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new DomainException(502, "PAYMENT_GATEWAY_UNAVAILABLE",
                "Платёжный шлюз недоступен. Повторите попытку позже.", ex);
        }
    }
}
