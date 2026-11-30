using System.Globalization;
using EquiBorrow.Api;
using EquiBorrow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Xunit;

namespace EquiBorrow.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PostgreSqlTestCollection : ICollectionFixture<TestDatabaseFixture>
{
    public const string Name = "PostgreSQL integration tests";
}

public sealed class TestDatabaseFixture : IAsyncLifetime
{
    public static readonly DateOnly Today = new(2026, 11, 30);
    private TestApiFactory? _factory;
    private string? _connectionString;
    private string? _adminConnectionString;
    private IDbContextFactory<EquipmentBorrowingDbContext>? _contextFactory;
    private bool _databaseCreated;

    public HttpClient Client { get; private set; } = null!;
    public string DatabaseName { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        var root = FindRepositoryRoot();
        var configured = ConnectionStringResolver.Resolve(Path.Combine(root, "src", "EquiBorrow.Api"));
        if (!TestDatabaseGuard.IsTestDatabase(configured))
            throw new InvalidOperationException("Integration tests require Use-TestDb.ps1 or a PostgreSQL connection string whose database name contains 'test'. No database was contacted.");
        var source = new NpgsqlConnectionStringBuilder(configured);
        if (string.IsNullOrWhiteSpace(source.Host))
            throw new InvalidOperationException("The configured PostgreSQL connection string is incomplete.");

        DatabaseName = $"equiborrow_test_{Guid.NewGuid():N}";
        var admin = new NpgsqlConnectionStringBuilder(source.ConnectionString)
        {
            Database = "postgres",
            Pooling = false
        };
        _adminConnectionString = admin.ConnectionString;
        var isolated = new NpgsqlConnectionStringBuilder(source.ConnectionString) { Database = DatabaseName };
        _connectionString = isolated.ConnectionString;
        if (!TestDatabaseGuard.IsTestDatabase(_connectionString))
            throw new InvalidOperationException("Refusing to create a database without the required test-name guard.");

        var initialized = false;
        try
        {
            await CreateTemporaryDatabaseAsync();
            _databaseCreated = true;
            _contextFactory = CreateContextFactory(_connectionString);
            await using (var db = await _contextFactory.CreateDbContextAsync())
                await db.Database.MigrateAsync();
            await ResetAsync();

            _factory = CreateFactory();
            Client = _factory.CreateClient();
            using var probe = await Client.GetAsync("/api/v1/probe");
            probe.EnsureSuccessStatusCode();
            initialized = true;
        }
        finally
        {
            if (!initialized)
            {
                Client?.Dispose();
                if (_factory is not null)
                    await _factory.DisposeAsync();
                await DropTemporaryDatabaseAsync();
            }
        }
    }

    public TestApiFactory CreateFactory(bool injectWriteFailure = false) =>
        new(_connectionString ?? throw new InvalidOperationException("The test database fixture is not initialized."), injectWriteFailure);

    public async Task ResetAsync()
    {
        if (_contextFactory is null || _connectionString is null || !_databaseCreated || !TestDatabaseGuard.IsTestDatabase(_connectionString))
            throw new InvalidOperationException("Refusing to reset a database not verified as a created disposable test database.");
        await TestDataset.ResetAsync(_contextFactory, _connectionString);
    }

    public async Task<EquipmentBorrowingDbContext> CreateFreshContextAsync()
    {
        if (_contextFactory is null)
            throw new InvalidOperationException("The test database fixture is not initialized.");
        return await _contextFactory.CreateDbContextAsync();
    }

    public NpgsqlConnection CreateFreshConnection()
    {
        if (_connectionString is null || !_databaseCreated || !TestDatabaseGuard.IsTestDatabase(_connectionString))
            throw new InvalidOperationException("Refusing to connect to a database not verified as a created disposable test database.");
        return new NpgsqlConnection(_connectionString);
    }

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        if (_factory is not null)
            await _factory.DisposeAsync();
        await DropTemporaryDatabaseAsync();
    }

    private async Task CreateTemporaryDatabaseAsync()
    {
        try
        {
            await using var connection = new NpgsqlConnection(
                _adminConnectionString ?? throw new InvalidOperationException("The PostgreSQL admin connection is not initialized."));
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"CREATE DATABASE {DatabaseName}", connection);
            await command.ExecuteNonQueryAsync();
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            throw new InvalidOperationException(
                "Could not create the disposable PostgreSQL test database. Grant the configured PostgreSQL user CREATEDB permission; no application database was modified.",
                exception);
        }
    }

    private async Task DropTemporaryDatabaseAsync()
    {
        if (!_databaseCreated)
            return;

        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(
            _adminConnectionString ?? throw new InvalidOperationException("The PostgreSQL admin connection is not initialized."));
        await connection.OpenAsync();
        await using (var terminate = new NpgsqlCommand(
            "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @database AND pid <> pg_backend_pid()", connection))
        {
            terminate.Parameters.AddWithValue("database", DatabaseName);
            await terminate.ExecuteNonQueryAsync();
        }
        await using var drop = new NpgsqlCommand($"DROP DATABASE {DatabaseName}", connection);
        await drop.ExecuteNonQueryAsync();
        _databaseCreated = false;
    }

    private static IDbContextFactory<EquipmentBorrowingDbContext> CreateContextFactory(string connectionString)
    {
        var options = new DbContextOptionsBuilder<EquipmentBorrowingDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new TestContextFactory(options);
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(Directory.GetCurrentDirectory()); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "EquiBorrow.slnx")))
                return directory.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate EquiBorrow.slnx from the test working directory.");
    }

    private sealed class TestContextFactory(DbContextOptions<EquipmentBorrowingDbContext> options)
        : IDbContextFactory<EquipmentBorrowingDbContext>
    {
        public EquipmentBorrowingDbContext CreateDbContext() => new(options);
        public Task<EquipmentBorrowingDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }
}

public sealed class TestApiFactory(string connectionString, bool injectWriteFailure = false)
    : WebApplicationFactory<Program>
{
    private readonly FakeTimeProvider _clock = new(
        new DateTimeOffset(TestDatabaseFixture.Today.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Clock:FixedDate"] = TestDatabaseFixture.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            }));

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(_clock);

            var optionsBuilder = new DbContextOptionsBuilder<EquipmentBorrowingDbContext>()
                .UseNpgsql(connectionString);
            if (injectWriteFailure)
                optionsBuilder.AddInterceptors(new FaultInjectionInterceptor());

            services.RemoveAll<IDbContextFactory<EquipmentBorrowingDbContext>>();
            services.AddSingleton<IDbContextFactory<EquipmentBorrowingDbContext>>(
                new TestContextFactory(optionsBuilder.Options));
        });
    }

    private sealed class TestContextFactory(DbContextOptions<EquipmentBorrowingDbContext> options)
        : IDbContextFactory<EquipmentBorrowingDbContext>
    {
        public EquipmentBorrowingDbContext CreateDbContext() => new(options);

        public Task<EquipmentBorrowingDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(CreateDbContext());
        }
    }
}
