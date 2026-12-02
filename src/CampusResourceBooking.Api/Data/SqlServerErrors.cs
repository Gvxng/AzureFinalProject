using Microsoft.Data.SqlClient;

namespace CampusResourceBooking.Api.Data;

internal static class SqlServerErrors
{
    public static bool ContainsSqlException(Exception error)
    {
        // EF Core can wrap a SQL failure in an InvalidOperationException.
        for (Exception? cause = error; cause is not null; cause = cause.InnerException)
        {
            if (cause is SqlException)
            {
                return true;
            }
        }

        return false;
    }
}
