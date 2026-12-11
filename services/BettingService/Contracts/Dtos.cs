namespace BettingService.Contracts;

public sealed record CreateBetRequest(int RaceId, int HorseId, decimal Amount);

public sealed record BetDto(
    Guid Id,
    Guid UserId,
    int RaceId,
    int HorseId,
    decimal Amount,
    string Status,
    DateTimeOffset CreatedAt);

public sealed record BetListDto(IReadOnlyList<BetDto> Items, int Page, int Size, int Total);

public sealed record RaceHorseInfo(int Id, string Name, int Number);

public sealed record RaceInfo(int Id, string Title, string Status, IReadOnlyList<RaceHorseInfo> Horses);

public sealed record HoldResponse(string HoldId, Guid BetId, string Status, decimal AvailableBalance);
