namespace Library.Shared.Contracts;

public sealed record BookDto(
    Guid Id,
    string Isbn,
    string Title,
    string Author,
    string Category,
    int PublishedYear,
    int TotalCopies,
    int AvailableCopies,
    bool IsAvailable);

public sealed record BookDetailDto(
    Guid Id,
    string Isbn,
    string Title,
    string Author,
    string Category,
    int PublishedYear,
    string Description,
    int TotalCopies,
    int AvailableCopies,
    bool IsAvailable,
    int ActiveReservationsCount,
    DateTimeOffset CreatedAt);

public sealed record CreateBookRequest(
    string Isbn,
    string Title,
    string Author,
    string Category,
    int PublishedYear,
    string? Description,
    int TotalCopies);

public sealed record UserDto(
    Guid Id,
    string StudentCode,
    string FullName,
    string Email);

public sealed record CreateReservationRequest(
    Guid BookId,
    Guid UserId,
    string? Note = null);

public sealed record ReservationDto(
    Guid Id,
    Guid BookId,
    string BookTitle,
    string BookIsbn,
    Guid UserId,
    string UserFullName,
    string UserStudentCode,
    string Status,
    string? Note,
    string? RejectionReason,
    string CorrelationId,
    DateTimeOffset RequestedAt,
    DateTimeOffset? ProcessedAt,
    DateTimeOffset? ReservedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? BorrowedAt,
    DateTimeOffset? DueDate,
    DateTimeOffset? ReturnedAt,
    DateTimeOffset UpdatedAt,
    bool QueuedForProcessing);

public sealed record ApiErrorResponse(string Code, string Message, string? CorrelationId = null);
