using EquiBorrow.Domain;
using EquiBorrow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace EquiBorrow.Tests.Fixtures;

[CollectionDefinition("EquiBorrowDb", DisableParallelization = true)]
public sealed class EquiBorrowDbCollection : ICollectionFixture<EquiBorrowTestFixture>
{
}

public sealed record FixtureIds(
    int S1AdaId,
    int S2BenId,
    int S3CaraId,
    int S4DaniId,
    int E1CameraId,
    int E2LaptopId,
    int E3ProjectorId,
    int E4TabletId,
    int E5MicrophoneId,
    int E6TripodId,
    int E7SpeakerId,
    int ActiveE1BorrowingId,
    int ReturnedE3BorrowingId,
    int ActiveE4BorrowingId,
    int ActiveE5BorrowingId);

public sealed class EquiBorrowTestFixture : IAsyncLifetime
{
    public static readonly DateOnly FixedDate = new(2026, 11, 15);
    private static readonly SemaphoreSlim DbCreateLock = new(1, 1);
    private static readonly SemaphoreSlim ResetLock = new(1, 1);

    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private readonly string _testDatabaseName;

    public HttpClient Client { get; }
    public string TestConnectionString => _testConnectionString;

    public EquiBorrowTestFixture()
    {
        var baseCs = Environment.GetEnvironmentVariable("EQUIBORROW_TEST_CONNECTION")
            ?? "Host=localhost;Port=5432;Database=equiborrow;Username=postgres;Password=CHANGE_ME";

        var builder = new NpgsqlConnectionStringBuilder(baseCs);
        var originalDb = string.IsNullOrWhiteSpace(builder.Database) ? "equiborrow" : builder.Database;
        _testDatabaseName = originalDb.EndsWith("_lab6_test", StringComparison.OrdinalIgnoreCase)
            ? originalDb
            : $"{originalDb}_lab6_test";

        builder.Database = _testDatabaseName;
        _testConnectionString = builder.ToString();

        Environment.SetEnvironmentVariable("ConnectionStrings__EquiBorrow", _testConnectionString);
        Environment.SetEnvironmentVariable("Clock__FixedDate", FixedDate.ToString("yyyy-MM-dd"));

        var adminBuilder = new NpgsqlConnectionStringBuilder(_testConnectionString)
        {
            Database = "postgres"
        };
        _adminConnectionString = adminBuilder.ToString();

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseSetting("ConnectionStrings:EquiBorrow", _testConnectionString);
            webHost.UseSetting("Clock:FixedDate", FixedDate.ToString("yyyy-MM-dd"));
            webHost.ConfigureAppConfiguration((_, configBuilder) =>
            {
                configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:EquiBorrow"] = _testConnectionString,
                    ["Clock:FixedDate"] = FixedDate.ToString("yyyy-MM-dd")
                });
            });
        });

        Client = _factory.CreateClient();
    }

    public EquipmentBorrowingDbContext CreateFreshDbContext()
    {
        var options = new DbContextOptionsBuilder<EquipmentBorrowingDbContext>()
            .UseNpgsql(_testConnectionString)
            .Options;
        return new EquipmentBorrowingDbContext(options);
    }

    public async Task InitializeAsync()
    {
        await EnsureIsolatedDatabaseAsync();
        await using var db = CreateFreshDbContext();
        await db.Database.MigrateAsync();
        await ResetAndSeedAsync();
    }

    public async Task ResetAndSeedAsync()
    {
        await ResetLock.WaitAsync();
        try
        {
            await using var db = CreateFreshDbContext();
            await db.Database.ExecuteSqlRawAsync(
                """TRUNCATE TABLE "Borrowings", "Equipment", "Students" RESTART IDENTITY CASCADE;""");

            var s1 = new Student { StudentNumber = "ST-100", Name = "Ada", Contact = "ada@test.local", IsActive = true };
            var s2 = new Student { StudentNumber = "ST-200", Name = "Ben", Contact = "ben@test.local", IsActive = false };
            var s3 = new Student { StudentNumber = "ST-300", Name = "Cara", Contact = "cara@test.local", IsActive = true };
            var s4 = new Student { StudentNumber = "ST-400", Name = "Dani", Contact = "dani@test.local", IsActive = true };

            db.Students.AddRange(s1, s2, s3, s4);

            var e1 = new Equipment { Identifier = "EQ-001", Name = "Camera", Description = "DSLR Camera", IsAvailable = false };
            var e2 = new Equipment { Identifier = "EQ-002", Name = "Laptop", Description = "Lab Laptop", IsAvailable = true };
            var e3 = new Equipment { Identifier = "EQ-003", Name = "Projector", Description = "HDMI Projector", IsAvailable = true };
            var e4 = new Equipment { Identifier = "EQ-004", Name = "Tablet", Description = "Drawing Tablet", IsAvailable = false };
            var e5 = new Equipment { Identifier = "EQ-005", Name = "Microphone", Description = "USB Microphone", IsAvailable = false };
            var e6 = new Equipment { Identifier = "EQ-006", Name = "Tripod", Description = "Camera Tripod", IsAvailable = true };
            var e7 = new Equipment { Identifier = "EQ-007", Name = "Speaker", Description = "Portable Speaker", IsAvailable = true };

            db.Equipment.AddRange(e1, e2, e3, e4, e5, e6, e7);
            await db.SaveChangesAsync();

            var bE1 = new Borrowing
            {
                StudentId = s1.Id,
                EquipmentId = e1.Id,
                BorrowDate = FixedDate.AddDays(-9),
                ExpectedReturnDate = FixedDate.AddDays(-1),
                Status = BorrowingStatus.Active,
                ReturnDate = null
            };

            var bE3 = new Borrowing
            {
                StudentId = s1.Id,
                EquipmentId = e3.Id,
                BorrowDate = FixedDate.AddDays(-8),
                ExpectedReturnDate = FixedDate.AddDays(2),
                Status = BorrowingStatus.Returned,
                ReturnDate = FixedDate.AddDays(-2)
            };

            var bE4 = new Borrowing
            {
                StudentId = s3.Id,
                EquipmentId = e4.Id,
                BorrowDate = FixedDate.AddDays(-7),
                ExpectedReturnDate = FixedDate.AddDays(2),
                Status = BorrowingStatus.Active,
                ReturnDate = null
            };

            var bE5 = new Borrowing
            {
                StudentId = s3.Id,
                EquipmentId = e5.Id,
                BorrowDate = FixedDate.AddDays(-7),
                ExpectedReturnDate = FixedDate.AddDays(2),
                Status = BorrowingStatus.Active,
                ReturnDate = null
            };

            db.Borrowings.AddRange(bE1, bE3, bE4, bE5);
            await db.SaveChangesAsync();
        }
        finally
        {
            ResetLock.Release();
        }
    }

    public async Task<FixtureIds> GetSeededIdsAsync()
    {
        await ResetLock.WaitAsync();
        try
        {
            await using var db = CreateFreshDbContext();
            var students = await db.Students.ToDictionaryAsync(s => s.StudentNumber, s => s.Id);
            var equipment = await db.Equipment.ToDictionaryAsync(e => e.Identifier, e => e.Id);
            var borrowings = await db.Borrowings.ToListAsync();

            return new FixtureIds(
                students["ST-100"],
                students["ST-200"],
                students["ST-300"],
                students["ST-400"],
                equipment["EQ-001"],
                equipment["EQ-002"],
                equipment["EQ-003"],
                equipment["EQ-004"],
                equipment["EQ-005"],
                equipment["EQ-006"],
                equipment["EQ-007"],
                borrowings.Single(b => b.EquipmentId == equipment["EQ-001"] && b.Status == BorrowingStatus.Active).Id,
                borrowings.Single(b => b.EquipmentId == equipment["EQ-003"] && b.Status == BorrowingStatus.Returned).Id,
                borrowings.Single(b => b.EquipmentId == equipment["EQ-004"] && b.Status == BorrowingStatus.Active).Id,
                borrowings.Single(b => b.EquipmentId == equipment["EQ-005"] && b.Status == BorrowingStatus.Active).Id);
        }
        finally
        {
            ResetLock.Release();
        }
    }

    private async Task EnsureIsolatedDatabaseAsync()
    {
        await DbCreateLock.WaitAsync();
        try
        {
            await using var conn = new NpgsqlConnection(_adminConnectionString);
            await conn.OpenAsync();

            await using var checkCmd = new NpgsqlCommand(
                "SELECT 1 FROM pg_database WHERE datname = @dbName;", conn);
            checkCmd.Parameters.AddWithValue("dbName", _testDatabaseName);
            var exists = await checkCmd.ExecuteScalarAsync() is not null;

            if (!exists)
            {
                try
                {
                    await using var createCmd = new NpgsqlCommand(
                        $@"CREATE DATABASE ""{_testDatabaseName.Replace("\"", "\"\"")}"" ;", conn);
                    await createCmd.ExecuteNonQueryAsync();
                }
                catch (PostgresException ex) when (ex.SqlState is "23505" or "42P04")
                {
                    // Another concurrent test class already created the database.
                }
            }
        }
        finally
        {
            DbCreateLock.Release();
        }
    }

    public async Task DisposeAsync()
    {
        Client.Dispose();
        await _factory.DisposeAsync();
    }
}
