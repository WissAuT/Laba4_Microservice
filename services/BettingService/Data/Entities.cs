namespace BettingService.Data;

public static class BetStatus
{
    public const string Accepted = "ACCEPTED";
    public const string Won = "WON";
    public const string Lost = "LOST";
    public const string Cancelled = "CANCELLED";

    public static readonly string[] All = [Accepted, Won, Lost, Cancelled];
}

public sealed class Bet
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public int RaceId { get; set; }
    public int HorseId { get; set; }
    public decimal Amount { get; set; }
    public string Status { get; set; } = BetStatus.Accepted;
    public string IdempotencyKey { get; set; } = string.Empty;
    public string? HoldId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
