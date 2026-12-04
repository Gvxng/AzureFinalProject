using System.Data;
using Microsoft.EntityFrameworkCore.Storage;

namespace CampusResourceBooking.Api.Data;

internal static class SqlApplicationLock
{
    public static async Task<bool> TryAcquireAsync(
        IDbContextTransaction transaction, string resourceKey, int waitMilliseconds, CancellationToken cancellationToken)
    {
        var sqlTransaction = transaction.GetDbTransaction();
        await using var command = sqlTransaction.Connection!.CreateCommand();
        command.Transaction = sqlTransaction;
        command.CommandText = """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock
                @Resource = @resourceKey,
                @LockMode = 'Exclusive',
                @LockOwner = 'Transaction',
                @LockTimeout = @waitMilliseconds;
            SELECT @result;
            """;

        var key = command.CreateParameter();
        key.ParameterName = "@resourceKey";
        key.DbType = DbType.String;
        key.Size = 255;
        key.Value = resourceKey;
        command.Parameters.Add(key);

        var timeout = command.CreateParameter();
        timeout.ParameterName = "@waitMilliseconds";
        timeout.DbType = DbType.Int32;
        timeout.Value = waitMilliseconds;
        command.Parameters.Add(timeout);

        var result = await command.ExecuteScalarAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return result is int code
            ? code switch
            {
                0 or 1 => true,
                -1 or -3 => false,
                _ => throw new InvalidOperationException(
                    $"Could not acquire the SQL application lock. SQL return code: {code}.")
            }
            : throw new InvalidOperationException("SQL Server did not return the SQL application lock result.");
    }
}
