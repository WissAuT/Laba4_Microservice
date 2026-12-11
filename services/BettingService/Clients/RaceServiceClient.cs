using System.Net;
using System.Net.Http.Json;
using BettingService.Contracts;
using Shared.Errors;
using Shared.Json;

namespace BettingService.Clients;

public interface IRaceServiceClient
{
    Task<RaceInfo?> GetRaceAsync(int raceId, CancellationToken cancellationToken);
}

public sealed class RaceServiceClient : IRaceServiceClient
{
    private readonly HttpClient _http;

    public RaceServiceClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<RaceInfo?> GetRaceAsync(int raceId, CancellationToken cancellationToken)
    {
        try
        {
            var response = await _http.GetAsync($"/internal/v1/races/{raceId}", cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new DomainException(503, "RACE_SERVICE_UNAVAILABLE",
                    $"race-service вернул код {(int)response.StatusCode}.");
            }

            return await response.Content.ReadFromJsonAsync<RaceInfo>(JsonDefaults.Options, cancellationToken);
        }
        catch (DomainException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new DomainException(503, "RACE_SERVICE_UNAVAILABLE",
                "race-service недоступен. Повторите запрос позже.", ex);
        }
    }
}
