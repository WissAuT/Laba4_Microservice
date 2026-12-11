using BettingService.Clients;
using BettingService.Contracts;
using BettingService.Data;
using BettingService.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Shared.Errors;
using Shared.Events;
using Shared.Messaging;

namespace BettingService.Tests;

public sealed class BetServiceTests
{
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static readonly RaceInfo OpenRace = new(
        101,
        "Приз Большого Всесоюзного дерби",
        "BETTING_OPEN",
        new[] { new RaceHorseInfo(7, "Молния", 3), new RaceHorseInfo(12, "Ветер", 5) });

    [Fact]
    public async Task PlaceBet_HappyPath_SavesBetAndPublishesEvent()
    {
        var repository = new Mock<IBetRepository>();
        repository.Setup(x => x.FindByIdempotencyKeyAsync("key-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Bet?)null);
        repository.Setup(x => x.AddAsync(It.IsAny<Bet>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        repository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var raceClient = new Mock<IRaceServiceClient>();
        raceClient.Setup(x => x.GetRaceAsync(101, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OpenRace);

        var payoutClient = new Mock<IPayoutServiceClient>();
        payoutClient.Setup(x => x.HoldAsync(It.IsAny<Guid>(), UserId, 100m, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid betId, Guid userId, decimal amount, string key, CancellationToken ct) =>
                new HoldResponse("hld-1", betId, "HELD", 9900m));

        var eventBus = new RecordingEventBus();
        var service = CreateService(repository, raceClient, payoutClient, eventBus);

        var bet = await service.PlaceBetAsync(
            UserId, new CreateBetRequest(101, 7, 100m), "key-1", null, CancellationToken.None);

        Assert.Equal(BetStatus.Accepted, bet.Status);
        Assert.Equal("hld-1", bet.HoldId);
        Assert.Equal(100m, bet.Amount);
        Assert.Single(eventBus.Published);
        repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PlaceBet_InsufficientFunds_Throws402AndDoesNotSave()
    {
        var repository = new Mock<IBetRepository>();
        repository.Setup(x => x.FindByIdempotencyKeyAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Bet?)null);

        var raceClient = new Mock<IRaceServiceClient>();
        raceClient.Setup(x => x.GetRaceAsync(101, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OpenRace);

        var payoutClient = new Mock<IPayoutServiceClient>();
        payoutClient.Setup(x => x.HoldAsync(It.IsAny<Guid>(), UserId, 100m, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DomainException(402, "INSUFFICIENT_FUNDS", "Недостаточно средств"));

        var service = CreateService(repository, raceClient, payoutClient);

        var exception = await Assert.ThrowsAsync<DomainException>(() => service.PlaceBetAsync(
            UserId, new CreateBetRequest(101, 7, 100m), "key-2", null, CancellationToken.None));

        Assert.Equal(402, exception.StatusCode);
        repository.Verify(x => x.AddAsync(It.IsAny<Bet>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task PlaceBet_SaveFails_ReleasesHoldAndThrows500()
    {
        var repository = new Mock<IBetRepository>();
        repository.Setup(x => x.FindByIdempotencyKeyAsync("key-3", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Bet?)null);
        repository.Setup(x => x.AddAsync(It.IsAny<Bet>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        repository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("betting_db недоступна"));

        var raceClient = new Mock<IRaceServiceClient>();
        raceClient.Setup(x => x.GetRaceAsync(101, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OpenRace);

        var payoutClient = new Mock<IPayoutServiceClient>();
        payoutClient.Setup(x => x.HoldAsync(It.IsAny<Guid>(), UserId, 100m, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid betId, Guid userId, decimal amount, string key, CancellationToken ct) =>
                new HoldResponse("hld-3", betId, "HELD", 9900m));
        payoutClient.Setup(x => x.ReleaseAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var service = CreateService(repository, raceClient, payoutClient);

        var exception = await Assert.ThrowsAsync<DomainException>(() => service.PlaceBetAsync(
            UserId, new CreateBetRequest(101, 7, 100m), "key-3", null, CancellationToken.None));

        Assert.Equal(500, exception.StatusCode);
        Assert.Equal("BET_SAVE_FAILED", exception.Code);
        payoutClient.Verify(x => x.ReleaseAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PlaceBet_SimulatedFailureAfterHold_ReleasesHold()
    {
        var repository = new Mock<IBetRepository>();
        repository.Setup(x => x.FindByIdempotencyKeyAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Bet?)null);

        var raceClient = new Mock<IRaceServiceClient>();
        raceClient.Setup(x => x.GetRaceAsync(101, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OpenRace);

        var payoutClient = new Mock<IPayoutServiceClient>();
        payoutClient.Setup(x => x.HoldAsync(It.IsAny<Guid>(), UserId, 100m, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid betId, Guid userId, decimal amount, string key, CancellationToken ct) =>
                new HoldResponse("hld-4", betId, "HELD", 9900m));
        payoutClient.Setup(x => x.ReleaseAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var service = CreateService(repository, raceClient, payoutClient);

        var exception = await Assert.ThrowsAsync<DomainException>(() => service.PlaceBetAsync(
            UserId, new CreateBetRequest(101, 7, 100m), "key-4", "after-hold", CancellationToken.None));

        Assert.Equal("SIMULATED_FAILURE", exception.Code);
        payoutClient.Verify(x => x.ReleaseAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        repository.Verify(x => x.AddAsync(It.IsAny<Bet>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task PlaceBet_RepeatedIdempotencyKey_ReturnsExistingBet()
    {
        var existing = new Bet
        {
            Id = Guid.NewGuid(),
            UserId = UserId,
            RaceId = 101,
            HorseId = 7,
            Amount = 100m,
            Status = BetStatus.Accepted,
            IdempotencyKey = "key-5",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        var repository = new Mock<IBetRepository>();
        repository.Setup(x => x.FindByIdempotencyKeyAsync("key-5", It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);

        var raceClient = new Mock<IRaceServiceClient>();
        var payoutClient = new Mock<IPayoutServiceClient>();
        var service = CreateService(repository, raceClient, payoutClient);

        var bet = await service.PlaceBetAsync(
            UserId, new CreateBetRequest(101, 7, 100m), "key-5", null, CancellationToken.None);

        Assert.Same(existing, bet);
        raceClient.Verify(x => x.GetRaceAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        payoutClient.Verify(x => x.HoldAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static BetService CreateService(
        Mock<IBetRepository> repository,
        Mock<IRaceServiceClient> raceClient,
        Mock<IPayoutServiceClient> payoutClient,
        RecordingEventBus? eventBus = null)
        => new(
            repository.Object,
            raceClient.Object,
            payoutClient.Object,
            eventBus ?? new RecordingEventBus(),
            NullLogger<BetService>.Instance);

    private sealed class RecordingEventBus : IEventBus
    {
        public List<object> Published { get; } = new();

        public Task PublishAsync<T>(string exchange, string routingKey, EventEnvelope<T> envelope, CancellationToken cancellationToken = default)
        {
            Published.Add(envelope);
            return Task.CompletedTask;
        }

        public Task SubscribeAsync<T>(
            string exchange,
            string routingKey,
            string queue,
            Func<EventEnvelope<T>, CancellationToken, Task> handler,
            CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
