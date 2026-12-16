using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RagChat.Api.Chat;
using RagChat.Api.Embeddings;
using RagChat.IntegrationTests;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(RagChatApp))]

namespace RagChat.IntegrationTests;

/// <summary>Runs the API against a real PostgreSQL with pgvector. The embedding and chat models are fakes.</summary>
public sealed class RagChatApp : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("pgvector/pgvector:pg17").Build();

    public FakeChatModel ChatModel { get; } = new();

    public FakeEmbeddingClient EmbeddingClient { get; } = new();

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Postgres", _postgres.GetConnectionString());
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("Anthropic:ApiKey", "test-key");
        builder.UseSetting("Rag:MaxDistance", "0.9");
        builder.UseSetting("RateLimit:ChatRequestsPerMinute", "1000");
        builder.UseSetting("RateLimit:DocumentUploadsPerMinute", "1000");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IEmbeddingClient>();
            services.RemoveAll<IChatModel>();
            services.AddSingleton<IEmbeddingClient>(EmbeddingClient);
            services.AddSingleton<IChatModel>(ChatModel);
        });
    }
}
