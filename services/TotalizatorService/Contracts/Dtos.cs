namespace TotalizatorService.Contracts;

public sealed record HorseOddsDto(int HorseId, string HorseName, decimal StakeAmount, decimal Odds);

public sealed record RacePoolDto(
    int RaceId,
    decimal TotalPool,
    string Status,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<HorseOddsDto> Odds);

public sealed record RaceResultSubmission(int RaceId, int WinnerHorseId, DateTimeOffset FinishedAt);

public sealed record CalculationAccepted(int RaceId, string Status, DateTimeOffset AcceptedAt);

public sealed record RaceHorseInfo(int Id, string Name, int Number);

public sealed record RaceInfo(
    int Id,
    string Title,
    string Status,
    int? WinnerHorseId,
    IReadOnlyList<RaceHorseInfo> Horses);
