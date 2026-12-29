using Library.Shared.Contracts;
using Library.Shared.Data;
using Library.Shared.Domain;
using Library.Shared.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Library.Worker;

public sealed record ProcessingOutcome(string Status, bool AlreadyProcessed, string? Reason = null);

public sealed class ReservationProcessor(
    LibraryDbContext db,
    IOptions<LibraryPolicyOptions> policyOptions,
    ILogger<ReservationProcessor> logger)
{
    private readonly LibraryPolicyOptions _policy = policyOptions.Value;

    public async Task<ProcessingOutcome> ProcessAsync(
        ReservationRequestedMessage message,
        CancellationToken cancellationToken = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        // Idempotency guard #1: exact message already processed
        var alreadyProcessed = await db.ProcessedMessages
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.MessageId == message.MessageId, cancellationToken);

        if (alreadyProcessed is not null)
        {
            await tx.CommitAsync(cancellationToken);
            logger.LogInformation(
                "Duplicate message {MessageId} for reservation {ReservationId} ignored (previous outcome: {Outcome}).",
                message.MessageId, message.ReservationId, alreadyProcessed.Outcome);
            return new ProcessingOutcome(alreadyProcessed.Outcome, AlreadyProcessed: true);
        }

        // Row-level lock prevents concurrent processing of the same reservation
        var reservation = await db.Reservations
            .FromSqlInterpolated($"SELECT * FROM reservations WHERE id = {message.ReservationId} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;

        if (reservation is null)
        {
            db.ProcessedMessages.Add(new ProcessedMessage
            {
                MessageId = message.MessageId,
                ReservationId = message.ReservationId,
                ProcessedAt = now,
                Outcome = "NotFound"
            });
            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);

            logger.LogWarning("Reservation {ReservationId} not found; recording message {MessageId} as NotFound.",
                message.ReservationId, message.MessageId);
            return new ProcessingOutcome("NotFound", AlreadyProcessed: false, "Không tìm thấy yêu cầu đặt mượn.");
        }

        // Idempotency guard #2: reservation already transitioned past Pending
        if (reservation.Status != ReservationStatus.Pending)
        {
            db.ProcessedMessages.Add(new ProcessedMessage
            {
                MessageId = message.MessageId,
                ReservationId = reservation.Id,
                ProcessedAt = now,
                Outcome = $"Skipped:{reservation.Status}"
            });
            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);

            logger.LogInformation(
                "Reservation {ReservationId} already in status {Status}; acknowledging message {MessageId}.",
                reservation.Id, reservation.Status, message.MessageId);
            return new ProcessingOutcome(reservation.Status, AlreadyProcessed: true);
        }

        // Atomic conditional decrement guarantees no negative copies and zero overselling under concurrency
        var decremented = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE books
            SET available_copies = available_copies - 1
            WHERE id = {reservation.BookId} AND available_copies > 0
            """,
            cancellationToken);

        string outcome;
        string? reason = null;

        if (decremented == 1)
        {
            reservation.Status = ReservationStatus.Reserved;
            reservation.ReservedAt = now;
            reservation.ExpiresAt = now.AddDays(Math.Max(1, _policy.ReservationExpireDays));
            reservation.RejectionReason = null;
            reservation.ProcessedAt = now;
            reservation.UpdatedAt = now;
            outcome = ReservationStatus.Reserved;

            logger.LogInformation(
                "Reservation {ReservationId} confirmed (Reserved) for book {BookId} and user {UserId}.",
                reservation.Id, reservation.BookId, reservation.UserId);
        }
        else
        {
            var bookExists = await db.Books.AsNoTracking()
                .AnyAsync(b => b.Id == reservation.BookId, cancellationToken);

            reason = bookExists
                ? "Không còn bản sách khả dụng tại thời điểm xử lý."
                : "Sách không còn tồn tại trong hệ thống.";

            reservation.Status = ReservationStatus.Rejected;
            reservation.RejectionReason = reason;
            reservation.ProcessedAt = now;
            reservation.UpdatedAt = now;
            outcome = ReservationStatus.Rejected;

            logger.LogInformation(
                "Reservation {ReservationId} rejected for book {BookId}: {Reason}",
                reservation.Id, reservation.BookId, reason);
        }

        db.ProcessedMessages.Add(new ProcessedMessage
        {
            MessageId = message.MessageId,
            ReservationId = reservation.Id,
            ProcessedAt = now,
            Outcome = outcome
        });

        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        return new ProcessingOutcome(outcome, AlreadyProcessed: false, reason);
    }
}
