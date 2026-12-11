using System.Net;
using System.Net.Http.Json;
using BettingService.Contracts;
using Shared.Errors;
using Shared.Json;

namespace BettingService.Clients;

public interface IPayoutServiceClient
{
    Task<HoldResponse> HoldAsync(Guid betId, Guid userId, decimal amount, string idempotencyKey, CancellationToken cancellationToken);
    Task ReleaseAsync(Guid betId, string idempotencyKey, CancellationToken cancellationToken);
}

public sealed class PayoutServiceClient : IPayoutServiceClient
{
    private readonly HttpClient _http;

    public PayoutServiceClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<HoldResponse> HoldAsync(
        Guid betId,
        Guid userId,
        decimal amount,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/internal/v1/wallets/hold")
            {
                Content = JsonContent.Create(new { betId, userId, amount }, options: JsonDefaults.Options)
            };
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);

            var response = await _http.SendAsync(request, cancellationToken);

            if (response.StatusCode == HttpStatusCode.PaymentRequired)
            {
                throw new DomainException(402, "INSUFFICIENT_FUNDS",
                    "На кошельке недостаточно средств для холдирования ставки.");
            }

            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                throw new DomainException(409, "HOLD_CONFLICT",
                    "Не удалось создать холд: конфликт состояния.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new DomainException(503, "PAYOUT_SERVICE_UNAVAILABLE",
                    $"payout-service вернул код {(int)response.StatusCode}.");
            }

            return await response.Content.ReadFromJsonAsync<HoldResponse>(JsonDefaults.Options, cancellationToken)
                   ?? throw new DomainException(503, "PAYOUT_SERVICE_UNAVAILABLE", "payout-service вернул пустой ответ.");
        }
        catch (DomainException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new DomainException(503, "PAYOUT_SERVICE_UNAVAILABLE",
                "payout-service недоступен. Повторите запрос позже.", ex);
        }
    }

    public async Task ReleaseAsync(Guid betId, string idempotencyKey, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/internal/v1/wallets/release")
            {
                Content = JsonContent.Create(new { betId, reason = "SAGA_COMPENSATION" }, options: JsonDefaults.Options)
            };
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);

            var response = await _http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new DomainException(503, "COMPENSATION_FAILED",
                    $"Не удалось снять холд: payout-service вернул код {(int)response.StatusCode}.");
            }
        }
        catch (DomainException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new DomainException(503, "COMPENSATION_FAILED",
                "payout-service недоступен, компенсирующее действие не выполнено.", ex);
        }
    }
}
