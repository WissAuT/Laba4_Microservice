using BettingService.Data;
using Microsoft.EntityFrameworkCore;

namespace BettingService.Data;

public interface IBetRepository
{
    Task<Bet?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken);
    Task<Bet?> FindByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken);
    Task<Bet?> FindByIdAsync(Guid id, CancellationToken cancellationToken);
    Task AddAsync(Bet bet, CancellationToken cancellationToken);
    Task SaveChangesAsync(CancellationToken cancellationToken);
    Task<(IReadOnlyList<Bet> Items, int Total)> ListAsync(
        Guid userId,
        string? status,
        int page,
        int size,
        CancellationToken cancellationToken);
}

public sealed class BetRepository : IBetRepository
{
    private readonly BettingDbContext _db;

    public BetRepository(BettingDbContext db)
    {
        _db = db;
    }

    public Task<Bet?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken)
        => _db.Bets.AsNoTracking().SingleOrDefaultAsync(x => x.IdempotencyKey == idempotencyKey, cancellationToken);

    public Task<Bet?> FindByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken)
        => _db.Bets.SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, cancellationToken);

    public Task<Bet?> FindByIdAsync(Guid id, CancellationToken cancellationToken)
        => _db.Bets.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task AddAsync(Bet bet, CancellationToken cancellationToken)
        => await _db.Bets.AddAsync(bet, cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken)
        => _db.SaveChangesAsync(cancellationToken);

    public async Task<(IReadOnlyList<Bet> Items, int Total)> ListAsync(
        Guid userId,
        string? status,
        int page,
        int size,
        CancellationToken cancellationToken)
    {
        var query = _db.Bets.AsNoTracking().Where(x => x.UserId == userId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(x => x.Status == status.ToUpperInvariant());
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(x => x.CreatedAt)
            .Skip((page - 1) * size)
            .Take(size)
            .ToListAsync(cancellationToken);

        return (items, total);
    }
}
