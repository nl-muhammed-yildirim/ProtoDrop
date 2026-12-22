using Azure.Storage;
using Azure.Storage.Blobs;
using Microsoft.Data.SqlClient;
using Testcontainers.Azurite;
using Testcontainers.MsSql;

namespace wa.api.integration;

/// <summary>
/// CHORE-nightly-container-stability (#951): one SQL Server and one Azurite container per test process, started on first use.
/// xUnit builds a class instance per fact, so per-instance containers meant 750+ container starts a night and Docker Desktop
/// stopped answering. The suite runs single-threaded (xunit.runner.json), so facts never share the servers at the same time.
/// Ryuk removes the containers when the test process ends.
/// </summary>
internal static class SharedContainers
{
    private const string SqlImage = "mcr.microsoft.com/mssql/server:2022-latest";
    private const string AzuriteImage = "mcr.microsoft.com/azure-storage/azurite:3.37.0";

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static MsSqlContainer? _sql;
    private static AzuriteContainer? _azurite;

    public static async Task<MsSqlContainer> SqlAsync()
    {
        await Gate.WaitAsync();
        try
        {
            if (_sql is null)
            {
                var container = new MsSqlBuilder(SqlImage).Build();
                try
                {
                    await container.StartAsync();
                }
                catch
                {
                    await container.DisposeAsync();
                    throw;
                }
                _sql = container;
            }
            return _sql;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task<AzuriteContainer> AzuriteAsync()
    {
        await Gate.WaitAsync();
        try
        {
            if (_azurite is null)
            {
                var container = new AzuriteBuilder(AzuriteImage).Build();
                try
                {
                    await container.StartAsync();
                }
                catch
                {
                    await container.DisposeAsync();
                    throw;
                }
                _azurite = container;
            }
            return _azurite;
        }
        finally
        {
            Gate.Release();
        }
    }
}

/// <summary>A fresh, empty database on the shared SQL Server for one fact; DisposeAsync drops it.</summary>
public sealed class SharedMsSql : IAsyncDisposable
{
    private string? _masterConnectionString;
    private string? _database;
    private string? _connectionString;

    public async Task StartAsync()
    {
        var server = await SharedContainers.SqlAsync();
        _masterConnectionString = server.GetConnectionString();
        _database = "wa_" + Guid.NewGuid().ToString("N");
        await ExecuteAsync(_masterConnectionString, $"CREATE DATABASE [{_database}]");
        _connectionString = new SqlConnectionStringBuilder(_masterConnectionString) { InitialCatalog = _database }.ConnectionString;
    }

    public string GetConnectionString() =>
        _connectionString ?? throw new InvalidOperationException("Call StartAsync before GetConnectionString.");

    public async ValueTask DisposeAsync()
    {
        if (_database is null || _masterConnectionString is null)
        {
            return;
        }
        var database = _database;
        _database = null;
        _connectionString = null;
        SqlConnection.ClearAllPools();
        await ExecuteAsync(_masterConnectionString,
            $"IF DB_ID(N'{database}') IS NOT NULL BEGIN ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]; END");
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

/// <summary>The shared Azurite for one fact: StartAsync deletes every blob container, so the fact starts on an empty account.</summary>
public sealed class SharedAzurite : IAsyncDisposable
{
    private AzuriteContainer? _container;

    public async Task StartAsync()
    {
        _container = await SharedContainers.AzuriteAsync();
        var port = _container.GetMappedPublicPort(AzuriteBuilder.BlobPort);
        var service = new BlobServiceClient(new Uri($"http://127.0.0.1:{port}/{AzuriteBuilder.AccountName}"),
            new StorageSharedKeyCredential(AzuriteBuilder.AccountName, AzuriteBuilder.AccountKey));
        await foreach (var item in service.GetBlobContainersAsync())
        {
            await service.DeleteBlobContainerAsync(item.Name);
        }
    }

    public ushort GetMappedPublicPort(int containerPort) =>
        (_container ?? throw new InvalidOperationException("Call StartAsync before GetMappedPublicPort.")).GetMappedPublicPort(containerPort);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
