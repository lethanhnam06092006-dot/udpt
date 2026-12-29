using Library.Shared.Data;
using Library.Shared.Options;
using Library.Worker;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("LibraryDb");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("Missing required configuration: ConnectionStrings:LibraryDb.");
}

builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.Configure<LibraryPolicyOptions>(builder.Configuration.GetSection(LibraryPolicyOptions.SectionName));

builder.Services.AddDbContext<LibraryDbContext>(options =>
    options.UseNpgsql(connectionString));

builder.Services.AddScoped<ReservationProcessor>();
builder.Services.AddHostedService<ReservationConsumerWorker>();

var host = builder.Build();
host.Run();
