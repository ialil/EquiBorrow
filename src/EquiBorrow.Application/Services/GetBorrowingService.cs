using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EquiBorrow.Application.Interfaces;

namespace EquiBorrow.Application.Services;

public sealed class GetBorrowingService(IUnitOfWorkFactory unitOfWorkFactory)
{
    public async Task<OperationResult<BorrowingDetails>> ExecuteAsync(int borrowingId, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var unitOfWork = unitOfWorkFactory.Create();
            var borrowings = await unitOfWork.Borrowings.QueryDetailsAsync(new BorrowingQuery(), cancellationToken);
            var borrowing = borrowings.FirstOrDefault(item => item.BorrowingId == borrowingId);
            return borrowing is null
                ? OperationResult<BorrowingDetails>.Stale("Borrowing was not found.", ResultKind.NotFound)
                : OperationResult<BorrowingDetails>.Succeeded(borrowing, "Borrowing loaded.");
        }
        catch (PersistenceFailureException)
        {
            return OperationResult<BorrowingDetails>.Failed("Could not load the borrowing. Check the database connection and retry.");
        }
    }
}
