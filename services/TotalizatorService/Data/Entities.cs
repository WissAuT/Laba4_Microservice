namespace TotalizatorService.Data;

public static class PoolStatus
{
    public const string Open = "OPEN";
    public const string Settled = "SETTLED";
    public const string Cancelled = "CANCELLED";
}

public sealed class BetPool
{
    public int RaceId { get; set; }
    public decimal TotalPool { get; set; }
    public string Status { get; set; } = PoolStatus.Open;
    public DateTimeOffset UpdatedAt { get; set; }
    public ICollection<PoolEntry> Entries { get; set; } = new List<PoolEntry>();
}

public sealed class PoolEntry
{
    public Guid Id { get; set; }
    public Guid BetId { get; set; }
    public Guid UserId { get; set; }
    public int RaceId { get; set; }
    public int HorseId { get; set; }
    public decimal Amount { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class CalculatedOutcome
{
    public Guid Id { get; set; }
    public Guid BetId { get; set; }
    public Guid UserId { get; set; }
    public int RaceId { get; set; }
    public int HorseId { get; set; }
    public string Outcome { get; set; } = string.Empty;
    public decimal PayoutAmount { get; set; }
    public decimal Odds { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class ProcessedEvent
{
    public Guid EventId { get; set; }
    public DateTimeOffset ProcessedAt { get; set; }
}
