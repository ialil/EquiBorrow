using System.Threading;
using System.Threading.Tasks;
using EquiBorrow.Application.Interfaces;
using EquiBorrow.Domain;

namespace EquiBorrow.Application.Services;

public sealed class GetEquipmentService
{
    private readonly IUnitOfWorkFactory _unitOfWorkFactory;
    public GetEquipmentService(IUnitOfWorkFactory unitOfWorkFactory) => _unitOfWorkFactory = unitOfWorkFactory;

    public async Task<OperationResult<Equipment>> ExecuteAsync(int equipmentId, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var unitOfWork = _unitOfWorkFactory.Create();
            var equipment = await unitOfWork.Equipment.GetByIdAsync(equipmentId, cancellationToken);
            return equipment is null
                ? OperationResult<Equipment>.NotFound("Equipment was not found.")
                : OperationResult<Equipment>.Succeeded(equipment, "Equipment loaded.");
        }
        catch (PersistenceFailureException)
        {
            return OperationResult<Equipment>.Failed("Could not load the equipment. Check the database connection and retry.");
        }
    }
}