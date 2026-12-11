namespace Shared.Events;

public sealed record BetPlacedPayload(
    Guid BetId,
    Guid UserId,
    int RaceId,
    int HorseId,
    decimal Amount);

public sealed record BetCancelledPayload(
    Guid BetId,
    Guid UserId,
    int RaceId,
    decimal Amount,
    string Reason);

public sealed record RaceFinishedPayload(
    int RaceId,
    int WinnerHorseId,
    DateTimeOffset FinishedAt);

public sealed record RaceCreatedPayload(
    int RaceId,
    string Title,
    DateTimeOffset StartTime);

public sealed record HorseOddsPayload(
    int HorseId,
    string HorseName,
    decimal StakeAmount,
    decimal Odds);

public sealed record PoolRecalculatedPayload(
    int RaceId,
    decimal TotalPool,
    IReadOnlyList<HorseOddsPayload> Odds);

public sealed record BetCalculatedPayload(
    Guid BetId,
    Guid UserId,
    int RaceId,
    string Outcome,
    decimal PayoutAmount,
    decimal Odds);

public sealed record PayoutProcessedPayload(
    string PayoutId,
    Guid BetId,
    Guid UserId,
    decimal Amount,
    string Status,
    DateTimeOffset ProcessedAt);
