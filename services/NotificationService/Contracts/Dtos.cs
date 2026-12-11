namespace NotificationService.Contracts;

public sealed record SendNotificationRequest(
    Guid UserId,
    string Channel,
    string Title,
    string Body,
    Guid? CorrelationId);

public sealed record NotificationDto(
    Guid Id,
    string Channel,
    string Title,
    string Body,
    string Status,
    DateTimeOffset CreatedAt);

public sealed record NotificationListDto(IReadOnlyList<NotificationDto> Items, int Page, int Size, int Total);

public sealed record NotificationAccepted(Guid NotificationId, string Status);
