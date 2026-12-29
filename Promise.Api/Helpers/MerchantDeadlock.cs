using Microsoft.Data.SqlClient;

namespace Promise.Api.Helpers;

internal static class MerchantDeadlock
{
    private const int SqlDeadlockVictim = 1205;

    // EF wraps transient failures in InvalidOperationException: directly for queries, around DbUpdateException for saves.
    public static bool IsWrappedDeadlock(InvalidOperationException exception) =>
        exception.InnerException is SqlException { Number: SqlDeadlockVictim }
            or DbUpdateException { InnerException: SqlException { Number: SqlDeadlockVictim } };

    public static IResult Conflict(HttpContext context, string operation, Exception exception)
    {
        MainLogger.LogError("SQL deadlock in " + operation + ": " + exception);
        context.Response.StatusCode = StatusCodes.Status409Conflict;
        return Results.Json(new { success = false, error = "The request conflicted with another transaction. Please retry." });
    }
}
