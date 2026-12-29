namespace Library.Shared.Contracts;

public sealed record ReservationRequestedMessage(
    Guid MessageId,
    Guid ReservationId,
    Guid BookId,
    Guid UserId,
    string CorrelationId,
    DateTimeOffset RequestedAt);
