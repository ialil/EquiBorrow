using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EquiBorrow.Api;

/// <summary>
/// Test-only fault seam for T05/T08. Enabled with Fault:Mode=AfterWriteBeforeCommit, and only on a
/// database whose name contains "test". It fails every transaction just before COMMIT, after its
/// INSERT/UPDATE commands were already sent, so PostgreSQL must roll everything back.
/// </summary>
public sealed class FaultInjectionInterceptor : DbTransactionInterceptor
{
    private static InvalidOperationException Fault()
    {
        Console.Error.WriteLine("FAULT INJECTION: writes were sent inside the open transaction; failing before COMMIT.");
        return new InvalidOperationException("Injected test failure after the writes and before COMMIT.");
    }

    public override InterceptionResult TransactionCommitting(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result)
        => throw Fault();

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result,
        CancellationToken cancellationToken = default)
        => throw Fault();
}
