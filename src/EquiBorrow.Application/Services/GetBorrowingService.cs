using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EquiBorrow.Application.Interfaces;

namespace EquiBorrow.Application.Services;

public sealed class GetBorrowingService
{
    private readonly IUnitOfWorkFactory _unitOfWorkFactory;
    public GetBorrowingService(IUnitOfWorkFactory unitOfWorkFactory) => _unitOfWorkFactory = unitOfWorkFactory;

    public async Task<OperationResult<BorrowingDetails>> ExecuteAsync(int borrowingId, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var unitOfWork = _unitOfWorkFactory.Create();
            var borrowing = await unitOfWork.Borrowings.GetByIdForUpdateAsync(borrowingId, cancellationToken);

            BorrowingDetails? details = null;
            if (borrowing is not null)
            {
                var history = await unitOfWork.Borrowings.GetHistoryByStudentAsync(borrowing.StudentId, cancellationToken);
                details = history.FirstOrDefault(row => row.BorrowingId == borrowingId);
            }

            return details is null
                ? OperationResult<BorrowingDetails>.NotFound("Borrowing was not found.")
                : OperationResult<BorrowingDetails>.Succeeded(details, "Borrowing loaded.");
        }
        catch (PersistenceFailureException)
        {
            return OperationResult<BorrowingDetails>.Failed("Could not load the borrowing. Check the database connection and retry.");
        }
    }
}