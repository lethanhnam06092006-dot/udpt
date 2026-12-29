using System.Net;
using System.Text;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

var apiBaseUrl = builder.Configuration["LibraryApi:BaseUrl"] ?? "http://localhost:5000";
if (!apiBaseUrl.EndsWith('/'))
{
    apiBaseUrl += "/";
}

builder.Services.AddHttpClient("LibraryApi", client =>
{
    client.BaseAddress = new Uri(apiBaseUrl);
    client.Timeout = TimeSpan.FromSeconds(15);
});

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/health/live", () => Results.Ok(new { status = "Healthy", service = "Library.Client" }));

// BFF proxy forwarding /api/* requests to Library.Api over Docker network
app.MapGet("/api/status", async (IHttpClientFactory factory, HttpContext ctx, CancellationToken ct) =>
    await ForwardAsync(factory, ctx, HttpMethod.Get, "health", null, ct));

app.MapGet("/api/stats", async (IHttpClientFactory factory, HttpContext ctx, CancellationToken ct) =>
    await ForwardAsync(factory, ctx, HttpMethod.Get, "stats", null, ct));

app.MapGet("/api/books", async (IHttpClientFactory factory, HttpContext ctx, CancellationToken ct) =>
    await ForwardAsync(factory, ctx, HttpMethod.Get, $"books{ctx.Request.QueryString}", null, ct));

app.MapGet("/api/books/{id:guid}", async (Guid id, IHttpClientFactory factory, HttpContext ctx, CancellationToken ct) =>
    await ForwardAsync(factory, ctx, HttpMethod.Get, $"books/{id}", null, ct));

app.MapPost("/api/books", async (IHttpClientFactory factory, HttpContext ctx, CancellationToken ct) =>
    await ForwardBodyAsync(factory, ctx, HttpMethod.Post, "books", ct));

app.MapGet("/api/users", async (IHttpClientFactory factory, HttpContext ctx, CancellationToken ct) =>
    await ForwardAsync(factory, ctx, HttpMethod.Get, "users", null, ct));

app.MapGet("/api/users/{userId:guid}/reservations", async (Guid userId, IHttpClientFactory factory, HttpContext ctx, CancellationToken ct) =>
    await ForwardAsync(factory, ctx, HttpMethod.Get, $"users/{userId}/reservations{ctx.Request.QueryString}", null, ct));

app.MapGet("/api/reservations", async (IHttpClientFactory factory, HttpContext ctx, CancellationToken ct) =>
    await ForwardAsync(factory, ctx, HttpMethod.Get, $"reservations{ctx.Request.QueryString}", null, ct));

app.MapGet("/api/reservations/{id:guid}", async (Guid id, IHttpClientFactory factory, HttpContext ctx, CancellationToken ct) =>
    await ForwardAsync(factory, ctx, HttpMethod.Get, $"reservations/{id}", null, ct));

app.MapPost("/api/reservations", async (IHttpClientFactory factory, HttpContext ctx, CancellationToken ct) =>
    await ForwardBodyAsync(factory, ctx, HttpMethod.Post, "reservations", ct));

app.MapPost("/api/reservations/{id:guid}/borrow", async (Guid id, IHttpClientFactory factory, HttpContext ctx, CancellationToken ct) =>
    await ForwardAsync(factory, ctx, HttpMethod.Post, $"reservations/{id}/borrow", null, ct));

app.MapPost("/api/reservations/{id:guid}/return", async (Guid id, IHttpClientFactory factory, HttpContext ctx, CancellationToken ct) =>
    await ForwardAsync(factory, ctx, HttpMethod.Post, $"reservations/{id}/return", null, ct));

app.MapFallbackToFile("index.html");

app.Run();

static async Task ForwardBodyAsync(
    IHttpClientFactory factory,
    HttpContext ctx,
    HttpMethod method,
    string relativePath,
    CancellationToken ct)
{
    using var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8);
    var body = await reader.ReadToEndAsync(ct);
    var content = new StringContent(string.IsNullOrWhiteSpace(body) ? "{}" : body, Encoding.UTF8, "application/json");
    await ForwardAsync(factory, ctx, method, relativePath, content, ct);
}

static async Task ForwardAsync(
    IHttpClientFactory factory,
    HttpContext ctx,
    HttpMethod method,
    string relativePath,
    HttpContent? content,
    CancellationToken ct)
{
    var client = factory.CreateClient("LibraryApi");
    using var request = new HttpRequestMessage(method, relativePath);

    var correlationId = ctx.Request.Headers["X-Correlation-ID"].FirstOrDefault() ?? Guid.NewGuid().ToString("N");
    request.Headers.TryAddWithoutValidation("X-Correlation-ID", correlationId);
    ctx.Response.Headers["X-Correlation-ID"] = correlationId;

    if (content is not null)
    {
        request.Content = content;
    }

    try
    {
        using var response = await client.SendAsync(request, ct);
        if (response.Headers.TryGetValues("X-Correlation-ID", out var echoed))
        {
            ctx.Response.Headers["X-Correlation-ID"] = echoed.FirstOrDefault() ?? correlationId;
        }

        ctx.Response.StatusCode = (int)response.StatusCode;
        ctx.Response.ContentType = response.Content.Headers.ContentType?.ToString() ?? "application/json; charset=utf-8";
        var responseBody = await response.Content.ReadAsStringAsync(ct);
        await ctx.Response.WriteAsync(responseBody, ct);
    }
    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
    {
        ctx.Response.StatusCode = (int)HttpStatusCode.ServiceUnavailable;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        var error = JsonSerializer.Serialize(new
        {
            code = "library_api_unavailable",
            message = "Không thể kết nối tới Library API. Vui lòng kiểm tra dịch vụ library-api.",
            correlationId
        });
        await ctx.Response.WriteAsync(error, ct);
    }
}
