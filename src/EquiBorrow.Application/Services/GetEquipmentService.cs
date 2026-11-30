using System.Threading;
using System.Threading.Tasks;
using EquiBorrow.Application.Interfaces;
using EquiBorrow.Domain;

namespace EquiBorrow.Application.Services;

public sealed class GetEquipmentService(IUnitOfWorkFactory unitOfWorkFactory)
{
    public async Task<OperationResult<Equipment>> ExecuteAsync(int equipmentId, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var unitOfWork = unitOfWorkFactory.Create();
            var equipment = await unitOfWork.Equipment.GetByIdAsync(equipmentId, cancellationToken);
            return equipment is null
                ? OperationResult<Equipment>.Stale("Equipment was not found.", ResultKind.NotFound)
                : OperationResult<Equipment>.Succeeded(equipment, "Equipment loaded.");
        }
        catch (PersistenceFailureException)
        {
            return OperationResult<Equipment>.Failed("Could not load equipment. Check the database connection and retry.");
        }
    }
}
