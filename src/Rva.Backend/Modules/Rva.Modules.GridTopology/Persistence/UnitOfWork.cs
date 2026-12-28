using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rva.Modules.GridTopology.Contracts;
using Rva.SharedKernel.Results;

namespace Rva.Modules.GridTopology.Persistence;

/// <summary>
/// The only way GridTopology saves changes. Runs a command in one transaction that starts with its change context
/// (system actor and the given reason, D17), saves, and commits, so a change is written with its history and outbox
/// rows or not at all. Expected database outcomes (<see cref="DatabaseErrorClassifier"/>) come back as failures; a
/// constraint or trigger the database enforces and the domain missed is rethrown as a
/// <see cref="DatabaseValidationGapException"/>; any other exception rolls back and propagates.
/// </summary>
internal sealed partial class UnitOfWork(GridTopologyDbContext db, ChangeContextAccessor changeContext, ILogger<UnitOfWork> logger)
{
    /// <summary>Length of the history tables' change_reason column.</summary>
    public const int MaxChangeReasonLength = 255;

    private bool inTransaction;

    /// <summary>
    /// Runs <paramref name="work"/>, which loads and changes entities through the context, then saves and commits.
    /// A failure returned by <paramref name="work"/> rolls back and is returned unchanged.
    /// </summary>
    public async Task<Result> ExecuteAsync(string changeReason, Func<CancellationToken, Task<Result>> work, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(changeReason) || changeReason.Length > MaxChangeReasonLength)
            return Error.Validation(GridTopologyErrors.ChangeReasonInvalid, $"A change needs a reason of 1 to {MaxChangeReasonLength} characters.");

        changeContext.Current = ChangeContext.System(changeReason);
        // One transaction id for every row a command writes, so its outbox row carries the same xmin as the change: an
        // automatic savepoint per save would give each save its own subtransaction id. A failure rolls back the whole
        // transaction anyway, so nothing needs a savepoint.
        db.Database.AutoSavepointsEnabled = false;
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            inTransaction = true;
            var result = await work(cancellationToken);
            if (result.IsFailure)
            {
                db.ChangeTracker.Clear();
                return result;   // disposing the transaction rolls it back
            }

            await SaveAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return Result.Success();
        }
        catch (Exception ex) when (DatabaseErrorClassifier.ClassifyExpected(ex) is { } error)
        {
            db.ChangeTracker.Clear();
            LogExpectedFailure(error.Code, changeReason);
            return error;
        }
        catch (Exception ex) when (DatabaseErrorClassifier.IsValidationGap(ex) is { } rejection)
        {
            // Not logged here: the host logs the one Error entry for the request (plan p1-s01, section 4, U3).
            db.ChangeTracker.Clear();
            throw new DatabaseValidationGapException(rejection, ex);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();
            LogCancelled(changeReason);
            throw;
        }
        finally
        {
            inTransaction = false;
            changeContext.Current = null;
        }
    }

    /// <summary>
    /// Saves the changes made so far inside the running <see cref="ExecuteAsync"/>, in its transaction, so the work can
    /// read values the database generates (an identity key) before it writes what depends on them (an outbox event
    /// carrying the new asset's id). Nothing is committed until the work returns. Throws outside a unit of work.
    /// </summary>
    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (!inTransaction)
            throw new InvalidOperationException("UnitOfWork.SaveAsync runs only inside UnitOfWork.ExecuteAsync.");

        db.SaveAllowed = true;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            db.SaveAllowed = false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "GridTopology change '{ChangeReason}' was rejected: {ErrorCode}")]
    private partial void LogExpectedFailure(string errorCode, string changeReason);

    [LoggerMessage(Level = LogLevel.Information, Message = "GridTopology change '{ChangeReason}' was cancelled by the caller; nothing was committed")]
    private partial void LogCancelled(string changeReason);
}
