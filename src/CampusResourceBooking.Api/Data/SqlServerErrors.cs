using Microsoft.Data.SqlClient;

namespace CampusResourceBooking.Api.Data;

internal static class SqlServerErrors
{
    public static bool ContainsSqlException(Exception error) => FindSqlException(error) is not null;

    public static bool IsLockFailure(Exception error) => FindSqlException(error)?.Number is 1205 or 1222;

    private static SqlException? FindSqlException(Exception error)
    {
        // EF Core can wrap a SQL failure in an InvalidOperationException.
        for (Exception? cause = error; cause is not null; cause = cause.InnerException)
        {
            if (cause is SqlException sqlError)
            {
                return sqlError;
            }
        }

        return null;
    }
}
