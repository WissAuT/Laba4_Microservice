namespace RaceService.Data;

public static class RaceStatus
{
    public const string Scheduled = "SCHEDULED";
    public const string BettingOpen = "BETTING_OPEN";
    public const string InProgress = "IN_PROGRESS";
    public const string Finished = "FINISHED";
    public const string Cancelled = "CANCELLED";

    public static readonly string[] All =
    [
        Scheduled, BettingOpen, InProgress, Finished, Cancelled
    ];
}

public sealed class Race
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTimeOffset StartTime { get; set; }
    public string Status { get; set; } = RaceStatus.Scheduled;
    public int? WinnerHorseId { get; set; }
    public string? IdempotencyKey { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public ICollection<Horse> Horses { get; set; } = new List<Horse>();
}

public sealed class Horse
{
    public int Id { get; set; }
    public int RaceId { get; set; }
    public Race Race { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public int Number { get; set; }
}
