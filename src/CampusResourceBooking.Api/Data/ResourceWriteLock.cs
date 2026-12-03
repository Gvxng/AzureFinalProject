using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore.Storage;

namespace CampusResourceBooking.Api.Data;

internal static class ResourceWriteLock
{
    public static async Task<bool> TryAcquireAsync(
        IDbContextTransaction transaction, int resourceId, CancellationToken cancellationToken)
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
                @LockTimeout = 5000;
            SELECT @result;
            """;

        var key = command.CreateParameter();
        key.ParameterName = "@resourceKey";
        key.DbType = DbType.String;
        key.Size = 255;
        key.Value = FormattableString.Invariant($"CampusResourceBooking:Resource:{resourceId}");
        command.Parameters.Add(key);

        var result = await command.ExecuteScalarAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return result is int code
            ? code switch
            {
                0 or 1 => true,
                -1 or -3 => false,
                _ => throw new InvalidOperationException(
                    $"Could not acquire a booking resource lock. SQL return code: {code.ToString(CultureInfo.InvariantCulture)}.")
            }
            : throw new InvalidOperationException("SQL Server did not return a booking resource lock result.");
    }
}
