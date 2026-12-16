using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Anthropic;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RagChat.Api.Chat;
using RagChat.Api.Data;
using RagChat.Api.Documents;
using RagChat.Api.Embeddings;
using RagChat.Api.Infrastructure;

CrashExit.Register();

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<AnthropicOptions>()
    .BindConfiguration(AnthropicOptions.SectionName)
    .Configure<IConfiguration>((options, configuration) =>
    {
        if (string.IsNullOrWhiteSpace(options.ApiKey))
        {
            options.ApiKey = configuration["ANTHROPIC_API_KEY"] ?? "";
        }
    })
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddOptions<OllamaOptions>()
    .BindConfiguration(OllamaOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddOptions<RagOptions>()
    .BindConfiguration(RagOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddOptions<RateLimitOptions>()
    .BindConfiguration(RateLimitOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

var connectionString = builder.Configuration.GetConnectionString("Postgres");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("Set the connection string ConnectionStrings:Postgres.");
}

builder.Services.AddDbContext<RagDbContext>(options => options.UseNpgsql(
    connectionString,
    npgsql => npgsql.UseVector()));

builder.Services.AddHttpClient<IEmbeddingClient, OllamaEmbeddingClient>((services, httpClient) =>
    {
        httpClient.BaseAddress = services.GetRequiredService<IOptions<OllamaOptions>>().Value.BaseUrl;
        httpClient.Timeout = Timeout.InfiniteTimeSpan;
    })
    .AddStandardResilienceHandler(resilience =>
    {
        resilience.AttemptTimeout.Timeout = TimeSpan.FromSeconds(60);
        resilience.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(180);
        resilience.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(120);
    });

builder.Services.AddHttpClient(OllamaHealthCheck.HttpClientName, (services, httpClient) =>
{
    httpClient.BaseAddress = services.GetRequiredService<IOptions<OllamaOptions>>().Value.BaseUrl;
    httpClient.Timeout = TimeSpan.FromSeconds(5);
});

builder.Services.AddSingleton(services => new AnthropicClient
{
    ApiKey = services.GetRequiredService<IOptions<AnthropicOptions>>().Value.ApiKey,
});

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<TextChunker>();
builder.Services.AddSingleton<IChatModel, AnthropicChatModel>();
builder.Services.AddScoped<DocumentService>();
builder.Services.AddScoped<ChatService>();

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));

builder.Services.AddValidation();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<EmbeddingExceptionHandler>();
builder.Services.AddOpenApi();

builder.Services.AddHealthChecks()
    .AddDbContextCheck<RagDbContext>("postgres", tags: ["ready"])
    .AddCheck<OllamaHealthCheck>("ollama", tags: ["ready"]);

builder.Services.AddRateLimiter();
builder.Services.AddOptions<RateLimiterOptions>().Configure<IOptions<RateLimitOptions>>((limiter, limits) =>
{
    limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    limiter.AddPolicy(ChatEndpoints.RateLimitPolicy, httpContext =>
        PerAddressLimit(httpContext, limits.Value.ChatRequestsPerMinute));
    limiter.AddPolicy(DocumentEndpoints.UploadRateLimitPolicy, httpContext =>
        PerAddressLimit(httpContext, limits.Value.DocumentUploadsPerMinute));
});

var app = builder.Build();

if (app.Configuration.GetValue("Database:MigrateOnStartup", false))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<RagDbContext>().Database.MigrateAsync();
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();

app.MapOpenApi();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });
app.MapDocumentEndpoints();
app.MapChatEndpoints();

await app.StartAsync();
await app.WaitForShutdownAsync();
await app.DisposeAsync();

static RateLimitPartition<string> PerAddressLimit(HttpContext httpContext, int permitsPerMinute)
{
    return RateLimitPartition.GetFixedWindowLimiter(
        httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitsPerMinute,
            Window = TimeSpan.FromMinutes(1),
        });
}
