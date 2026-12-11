namespace PayoutService.Data;

public static class HoldStatus
{
    public const string Held = "HELD";
    public const string Released = "RELEASED";
    public const string Captured = "CAPTURED";
}

public static class TransactionType
{
    public const string TopUp = "TOPUP";
    public const string Hold = "HOLD";
    public const string Release = "RELEASE";
    public const string Payout = "PAYOUT";
    public const string Loss = "LOSS";
}

public sealed class Wallet
{
    public Guid UserId { get; set; }
    public decimal Balance { get; set; }
    public decimal HeldAmount { get; set; }
    public string Currency { get; set; } = "RUB";
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class Hold
{
    public Guid Id { get; set; }
    public Guid BetId { get; set; }
    public Guid UserId { get; set; }
    public decimal Amount { get; set; }
    public string Status { get; set; } = HoldStatus.Held;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class FinancialTransaction
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Type { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Reference { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class IdempotencyRecord
{
    public Guid Id { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Operation { get; set; } = string.Empty;
    public string ResponseJson { get; set; } = string.Empty;
    public int StatusCode { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
