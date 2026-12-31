using System.Data.Common;
using System.Text.Json;

namespace Promise.Api.Helpers;

internal static class MarketplaceRequestRunner
{
    // Common part of every marketplace endpoint: read body, check the token, load the user, handle errors
    public static async Task<IResult> Run<T>(HttpContext context, string? jwtSecret, string operation,
        Func<T, User, PromiseDb, Task<IResult>> action) where T : MarketplaceRequest
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            if (jwtSecret is null)
            {
                MainLogger.LogError("No secret provided for JWT");
                return Error(context, StatusCodes.Status500InternalServerError, "Server error... Please try again later.");
            }

            var request = await context.Request.ReadFromJsonAsync<T>().ConfigureAwait(false);
            if (request?.User?.Login is null)
            {
                return Error(context, StatusCodes.Status400BadRequest, "No data or wrong data provided.");
            }

            var jwt = context.Request.Headers[Security.AuthorizationHttpHeader].ToString();
            if (!Security.ValidateBearerAccessToken(jwt, request.User.Login, jwtSecret))
            {
                return Error(context, StatusCodes.Status401Unauthorized, "Your session is expired or invalid, please sign in again.");
            }

            var db = context.RequestServices.GetRequiredService<PromiseDb>();
            var user = await db.Users.FirstOrDefaultAsync(u => u.Login == request.User.Login).ConfigureAwait(false);
            if (user is null)
            {
                return Error(context, StatusCodes.Status404NotFound, "User not found.");
            }

            return await action(request, user, db).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            MainLogger.LogError("Bad JSON in " + operation + ": " + ex.Message);
            return Error(context, StatusCodes.Status400BadRequest, "No data or wrong data provided.");
        }
        catch (InvalidOperationException ex) when (MerchantDeadlock.IsWrappedDeadlock(ex))
        {
            return MerchantDeadlock.Conflict(context, operation, ex);
        }
        catch (DbUpdateException ex)
        {
            MainLogger.LogError("Database update failed in " + operation + ": " + ex);
            return Error(context, StatusCodes.Status500InternalServerError, "Server error... Please try again later.");
        }
        catch (DbException ex)
        {
            MainLogger.LogError("Error in " + operation + ": " + ex);
            return Error(context, StatusCodes.Status500InternalServerError, "Server error... Please try again later.");
        }
    }

    public static IResult Error(HttpContext context, int statusCode, string error)
    {
        context.Response.StatusCode = statusCode;
        return Results.Json(new { success = false, error });
    }
}
