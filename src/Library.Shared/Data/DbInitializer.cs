using Library.Shared.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Library.Shared.Data;

public static class DbInitializer
{
    public static readonly IReadOnlyList<User> SeedUsers =
    [
        new User
        {
            Id = Guid.Parse("11111111-1111-1111-1111-111111111101"),
            StudentCode = "SV2025001",
            FullName = "Nguyễn Minh Anh",
            Email = "minhanh.nguyen@university.edu.vn"
        },
        new User
        {
            Id = Guid.Parse("11111111-1111-1111-1111-111111111102"),
            StudentCode = "SV2025002",
            FullName = "Trần Hoàng Nam",
            Email = "hoangnam.tran@university.edu.vn"
        },
        new User
        {
            Id = Guid.Parse("11111111-1111-1111-1111-111111111103"),
            StudentCode = "SV2025003",
            FullName = "Lê Thị Thu Hà",
            Email = "thuha.le@university.edu.vn"
        },
        new User
        {
            Id = Guid.Parse("11111111-1111-1111-1111-111111111104"),
            StudentCode = "SV2025004",
            FullName = "Phạm Quốc Bảo",
            Email = "quocbao.pham@university.edu.vn"
        }
    ];

    public static readonly IReadOnlyList<Book> SeedBooks =
    [
        new Book
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222201"),
            Isbn = "978-1-491-97389-9",
            Title = "Designing Data-Intensive Applications",
            Author = "Martin Kleppmann",
            Category = "Hệ thống phân tán",
            PublishedYear = 2017,
            Description = "Nền tảng về tính tin cậy, khả năng mở rộng, replication, partitioning và giao tiếp bất đồng bộ trong hệ thống dữ liệu hiện đại.",
            TotalCopies = 3,
            AvailableCopies = 3
        },
        new Book
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222202"),
            Isbn = "978-0-134-68599-1",
            Title = "Distributed Systems: Principles and Paradigms",
            Author = "Andrew S. Tanenbaum & Maarten van Steen",
            Category = "Hệ thống phân tán",
            PublishedYear = 2023,
            Description = "Giáo trình kinh điển về kiến trúc, đồng bộ hóa, khả năng chịu lỗi và bảo mật cho ứng dụng phân tán.",
            TotalCopies = 1,
            AvailableCopies = 1
        },
        new Book
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222203"),
            Isbn = "978-1-617-29700-7",
            Title = "ASP.NET Core in Action",
            Author = "Andrew Lock",
            Category = "Lập trình Web",
            PublishedYear = 2024,
            Description = "Hướng dẫn xây dựng Minimal API, middleware, cấu hình, logging và triển khai dịch vụ web hiệu năng cao bằng .NET.",
            TotalCopies = 4,
            AvailableCopies = 4
        },
        new Book
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222204"),
            Isbn = "978-1-492-03402-5",
            Title = "Building Microservices",
            Author = "Sam Newman",
            Category = "Kiến trúc phần mềm",
            PublishedYear = 2021,
            Description = "Thiết kế hệ thống hướng dịch vụ, ranh giới bounded context, message broker và chiến lược phục hồi lỗi.",
            TotalCopies = 2,
            AvailableCopies = 2
        },
        new Book
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222205"),
            Isbn = "978-0-321-12521-7",
            Title = "Domain-Driven Design",
            Author = "Eric Evans",
            Category = "Kiến trúc phần mềm",
            PublishedYear = 2003,
            Description = "Kỹ thuật mô hình hóa nghiệp vụ phức tạp bằng Ubiquitous Language, Aggregate và Domain Event.",
            TotalCopies = 1,
            AvailableCopies = 0
        },
        new Book
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222206"),
            Isbn = "978-0-132-35088-4",
            Title = "Clean Code",
            Author = "Robert C. Martin",
            Category = "Kỹ nghệ phần mềm",
            PublishedYear = 2008,
            Description = "Nguyên tắc viết mã rõ ràng, dễ bảo trì, dễ kiểm thử và tái cấu trúc trong dự án phần mềm thực tế.",
            TotalCopies = 5,
            AvailableCopies = 5
        },
        new Book
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222207"),
            Isbn = "978-1-617-29100-5",
            Title = "RabbitMQ in Depth",
            Author = "Gavin M. Roy",
            Category = "Message Broker",
            PublishedYear = 2017,
            Description = "Tìm hiểu sâu về AMQP, exchange, queue, dead-letter exchange, publisher confirms và vận hành cụm RabbitMQ.",
            TotalCopies = 2,
            AvailableCopies = 2
        },
        new Book
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222208"),
            Isbn = "978-1-492-07800-5",
            Title = "Database Internals",
            Author = "Alex Petrov",
            Category = "Cơ sở dữ liệu",
            PublishedYear = 2019,
            Description = "Cơ chế lưu trữ B-Tree, LSM-Tree, transaction isolation và consensus trong hệ quản trị cơ sở dữ liệu phân tán.",
            TotalCopies = 1,
            AvailableCopies = 1
        }
    ];

    public static async Task InitializeAsync(
        LibraryDbContext db,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        const int maxAttempts = 10;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                await db.Database.EnsureCreatedAsync(cancellationToken);

                var addedUsers = 0;
                foreach (var user in SeedUsers)
                {
                    if (!await db.Users.AnyAsync(u => u.Id == user.Id || u.StudentCode == user.StudentCode, cancellationToken))
                    {
                        db.Users.Add(new User
                        {
                            Id = user.Id,
                            StudentCode = user.StudentCode,
                            FullName = user.FullName,
                            Email = user.Email,
                            CreatedAt = DateTimeOffset.UtcNow
                        });
                        addedUsers++;
                    }
                }

                var addedBooks = 0;
                foreach (var book in SeedBooks)
                {
                    if (!await db.Books.AnyAsync(b => b.Id == book.Id || b.Isbn == book.Isbn, cancellationToken))
                    {
                        db.Books.Add(new Book
                        {
                            Id = book.Id,
                            Isbn = book.Isbn,
                            Title = book.Title,
                            Author = book.Author,
                            Category = book.Category,
                            PublishedYear = book.PublishedYear,
                            Description = book.Description,
                            TotalCopies = book.TotalCopies,
                            AvailableCopies = book.AvailableCopies,
                            CreatedAt = DateTimeOffset.UtcNow
                        });
                        addedBooks++;
                    }
                }

                if (addedUsers > 0 || addedBooks > 0)
                {
                    await db.SaveChangesAsync(cancellationToken);
                    logger.LogInformation("Database initialized and seeded ({Users} users, {Books} books added).", addedUsers, addedBooks);
                }
                else
                {
                    logger.LogInformation("Database schema verified; seed data already present.");
                }

                return;
            }
            catch (Exception ex) when (attempt < maxAttempts && !cancellationToken.IsCancellationRequested)
            {
                var delay = TimeSpan.FromSeconds(Math.Min(10, attempt * 2));
                logger.LogWarning(ex, "Database initialization attempt {Attempt}/{MaxAttempts} failed. Retrying in {Delay}s...", attempt, maxAttempts, delay.TotalSeconds);
                await Task.Delay(delay, cancellationToken);
            }
        }

        // Final attempt surfaces exception loudly if DB truly unreachable
        await db.Database.EnsureCreatedAsync(cancellationToken);
    }
}
