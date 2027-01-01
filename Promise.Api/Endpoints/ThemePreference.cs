using System.Data.Common;
using System.Text.Json;

namespace Promise.Api.Endpoints;

internal static class ThemePreference
{
    public static async Task<IResult> Run(HttpContext context, string? jwtSecret, bool update)
    {
        try
        {
            var request = await context.Request.ReadFromJsonAsync<ThemePreferenceRequest>().ConfigureAwait(false);
            if (request is null || string.IsNullOrWhiteSpace(request.Login) || (update && request.IsDarkTheme is null))
                return Results.Json(new { success = false, error = "Invalid theme preference request." }, statusCode: StatusCodes.Status400BadRequest);
            if (string.IsNullOrEmpty(jwtSecret))
            {
                MainLogger.LogError("No secret provided for theme preference JWT validation.");
                return Results.Json(new { success = false, error = "Server error." }, statusCode: StatusCodes.Status500InternalServerError);
            }
            var token = context.Request.Headers[Security.AuthorizationHttpHeader].ToString();
            if (!Security.ValidateBearerAccessToken(token, request.Login, jwtSecret))
                return Results.Json(new { success = false, error = "Your session is expired or invalid." }, statusCode: StatusCodes.Status401Unauthorized);

            var db = context.RequestServices.GetRequiredService<PromiseDb>();
            var settings = await (from user in db.Users join setting in db.UserSettings on user.Id equals setting.UserId
                                  where user.Login == request.Login select setting).FirstOrDefaultAsync().ConfigureAwait(false);
            if (settings is null)
                return Results.Json(new { success = false, error = "User settings not found." }, statusCode: StatusCodes.Status404NotFound);
            if (update)
            {
                settings.IsDarkTheme = request.IsDarkTheme!.Value;
                await db.SaveChangesAsync().ConfigureAwait(false);
            }
            return Results.Json(new ThemePreferenceResponse { Success = true, IsDarkTheme = settings.IsDarkTheme });
        }
        catch (JsonException ex)
        {
            MainLogger.LogError("Invalid theme preference JSON: " + ex.Message);
            return Results.Json(new { success = false, error = "Invalid theme preference request." }, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (DbUpdateException ex)
        {
            MainLogger.LogError("Could not save theme preference: " + ex);
            return Results.Json(new { success = false, error = "Could not save theme preference." }, statusCode: StatusCodes.Status500InternalServerError);
        }
        catch (DbException ex)
        {
            MainLogger.LogError("Could not load theme preference: " + ex);
            return Results.Json(new { success = false, error = "Could not load theme preference." }, statusCode: StatusCodes.Status500InternalServerError);
        }
    }
}
