using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EquiBorrow.Application.Interfaces;
using EquiBorrow.Domain;
using EquiBorrow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EquiBorrow.Infrastructure.Repositories;

public sealed class EfStudentRepository : IStudentRepository
{
    private readonly EquipmentBorrowingDbContext _db;

    public EfStudentRepository(EquipmentBorrowingDbContext db) => _db = db;

    public Task<IReadOnlyList<Student>> GetAllAsync(CancellationToken cancellationToken = default) =>
        EfPersistenceExecutor.ExecuteAsync<IReadOnlyList<Student>>(async () =>
            await _db.Students.AsNoTracking().OrderBy(student => student.Name).ToListAsync(cancellationToken));

    public Task<Student?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        EfPersistenceExecutor.ExecuteAsync(() =>
            _db.Students.AsNoTracking().SingleOrDefaultAsync(student => student.Id == id, cancellationToken));

    public async Task<Student?> GetByIdForUpdateAsync(int id, CancellationToken cancellationToken = default)
    {
        var students = await EfPersistenceExecutor.ExecuteAsync<IReadOnlyList<Student>>(async () =>
            await _db.Students
                .FromSqlInterpolated($"SELECT *, xmin FROM \"Students\" WHERE \"Id\" = {id} FOR UPDATE")
                .ToListAsync(cancellationToken));
        return students.SingleOrDefault();
    }

    public Task<bool> ExistsByNumberAsync(string number, int? excludeId = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(number);
        var normalizedNumber = number.Trim().ToLowerInvariant();
        var students = _db.Students.AsNoTracking().Where(student => student.StudentNumber.Trim().ToLower() == normalizedNumber);
        if (excludeId.HasValue)
            students = students.Where(student => student.Id != excludeId.Value);
        return EfPersistenceExecutor.ExecuteAsync(() => students.AnyAsync(cancellationToken));
    }

    public void Add(Student student, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _db.Students.Add(student);
    }

}
