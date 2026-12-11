namespace PayoutService.Contracts;

public sealed record WalletDto(
    Guid UserId,
    decimal Balance,
    decimal HeldAmount,
    decimal AvailableBalance,
    string Currency,
    DateTimeOffset UpdatedAt);

public sealed record TopUpRequest(decimal Amount, string Currency, string PaymentMethod);

public sealed record TopUpResponse(string PaymentId, string Status, decimal Amount, decimal Balance);

public sealed record HoldRequest(Guid BetId, Guid UserId, decimal Amount);

public sealed record HoldResponse(string HoldId, Guid BetId, string Status, decimal AvailableBalance);

public sealed record ReleaseRequest(Guid BetId, string Reason);

public sealed record ReleaseResponse(Guid BetId, string Status, decimal AvailableBalance);

public sealed record PayoutRequest(Guid BetId, Guid UserId, decimal Amount);

public sealed record PayoutResponse(string PayoutId, Guid BetId, string Status, decimal Balance);

public sealed record PaymentResult(string PaymentId, string Status, decimal Amount);
