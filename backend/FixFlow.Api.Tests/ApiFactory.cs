using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

namespace FixFlow.Api.Tests;

/// <summary>
/// Starts a real SQL Server in Docker (same image as compose.yaml) and hosts the API in memory against it.
/// Shared by every test class in the "Api" collection, so the container starts once per test run.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly MsSqlContainer _database =
        new MsSqlBuilder("mcr.microsoft.com/mssql/server:2025-CU11-ubuntu-24.04").Build();

    public string ConnectionString => new SqlConnectionStringBuilder(_database.GetConnectionString())
    {
        InitialCatalog = "FixFlow_Tests",
    }.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder
        .UseSetting("ConnectionStrings:Default", ConnectionString)
        // A fresh random key per test run: tests never depend on a real secret.
        .UseSetting("Jwt:SigningKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)))
        // Every test request comes from the same "IP"; the real limit is tested separately (AuthTests).
        .UseSetting("RateLimiting:AuthPermitsPerMinute", "10000")
        // Uploaded files go to a throwaway folder per test run, never into the source tree.
        .UseSetting("Storage:Root", StorageRoot);

    public string StorageRoot { get; } = Path.Combine(Path.GetTempPath(), "fixflow-tests", Guid.NewGuid().ToString("N"));

    public Task InitializeAsync() => _database.StartAsync();

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _database.DisposeAsync();
        if (Directory.Exists(StorageRoot)) Directory.Delete(StorageRoot, recursive: true);
    }
}

[CollectionDefinition("Api")]
public class ApiCollection : ICollectionFixture<ApiFactory>;
