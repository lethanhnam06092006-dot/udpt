namespace Library.Shared.Options;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public string HostName { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string UserName { get; set; } = "guest";
    public string Password { get; set; } = "guest";
    public string VirtualHost { get; set; } = "/";

    public string ExchangeName { get; set; } = "library.exchange";
    public string ReservationQueueName { get; set; } = "reservations.process";
    public string ReservationRoutingKey { get; set; } = "reservation.requested";

    public string RetryExchangeName { get; set; } = "library.retry";
    public string RetryQueueName { get; set; } = "reservations.retry";
    public string RetryRoutingKey { get; set; } = "reservation.retry";
    public int RetryDelayMilliseconds { get; set; } = 5000;

    public string DeadLetterExchangeName { get; set; } = "library.dlx";
    public string DeadLetterQueueName { get; set; } = "reservations.dlq";
    public string DeadLetterRoutingKey { get; set; } = "reservation.dead";

    public int MaxRetries { get; set; } = 3;
    public int ReconnectDelaySeconds { get; set; } = 5;
}

public sealed class LibraryPolicyOptions
{
    public const string SectionName = "LibraryPolicy";

    public int ReservationExpireDays { get; set; } = 3;
    public int LoanDueDays { get; set; } = 14;
}

public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    public int PollIntervalSeconds { get; set; } = 3;
    public int BatchSize { get; set; } = 20;
}
