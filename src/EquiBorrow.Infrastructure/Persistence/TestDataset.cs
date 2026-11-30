using EquiBorrow.Domain;
using Microsoft.EntityFrameworkCore;

namespace EquiBorrow.Infrastructure.Persistence;

/// <summary>
/// The instructor's controlled dataset (Lab 5, Section 3). Replaces ALL rows, so it refuses to run
/// unless the database name contains "test".
/// </summary>
public static class TestDataset
{
    public static async Task ResetAsync(
        IDbContextFactory<EquipmentBorrowingDbContext> factory,
        string connectionString,
        CancellationToken cancellationToken = default)
    {
        if (!TestDatabaseGuard.IsTestDatabase(connectionString))
            throw new InvalidOperationException("Refusing to reset: the database name must contain 'test'.");

        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await db.Database.MigrateAsync(cancellationToken);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        await db.Database.ExecuteSqlRawAsync(
            "TRUNCATE TABLE \"Borrowings\", \"Students\", \"Equipment\" RESTART IDENTITY CASCADE", cancellationToken);

        var s1 = new Student { StudentNumber = "ST-100", Name = "Ada Cruz", IsActive = true };
        var s2 = new Student { StudentNumber = "ST-200", Name = "Ben Diaz", IsActive = false };
        var s3 = new Student { StudentNumber = "ST-300", Name = "Cara Lim", IsActive = true };
        var s4 = new Student { StudentNumber = "ST-400", Name = "Dani Ong", IsActive = true };

        var e1 = new Equipment { Identifier = "EQ-001", Name = "Camera", IsAvailable = false };
        var e2 = new Equipment { Identifier = "EQ-002", Name = "Laptop", IsAvailable = true };
        var e3 = new Equipment { Identifier = "EQ-003", Name = "Projector", IsAvailable = true };
        var e4 = new Equipment { Identifier = "EQ-004", Name = "Tablet", IsAvailable = false };
        var e5 = new Equipment { Identifier = "EQ-005", Name = "Microphone", IsAvailable = false };
        var e6 = new Equipment { Identifier = "EQ-006", Name = "Tripod", IsAvailable = true };
        var e7 = new Equipment { Identifier = "EQ-007", Name = "Speaker", IsAvailable = true };

        db.Students.AddRange(s1, s2, s3, s4);
        db.Equipment.AddRange(e1, e2, e3, e4, e5, e6, e7);
        await db.SaveChangesAsync(cancellationToken);

        var today = new DateOnly(2026, 11, 30);

        var b1 = new Borrowing(0, s1.Id, e1.Id, today.AddDays(-9), today.AddDays(-1));
        var b2 = new Borrowing(0, s1.Id, e3.Id, today.AddDays(-8), today.AddDays(2));
        b2.MarkAsReturned(today.AddDays(-2));
        var b3 = new Borrowing(0, s3.Id, e4.Id, today.AddDays(-7), today.AddDays(2));
        var b4 = new Borrowing(0, s3.Id, e5.Id, today.AddDays(-7), today.AddDays(2));
        db.Borrowings.AddRange(b1, b2, b3, b4);
        await db.SaveChangesAsync(cancellationToken);

        await tx.CommitAsync(cancellationToken);
    }
}
