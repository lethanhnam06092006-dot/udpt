using System.Text.Json;
using Library.Api.Middleware;
using Library.Api.Services;
using Library.Shared.Contracts;
using Library.Shared.Data;
using Library.Shared.Domain;
using Library.Shared.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Library.Api.Endpoints;

public static class LibraryEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static RouteGroupBuilder MapLibraryEndpoints(this WebApplication app)
    {
        var root = app.MapGroup("");

        root.MapGet("/", () => Results.Ok(new
        {
            service = "Library.Api",
            status = "running",
            openApi = "/openapi/v1.json",
            health = "/health"
        })).WithTags("Meta");

        // Books
        root.MapGet("/books", GetBooksAsync).WithTags("Books").WithName("GetBooks");
        root.MapGet("/books/{id:guid}", GetBookByIdAsync).WithTags("Books").WithName("GetBookById");
        root.MapPost("/books", CreateBookAsync).WithTags("Books").WithName("CreateBook");

        // Users
        root.MapGet("/users", GetUsersAsync).WithTags("Users").WithName("GetUsers");
        root.MapGet("/users/{userId:guid}/reservations", GetUserReservationsAsync)
            .WithTags("Users")
            .WithName("GetUserReservations");

        // Reservations
        root.MapGet("/reservations", GetReservationsAsync).WithTags("Reservations").WithName("GetReservations");
        root.MapGet("/reservations/{id:guid}", GetReservationByIdAsync).WithTags("Reservations").WithName("GetReservationById");
        root.MapPost("/reservations", CreateReservationAsync).WithTags("Reservations").WithName("CreateReservation");
        root.MapPost("/reservations/{id:guid}/borrow", BorrowReservationAsync).WithTags("Reservations").WithName("BorrowReservation");
        root.MapPost("/reservations/{id:guid}/return", ReturnReservationAsync).WithTags("Reservations").WithName("ReturnReservation");

        // Stats for dashboard / monitoring
        root.MapGet("/stats", GetStatsAsync).WithTags("Meta").WithName("GetStats");

        return root;
    }

    private static async Task<IResult> GetBooksAsync(
        LibraryDbContext db,
        string? search,
        string? category,
        bool? availableOnly,
        CancellationToken cancellationToken)
    {
        var query = db.Books.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(b =>
                b.Title.ToLower().Contains(term) ||
                b.Author.ToLower().Contains(term) ||
                b.Isbn.ToLower().Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            var cat = category.Trim().ToLower();
            query = query.Where(b => b.Category.ToLower() == cat);
        }

        if (availableOnly == true)
        {
            query = query.Where(b => b.AvailableCopies > 0);
        }

        var books = await query
            .OrderBy(b => b.Title)
            .Select(b => new BookDto(
                b.Id,
                b.Isbn,
                b.Title,
                b.Author,
                b.Category,
                b.PublishedYear,
                b.TotalCopies,
                b.AvailableCopies,
                b.AvailableCopies > 0))
            .ToListAsync(cancellationToken);

        return Results.Ok(books);
    }

    private static async Task<IResult> GetBookByIdAsync(
        Guid id,
        LibraryDbContext db,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var book = await db.Books.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == id, cancellationToken);

        if (book is null)
        {
            return Results.NotFound(new ApiErrorResponse(
                "book_not_found",
                $"Không tìm thấy sách có mã {id}.",
                CorrelationIdMiddleware.GetCorrelationId(http)));
        }

        var activeCount = await db.Reservations.AsNoTracking()
            .CountAsync(r => r.BookId == id &&
                (r.Status == ReservationStatus.Pending ||
                 r.Status == ReservationStatus.Reserved ||
                 r.Status == ReservationStatus.Borrowed),
                cancellationToken);

        return Results.Ok(new BookDetailDto(
            book.Id,
            book.Isbn,
            book.Title,
            book.Author,
            book.Category,
            book.PublishedYear,
            book.Description,
            book.TotalCopies,
            book.AvailableCopies,
            book.AvailableCopies > 0,
            activeCount,
            book.CreatedAt));
    }

    private static async Task<IResult> CreateBookAsync(
        CreateBookRequest request,
        LibraryDbContext db,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var correlationId = CorrelationIdMiddleware.GetCorrelationId(http);

        if (string.IsNullOrWhiteSpace(request.Isbn) ||
            string.IsNullOrWhiteSpace(request.Title) ||
            string.IsNullOrWhiteSpace(request.Author))
        {
            return Results.BadRequest(new ApiErrorResponse("invalid_book", "ISBN, tiêu đề và tác giả là bắt buộc.", correlationId));
        }

        if (request.TotalCopies < 0 || request.TotalCopies > 500)
        {
            return Results.BadRequest(new ApiErrorResponse("invalid_copies", "Số bản sách phải nằm trong khoảng 0 đến 500.", correlationId));
        }

        var isbn = request.Isbn.Trim();
        var exists = await db.Books.AnyAsync(b => b.Isbn == isbn, cancellationToken);
        if (exists)
        {
            return Results.Conflict(new ApiErrorResponse("duplicate_isbn", $"ISBN '{isbn}' đã tồn tại.", correlationId));
        }

        var book = new Book
        {
            Id = Guid.NewGuid(),
            Isbn = isbn,
            Title = request.Title.Trim(),
            Author = request.Author.Trim(),
            Category = string.IsNullOrWhiteSpace(request.Category) ? "Tổng hợp" : request.Category.Trim(),
            PublishedYear = request.PublishedYear > 0 ? request.PublishedYear : DateTime.UtcNow.Year,
            Description = request.Description?.Trim() ?? string.Empty,
            TotalCopies = request.TotalCopies,
            AvailableCopies = request.TotalCopies,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.Books.Add(book);
        await db.SaveChangesAsync(cancellationToken);

        var dto = new BookDto(
            book.Id,
            book.Isbn,
            book.Title,
            book.Author,
            book.Category,
            book.PublishedYear,
            book.TotalCopies,
            book.AvailableCopies,
            book.AvailableCopies > 0);

        return Results.Created($"/books/{book.Id}", dto);
    }

    private static async Task<IResult> GetUsersAsync(LibraryDbContext db, CancellationToken cancellationToken)
    {
        var users = await db.Users.AsNoTracking()
            .OrderBy(u => u.StudentCode)
            .Select(u => new UserDto(u.Id, u.StudentCode, u.FullName, u.Email))
            .ToListAsync(cancellationToken);

        return Results.Ok(users);
    }

    private static async Task<IResult> GetUserReservationsAsync(
        Guid userId,
        string? status,
        LibraryDbContext db,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var correlationId = CorrelationIdMiddleware.GetCorrelationId(http);
        var userExists = await db.Users.AsNoTracking().AnyAsync(u => u.Id == userId, cancellationToken);
        if (!userExists)
        {
            return Results.NotFound(new ApiErrorResponse("user_not_found", $"Không tìm thấy người dùng có mã {userId}.", correlationId));
        }

        var query = db.Reservations.AsNoTracking()
            .Include(r => r.Book)
            .Include(r => r.User)
            .Where(r => r.UserId == userId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!ReservationStatus.IsValid(status))
            {
                return Results.BadRequest(new ApiErrorResponse("invalid_status", $"Trạng thái '{status}' không hợp lệ.", correlationId));
            }
            var normalized = ReservationStatus.Normalize(status);
            query = query.Where(r => r.Status == normalized);
        }

        var rows = await query
            .OrderByDescending(r => r.RequestedAt)
            .ToListAsync(cancellationToken);

        return Results.Ok(rows.Select(r => ToDto(r, queuedForProcessing: r.Status == ReservationStatus.Pending)).ToList());
    }

    private static async Task<IResult> GetReservationsAsync(
        string? status,
        Guid? userId,
        Guid? bookId,
        LibraryDbContext db,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var query = db.Reservations.AsNoTracking()
            .Include(r => r.Book)
            .Include(r => r.User)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!ReservationStatus.IsValid(status))
            {
                return Results.BadRequest(new ApiErrorResponse(
                    "invalid_status",
                    $"Trạng thái '{status}' không hợp lệ.",
                    CorrelationIdMiddleware.GetCorrelationId(http)));
            }
            var normalized = ReservationStatus.Normalize(status);
            query = query.Where(r => r.Status == normalized);
        }

        if (userId.HasValue)
        {
            query = query.Where(r => r.UserId == userId.Value);
        }

        if (bookId.HasValue)
        {
            query = query.Where(r => r.BookId == bookId.Value);
        }

        var rows = await query
            .OrderByDescending(r => r.RequestedAt)
            .Take(200)
            .ToListAsync(cancellationToken);

        return Results.Ok(rows.Select(r => ToDto(r, queuedForProcessing: r.Status == ReservationStatus.Pending)).ToList());
    }

    private static async Task<IResult> GetReservationByIdAsync(
        Guid id,
        LibraryDbContext db,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var reservation = await db.Reservations.AsNoTracking()
            .Include(r => r.Book)
            .Include(r => r.User)
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

        if (reservation is null)
        {
            return Results.NotFound(new ApiErrorResponse(
                "reservation_not_found",
                $"Không tìm thấy yêu cầu đặt mượn có mã {id}.",
                CorrelationIdMiddleware.GetCorrelationId(http)));
        }

        return Results.Ok(ToDto(reservation, queuedForProcessing: reservation.Status == ReservationStatus.Pending));
    }

    private static async Task<IResult> CreateReservationAsync(
        CreateReservationRequest request,
        LibraryDbContext db,
        IRabbitMqPublisher publisher,
        IOptions<RabbitMqOptions> rabbitOptions,
        ILoggerFactory loggerFactory,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger("Library.Api.Reservations");
        var correlationId = CorrelationIdMiddleware.GetCorrelationId(http);

        var book = await db.Books.AsNoTracking().FirstOrDefaultAsync(b => b.Id == request.BookId, cancellationToken);
        if (book is null)
        {
            return Results.NotFound(new ApiErrorResponse("book_not_found", $"Không tìm thấy sách có mã {request.BookId}.", correlationId));
        }

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == request.UserId, cancellationToken);
        if (user is null)
        {
            return Results.NotFound(new ApiErrorResponse("user_not_found", $"Không tìm thấy người dùng có mã {request.UserId}.", correlationId));
        }

        var now = DateTimeOffset.UtcNow;
        var reservation = new Reservation
        {
            Id = Guid.NewGuid(),
            BookId = book.Id,
            UserId = user.Id,
            Status = ReservationStatus.Pending,
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            CorrelationId = correlationId,
            RequestedAt = now,
            UpdatedAt = now
        };

        var messageId = Guid.NewGuid();
        var message = new ReservationRequestedMessage(
            messageId,
            reservation.Id,
            book.Id,
            user.Id,
            correlationId,
            now);

        var payloadJson = JsonSerializer.Serialize(message, JsonOptions);
        var outboxMessage = new OutboxMessage
        {
            Id = messageId,
            MessageType = nameof(ReservationRequestedMessage),
            RoutingKey = rabbitOptions.Value.ReservationRoutingKey,
            Payload = payloadJson,
            CorrelationId = correlationId,
            CreatedAt = now
        };

        // Atomic write: Reservation (Pending) + OutboxMessage saved in one DB transaction
        await using (var tx = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            db.Reservations.Add(reservation);
            db.OutboxMessages.Add(outboxMessage);
            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }

        logger.LogInformation(
            "Created reservation {ReservationId} (Pending) for user {StudentCode} and book '{BookTitle}'.",
            reservation.Id, user.StudentCode, book.Title);

        // Best-effort immediate publish; if RabbitMQ is temporarily down, OutboxPublisherService delivers it later.
        var queuedImmediately = false;
        try
        {
            await publisher.PublishAsync(
                outboxMessage.Id,
                outboxMessage.RoutingKey,
                outboxMessage.Payload,
                correlationId,
                cancellationToken);

            outboxMessage.PublishedAt = DateTimeOffset.UtcNow;
            outboxMessage.LastError = null;
            await db.SaveChangesAsync(cancellationToken);
            queuedImmediately = true;
        }
        catch (Exception ex)
        {
            outboxMessage.RetryCount++;
            outboxMessage.LastError = ex.Message.Length > 950 ? ex.Message[..950] : ex.Message;
            await db.SaveChangesAsync(cancellationToken);

            logger.LogWarning(
                ex,
                "RabbitMQ unavailable while creating reservation {ReservationId}; saved to outbox for automatic retry.",
                reservation.Id);
        }

        reservation.Book = book;
        reservation.User = user;

        return Results.Accepted(
            $"/reservations/{reservation.Id}",
            ToDto(reservation, queuedForProcessing: queuedImmediately));
    }

    private static async Task<IResult> BorrowReservationAsync(
        Guid id,
        LibraryDbContext db,
        IOptions<LibraryPolicyOptions> policyOptions,
        ILoggerFactory loggerFactory,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger("Library.Api.Reservations");
        var correlationId = CorrelationIdMiddleware.GetCorrelationId(http);
        var now = DateTimeOffset.UtcNow;
        var dueDate = now.AddDays(Math.Max(1, policyOptions.Value.LoanDueDays));

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var updated = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE reservations
            SET status = {ReservationStatus.Borrowed},
                borrowed_at = {now},
                due_date = {dueDate},
                updated_at = {now}
            WHERE id = {id} AND status = {ReservationStatus.Reserved}
            """,
            cancellationToken);

        if (updated == 0)
        {
            var existing = await db.Reservations.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
            if (existing is null)
            {
                return Results.NotFound(new ApiErrorResponse("reservation_not_found", $"Không tìm thấy yêu cầu đặt mượn {id}.", correlationId));
            }
            return Results.Conflict(new ApiErrorResponse(
                "invalid_transition",
                $"Chỉ có thể xác nhận mượn sách khi trạng thái là '{ReservationStatus.Reserved}' (hiện tại: '{existing.Status}').",
                correlationId));
        }

        await tx.CommitAsync(cancellationToken);
        logger.LogInformation("Reservation {ReservationId} transitioned to Borrowed (due {DueDate}).", id, dueDate);

        var reservation = await db.Reservations.AsNoTracking()
            .Include(r => r.Book)
            .Include(r => r.User)
            .FirstAsync(r => r.Id == id, cancellationToken);

        return Results.Ok(ToDto(reservation, queuedForProcessing: false));
    }

    private static async Task<IResult> ReturnReservationAsync(
        Guid id,
        LibraryDbContext db,
        ILoggerFactory loggerFactory,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger("Library.Api.Reservations");
        var correlationId = CorrelationIdMiddleware.GetCorrelationId(http);
        var now = DateTimeOffset.UtcNow;

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        var existing = await db.Reservations.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (existing is null)
        {
            return Results.NotFound(new ApiErrorResponse("reservation_not_found", $"Không tìm thấy yêu cầu đặt mượn {id}.", correlationId));
        }

        var updated = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE reservations
            SET status = {ReservationStatus.Returned},
                returned_at = {now},
                updated_at = {now}
            WHERE id = {id} AND status = {ReservationStatus.Borrowed}
            """,
            cancellationToken);

        if (updated == 0)
        {
            return Results.Conflict(new ApiErrorResponse(
                "invalid_transition",
                $"Chỉ có thể trả sách khi trạng thái là '{ReservationStatus.Borrowed}' (hiện tại: '{existing.Status}').",
                correlationId));
        }

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE books
            SET available_copies = LEAST(total_copies, available_copies + 1)
            WHERE id = {existing.BookId}
            """,
            cancellationToken);

        await tx.CommitAsync(cancellationToken);
        logger.LogInformation("Reservation {ReservationId} transitioned to Returned; incremented copy for book {BookId}.", id, existing.BookId);

        var reservation = await db.Reservations.AsNoTracking()
            .Include(r => r.Book)
            .Include(r => r.User)
            .FirstAsync(r => r.Id == id, cancellationToken);

        return Results.Ok(ToDto(reservation, queuedForProcessing: false));
    }

    private static async Task<IResult> GetStatsAsync(LibraryDbContext db, CancellationToken cancellationToken)
    {
        var totalBooks = await db.Books.CountAsync(cancellationToken);
        var totalCopies = await db.Books.SumAsync(b => (int?)b.TotalCopies, cancellationToken) ?? 0;
        var availableCopies = await db.Books.SumAsync(b => (int?)b.AvailableCopies, cancellationToken) ?? 0;
        var statusCounts = await db.Reservations
            .GroupBy(r => r.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, cancellationToken);
        var pendingOutbox = await db.OutboxMessages.CountAsync(m => m.PublishedAt == null, cancellationToken);

        return Results.Ok(new
        {
            totalBooks,
            totalCopies,
            availableCopies,
            pendingOutbox,
            reservations = new
            {
                pending = statusCounts.GetValueOrDefault(ReservationStatus.Pending),
                reserved = statusCounts.GetValueOrDefault(ReservationStatus.Reserved),
                rejected = statusCounts.GetValueOrDefault(ReservationStatus.Rejected),
                borrowed = statusCounts.GetValueOrDefault(ReservationStatus.Borrowed),
                returned = statusCounts.GetValueOrDefault(ReservationStatus.Returned)
            }
        });
    }

    private static ReservationDto ToDto(Reservation r, bool queuedForProcessing) => new(
        r.Id,
        r.BookId,
        r.Book?.Title ?? string.Empty,
        r.Book?.Isbn ?? string.Empty,
        r.UserId,
        r.User?.FullName ?? string.Empty,
        r.User?.StudentCode ?? string.Empty,
        r.Status,
        r.Note,
        r.RejectionReason,
        r.CorrelationId,
        r.RequestedAt,
        r.ProcessedAt,
        r.ReservedAt,
        r.ExpiresAt,
        r.BorrowedAt,
        r.DueDate,
        r.ReturnedAt,
        r.UpdatedAt,
        queuedForProcessing);
}
