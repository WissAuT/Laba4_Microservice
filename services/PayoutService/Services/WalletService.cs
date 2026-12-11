using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PayoutService.Clients;
using PayoutService.Contracts;
using PayoutService.Data;
using Shared.Errors;
using Shared.Events;
using Shared.Json;
using Shared.Messaging;

namespace PayoutService.Services;

public sealed class WalletService
{
    // Финансовые операции над одним кошельком сериализуются внутри процесса:
    // HTTP-вызовы и события из разных очередей не должны менять баланс конкурентно.
    private static readonly SemaphoreSlim WalletGate = new(1, 1);

    private readonly PayoutDbContext _db;
    private readonly PaymentGatewayClient _paymentGateway;
    private readonly IEventBus _eventBus;
    private readonly ILogger<WalletService> _logger;

    public WalletService(
        PayoutDbContext db,
        PaymentGatewayClient paymentGateway,
        IEventBus eventBus,
        ILogger<WalletService> logger)
    {
        _db = db;
        _paymentGateway = paymentGateway;
        _eventBus = eventBus;
        _logger = logger;
    }

    public async Task<WalletDto> GetWalletAsync(Guid userId, CancellationToken cancellationToken)
    {
        var wallet = await GetOrCreateWalletAsync(userId, cancellationToken);
        return ToDto(wallet);
    }

    public Task<TopUpResponse> TopUpAsync(
        Guid userId,
        TopUpRequest request,
        string idempotencyKey,
        CancellationToken cancellationToken)
        => SerializedAsync(() => TopUpCoreAsync(userId, request, idempotencyKey, cancellationToken), cancellationToken);

    private async Task<TopUpResponse> TopUpCoreAsync(
        Guid userId,
        TopUpRequest request,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        var cached = await GetIdempotentAsync<TopUpResponse>(idempotencyKey, cancellationToken);
        if (cached is not null)
        {
            return cached;
        }

        if (request.Amount < 100m)
        {
            throw new DomainException(400, "INVALID_AMOUNT", "Минимальная сумма пополнения — 100.00.");
        }

        var wallet = await GetOrCreateWalletAsync(userId, cancellationToken);
        var paymentId = "pay_" + Guid.NewGuid().ToString("N")[..12];
        var payment = await _paymentGateway.PayAsync(
            paymentId, userId, request.Amount, request.Currency, request.PaymentMethod, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        wallet.Balance += request.Amount;
        wallet.UpdatedAt = now;
        _db.Transactions.Add(new FinancialTransaction
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Type = TransactionType.TopUp,
            Amount = request.Amount,
            Reference = payment.PaymentId,
            CreatedAt = now
        });

        var response = new TopUpResponse(payment.PaymentId, "SUCCEEDED", request.Amount, wallet.Balance);
        return await SaveWithIdempotencyAsync(idempotencyKey, "TOPUP", response, cancellationToken);
    }

    public Task<HoldResponse> HoldAsync(HoldRequest request, string idempotencyKey, CancellationToken cancellationToken)
        => SerializedAsync(() => HoldCoreAsync(request, idempotencyKey, cancellationToken), cancellationToken);

    private async Task<HoldResponse> HoldCoreAsync(HoldRequest request, string idempotencyKey, CancellationToken cancellationToken)
    {
        var cached = await GetIdempotentAsync<HoldResponse>(idempotencyKey, cancellationToken);
        if (cached is not null)
        {
            return cached;
        }

        if (request.Amount <= 0)
        {
            throw new DomainException(400, "INVALID_AMOUNT", "Сумма холдирования должна быть положительной.");
        }

        var wallet = await GetOrCreateWalletAsync(request.UserId, cancellationToken);

        var existing = await _db.Holds.SingleOrDefaultAsync(x => x.BetId == request.BetId, cancellationToken);
        if (existing is not null)
        {
            if (existing.Status == HoldStatus.Held)
            {
                return new HoldResponse(existing.Id.ToString(), existing.BetId, existing.Status, Available(wallet));
            }

            throw new DomainException(409, "HOLD_CONFLICT",
                $"Холд по ставке {request.BetId} уже находится в статусе {existing.Status}.");
        }

        if (Available(wallet) < request.Amount)
        {
            throw new DomainException(402, "INSUFFICIENT_FUNDS",
                $"Доступно {Available(wallet):0.00}, требуется {request.Amount:0.00}.");
        }

        var now = DateTimeOffset.UtcNow;
        var hold = new Hold
        {
            Id = Guid.NewGuid(),
            BetId = request.BetId,
            UserId = request.UserId,
            Amount = request.Amount,
            Status = HoldStatus.Held,
            CreatedAt = now,
            UpdatedAt = now
        };

        _db.Holds.Add(hold);
        wallet.HeldAmount += request.Amount;
        wallet.UpdatedAt = now;
        _db.Transactions.Add(new FinancialTransaction
        {
            Id = Guid.NewGuid(),
            UserId = request.UserId,
            Type = TransactionType.Hold,
            Amount = request.Amount,
            Reference = request.BetId.ToString(),
            CreatedAt = now
        });

        var response = new HoldResponse(hold.Id.ToString(), hold.BetId, HoldStatus.Held, Available(wallet));
        return await SaveWithIdempotencyAsync(idempotencyKey, "HOLD", response, cancellationToken);
    }

    public Task<ReleaseResponse> ReleaseAsync(ReleaseRequest request, string idempotencyKey, CancellationToken cancellationToken)
        => SerializedAsync(() => ReleaseCoreAsync(request, idempotencyKey, cancellationToken), cancellationToken);

    private async Task<ReleaseResponse> ReleaseCoreAsync(ReleaseRequest request, string idempotencyKey, CancellationToken cancellationToken)
    {
        var cached = await GetIdempotentAsync<ReleaseResponse>(idempotencyKey, cancellationToken);
        if (cached is not null)
        {
            return cached;
        }

        var hold = await _db.Holds.SingleOrDefaultAsync(x => x.BetId == request.BetId, cancellationToken);
        if (hold is null)
        {
            throw new DomainException(404, "HOLD_NOT_FOUND", $"Холд по ставке {request.BetId} не найден.");
        }

        var wallet = await GetOrCreateWalletAsync(hold.UserId, cancellationToken);

        if (hold.Status == HoldStatus.Released)
        {
            return new ReleaseResponse(hold.BetId, HoldStatus.Released, Available(wallet));
        }

        if (hold.Status != HoldStatus.Held)
        {
            throw new DomainException(409, "HOLD_NOT_RELEASABLE",
                $"Холд находится в статусе {hold.Status} и не может быть снят.");
        }

        var now = DateTimeOffset.UtcNow;
        hold.Status = HoldStatus.Released;
        hold.UpdatedAt = now;
        wallet.HeldAmount = Math.Max(0m, wallet.HeldAmount - hold.Amount);
        wallet.UpdatedAt = now;
        _db.Transactions.Add(new FinancialTransaction
        {
            Id = Guid.NewGuid(),
            UserId = hold.UserId,
            Type = TransactionType.Release,
            Amount = hold.Amount,
            Reference = hold.BetId.ToString(),
            CreatedAt = now
        });

        var response = new ReleaseResponse(hold.BetId, HoldStatus.Released, Available(wallet));
        return await SaveWithIdempotencyAsync(idempotencyKey, "RELEASE", response, cancellationToken);
    }

    public Task<PayoutResponse> CreditPayoutAsync(
        PayoutRequest request,
        string idempotencyKey,
        CancellationToken cancellationToken)
        => SerializedAsync(() => CreditPayoutCoreAsync(request, idempotencyKey, cancellationToken), cancellationToken);

    private async Task<PayoutResponse> CreditPayoutCoreAsync(
        PayoutRequest request,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        var cached = await GetIdempotentAsync<PayoutResponse>(idempotencyKey, cancellationToken);
        if (cached is not null)
        {
            return cached;
        }

        var hold = await _db.Holds.SingleOrDefaultAsync(x => x.BetId == request.BetId, cancellationToken);
        if (hold is null)
        {
            throw new DomainException(404, "HOLD_NOT_FOUND", $"Холд по ставке {request.BetId} не найден.");
        }

        var wallet = await GetOrCreateWalletAsync(request.UserId, cancellationToken);

        if (hold.Status == HoldStatus.Released)
        {
            throw new DomainException(409, "HOLD_RELEASED", "Холд уже снят, выплата невозможна.");
        }

        if (hold.Status == HoldStatus.Captured)
        {
            var existingPayout = await _db.Transactions
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Type == TransactionType.Payout && x.Reference == request.BetId.ToString(), cancellationToken);

            if (existingPayout is not null)
            {
                return new PayoutResponse(existingPayout.Id.ToString(), request.BetId, "ALREADY_CREDITED", wallet.Balance);
            }
        }

        var now = DateTimeOffset.UtcNow;
        hold.Status = HoldStatus.Captured;
        hold.UpdatedAt = now;
        wallet.HeldAmount = Math.Max(0m, wallet.HeldAmount - hold.Amount);
        // При расчёте выигрыша зарезервированная ставка списывается с баланса,
        // после чего начисляется выплата. Итог: -ставка + выплата.
        wallet.Balance = Math.Max(0m, wallet.Balance - hold.Amount) + request.Amount;
        wallet.UpdatedAt = now;

        var payoutId = "pyt_" + Guid.NewGuid().ToString("N")[..12];
        _db.Transactions.Add(new FinancialTransaction
        {
            Id = Guid.NewGuid(),
            UserId = request.UserId,
            Type = TransactionType.Payout,
            Amount = request.Amount,
            Reference = request.BetId.ToString(),
            CreatedAt = now
        });

        var response = new PayoutResponse(payoutId, request.BetId, "CREDITED", wallet.Balance);
        var saved = await SaveWithIdempotencyAsync(idempotencyKey, "PAYOUT", response, cancellationToken);
        await PublishPayoutProcessedAsync(payoutId, request, now, cancellationToken);
        return saved;
    }

    public Task SettleLossAsync(Guid betId, Guid userId, CancellationToken cancellationToken)
        => SerializedAsync(() => SettleLossCoreAsync(betId, userId, cancellationToken), cancellationToken);

    private async Task SettleLossCoreAsync(Guid betId, Guid userId, CancellationToken cancellationToken)
    {
        var alreadySettled = await _db.Transactions
            .AnyAsync(x => x.Type == TransactionType.Loss && x.Reference == betId.ToString(), cancellationToken);
        if (alreadySettled)
        {
            return;
        }

        var hold = await _db.Holds.SingleOrDefaultAsync(x => x.BetId == betId, cancellationToken);
        if (hold is null || hold.Status != HoldStatus.Held)
        {
            return;
        }

        var wallet = await GetOrCreateWalletAsync(userId, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        hold.Status = HoldStatus.Captured;
        hold.UpdatedAt = now;
        wallet.HeldAmount = Math.Max(0m, wallet.HeldAmount - hold.Amount);
        wallet.Balance = Math.Max(0m, wallet.Balance - hold.Amount);
        wallet.UpdatedAt = now;

        _db.Transactions.Add(new FinancialTransaction
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Type = TransactionType.Loss,
            Amount = hold.Amount,
            Reference = betId.ToString(),
            CreatedAt = now
        });

        await _db.SaveChangesAsync(cancellationToken);
    }

    private static async Task<T> SerializedAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await WalletGate.WaitAsync(cancellationToken);
        try
        {
            return await action();
        }
        finally
        {
            WalletGate.Release();
        }
    }

    private static async Task SerializedAsync(Func<Task> action, CancellationToken cancellationToken)
    {
        await WalletGate.WaitAsync(cancellationToken);
        try
        {
            await action();
        }
        finally
        {
            WalletGate.Release();
        }
    }

    private async Task<Wallet> GetOrCreateWalletAsync(Guid userId, CancellationToken cancellationToken)
    {
        var wallet = await _db.Wallets.SingleOrDefaultAsync(x => x.UserId == userId, cancellationToken);
        if (wallet is not null)
        {
            return wallet;
        }

        wallet = new Wallet
        {
            UserId = userId,
            Balance = 0m,
            HeldAmount = 0m,
            Currency = "RUB",
            UpdatedAt = DateTimeOffset.UtcNow
        };
        _db.Wallets.Add(wallet);
        await _db.SaveChangesAsync(cancellationToken);
        return wallet;
    }

    private async Task<T?> GetIdempotentAsync<T>(string key, CancellationToken cancellationToken)
    {
        var record = await _db.IdempotencyRecords
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Key == key, cancellationToken);

        return record is null ? default : JsonSerializer.Deserialize<T>(record.ResponseJson, JsonDefaults.Options);
    }

    private async Task<T> SaveWithIdempotencyAsync<T>(
        string key,
        string operation,
        T response,
        CancellationToken cancellationToken)
    {
        _db.IdempotencyRecords.Add(new IdempotencyRecord
        {
            Id = Guid.NewGuid(),
            Key = key,
            Operation = operation,
            ResponseJson = JsonSerializer.Serialize(response, JsonDefaults.Options),
            StatusCode = 200,
            CreatedAt = DateTimeOffset.UtcNow
        });

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            return response;
        }
        catch (DbUpdateException)
        {
            // Параллельный повтор с тем же ключом: возвращаем сохранённый ранее ответ.
            _db.ChangeTracker.Clear();
            var existing = await GetIdempotentAsync<T>(key, cancellationToken);
            if (existing is not null)
            {
                return existing;
            }

            throw;
        }
    }

    private async Task PublishPayoutProcessedAsync(
        string payoutId,
        PayoutRequest request,
        DateTimeOffset processedAt,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = new PayoutProcessedPayload(
                payoutId, request.BetId, request.UserId, request.Amount, "CREDITED", processedAt);
            var envelope = EventEnvelope<PayoutProcessedPayload>.Create(EventTopology.PayoutProcessed, payload);
            await _eventBus.PublishAsync(EventTopology.PayoutExchange, EventTopology.PayoutProcessed, envelope, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Не удалось опубликовать PayoutProcessed для ставки {BetId}", request.BetId);
        }
    }

    private static decimal Available(Wallet wallet) => wallet.Balance - wallet.HeldAmount;

    private static WalletDto ToDto(Wallet wallet) => new(
        wallet.UserId,
        wallet.Balance,
        wallet.HeldAmount,
        Available(wallet),
        wallet.Currency,
        wallet.UpdatedAt);
}
