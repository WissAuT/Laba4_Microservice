namespace Shared.Events;

public static class EventTopology
{
    public const string BetExchange = "bet.events";
    public const string RaceExchange = "race.events";
    public const string PayoutExchange = "payout.events";

    public const string BetPlaced = "bet.placed";
    public const string BetCancelled = "bet.cancelled";
    public const string RaceCreated = "race.created";
    public const string RaceStatusChanged = "race.status-changed";
    public const string RaceFinished = "race.finished";
    public const string PoolRecalculated = "pool.recalculated";
    public const string BetCalculated = "bet.calculated";
    public const string PayoutProcessed = "payout.processed";

    public static class Queues
    {
        public const string TotalizatorBetPlaced = "totalizator.bet-placed";
        public const string TotalizatorBetCancelled = "totalizator.bet-cancelled";
        public const string TotalizatorRaceFinished = "totalizator.race-finished";
        public const string PayoutBetCalculated = "payout.bet-calculated";
        public const string PayoutBetCancelled = "payout.bet-cancelled";
        public const string BettingBetCalculated = "betting.bet-calculated";
        public const string NotificationBetPlaced = "notification.bet-placed";
        public const string NotificationPayoutProcessed = "notification.payout-processed";
    }
}
