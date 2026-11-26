using System.Threading;
using System.Threading.Tasks;
using EquiBorrow.Application.Interfaces;
using EquiBorrow.Domain;

namespace EquiBorrow.Application.Services;

public sealed class GetStudentService
{
    private readonly IUnitOfWorkFactory _unitOfWorkFactory;
    public GetStudentService(IUnitOfWorkFactory unitOfWorkFactory) => _unitOfWorkFactory = unitOfWorkFactory;

    public async Task<OperationResult<Student>> ExecuteAsync(int studentId, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var unitOfWork = _unitOfWorkFactory.Create();
            var student = await unitOfWork.Students.GetByIdAsync(studentId, cancellationToken);
            return student is null
                ? OperationResult<Student>.NotFound("Student was not found.")
                : OperationResult<Student>.Succeeded(student, "Student loaded.");
        }
        catch (PersistenceFailureException)
        {
            return OperationResult<Student>.Failed("Could not load the student. Check the database connection and retry.");
        }
    }
}