namespace RaceService.Contracts;

public sealed record RaceDto(int Id, string Title, DateTimeOffset StartTime, string Status);

public sealed record RaceListDto(IReadOnlyList<RaceDto> Items, int Page, int Size, int Total);

public sealed record HorseDto(int Id, string Name, int Number);

public sealed record RaceDetailDto(
    int Id,
    string Title,
    DateTimeOffset StartTime,
    string Status,
    int? WinnerHorseId,
    IReadOnlyList<HorseDto> Horses);

public sealed record HorseInput(int Id, string Name, int Number);

public sealed record CreateRaceRequest(string Title, DateTimeOffset StartTime, IReadOnlyList<HorseInput> Horses);

public sealed record FinishRaceRequest(int WinnerHorseId);
