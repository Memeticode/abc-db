using AbcDw.Engine.Postgres;
using AbcDw.Server.Tests;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Testcontainers.PostgreSql;
using Xunit;

// One PostgreSQL container and one running API serve every test class in this project.
[assembly: AssemblyFixture(typeof(ApiFixture))]

namespace AbcDw.Server.Tests;

/// <summary>
/// Runs the API in this process, set up the way the host sets it up, against PostgreSQL in a
/// throwaway container. The engines are tested apart from the API, so one engine is enough here.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17").Build();
    private PostgresSqlDbController? _controller;
    private WebApplication? _app;
    private HttpClient? _client;

    /// <summary>Sends requests to the API.</summary>
    public HttpClient Client => _client ?? throw new InvalidOperationException("The fixture has not been initialized.");

    /// <summary>The controller the API uses, for setup that the API has no endpoint for.</summary>
    public ISqlDbController Sql =>
        _controller ?? throw new InvalidOperationException("The fixture has not been initialized.");

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        _controller = new PostgresSqlDbController(_container.GetConnectionString());

        // Tests create references at the same time, and each would try to create the schema.
        await _controller.ExecuteAsync(new CreateSchemaCommand(ReferenceData.Schema));
        await _controller.ExecuteAsync(new CreateSchemaCommand("warehouse"));

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddAbcDwApi();
        builder.Services.AddSingleton<ISqlDbController>(_controller);

        _app = builder.Build();
        _app.MapAbcDwApi();
        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }

        if (_controller is not null)
        {
            await _controller.DisposeAsync();
        }

        await _container.DisposeAsync();
    }
}
