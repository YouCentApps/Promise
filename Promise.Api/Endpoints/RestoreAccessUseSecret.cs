using System.Data;
using System.Data.Common;

namespace Promise.Api.Endpoints;

internal static class RestoreAccessUseSecret
{
    private const int MaximumAttempts = 3;
    private static readonly TimeSpan AttemptWindow = TimeSpan.FromMinutes(10);
    public static async Task<IResult> Run(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            using var db = context.RequestServices.GetRequiredService<PromiseDb>();
            var request = await context.Request.ReadFromJsonAsync<RestoreAccessInfo>().ConfigureAwait(false);

            if (request is null || string.IsNullOrEmpty(request.Username) || string.IsNullOrEmpty(request.UseData))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return Results.Json(new { success = false, error = "Username and secret word are required." });
            }

            var user = await db.Users.FirstOrDefaultAsync(u => u.Login == request.Username).ConfigureAwait(false);
            if (user is null)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Results.Json(new { success = false, error = "User not found." });
            }

            using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable).ConfigureAwait(false);
            var personalData = await db.PersonalData.FirstOrDefaultAsync(pd => pd.UserId == user.Id).ConfigureAwait(false);
            if (personalData is null || string.IsNullOrEmpty(personalData.SecretHash))
            {
                return Results.Json(new { success = false, error = "Sorry, you did not save a secret word before." });
            }

            var accessRestore = await db.Set<AccessRestore>().FirstOrDefaultAsync(ar => ar.UserId == user.Id).ConfigureAwait(false);
            var now = DateTime.UtcNow;
            if (accessRestore is not null && accessRestore.UseSecretTryNumber >= MaximumAttempts &&
                accessRestore.UseSecretTryDate.HasValue && accessRestore.UseSecretTryDate.Value > now - AttemptWindow)
            {
                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                return Results.Json(new { success = false, error = "Too many attempts. Please try again later or use another recovery method." });
            }

            var secretHash = Security.GetHash(request.UseData + personalData.Salt);
            if (secretHash != personalData.SecretHash)
            {
                if (accessRestore is null)
                {
                    accessRestore = new AccessRestore { UserId = user.Id };
                    db.Set<AccessRestore>().Add(accessRestore);
                }
                if (!accessRestore.UseSecretTryDate.HasValue || accessRestore.UseSecretTryDate.Value <= now - AttemptWindow)
                {
                    accessRestore.UseSecretTryNumber = 0;
                }
                accessRestore.UseSecretTryNumber++;
                accessRestore.UseSecretTryDate = now;
                await db.SaveChangesAsync().ConfigureAwait(false);
                await transaction.CommitAsync().ConfigureAwait(false);
                if (accessRestore.UseSecretTryNumber >= MaximumAttempts)
                {
                    context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                    return Results.Json(new { success = false, error = "Too many attempts. Please try again later or use another recovery method." });
                }
                return Results.Json(new { success = false, error = "Incorrect secret word." });
            }

            var newPassword = Security.GenerateTemporaryPassword();
            var newPasswordHash = Security.GetPasswordHash(newPassword, user.Salt!);
            user.Password = newPasswordHash;

            if (accessRestore != null)
            {
                accessRestore.UseSecretTryNumber = 0;
                accessRestore.UseEmailTryNumber = 0;
                accessRestore.UseTelTryNumber = 0;
                accessRestore.UseSecretTryDate = null;
                accessRestore.UseEmailTryDate = null;
                accessRestore.UseTelTryDate = null;
                db.Set<AccessRestore>().Update(accessRestore);
            }

            db.Users.Update(user);
            await db.SaveChangesAsync().ConfigureAwait(false);
            await transaction.CommitAsync().ConfigureAwait(false);

            return Results.Json(new { success = true, newPassword });
        }
        catch (InvalidOperationException ex) when (ex.InnerException is DbUpdateException { InnerException: Microsoft.Data.SqlClient.SqlException { Number: 1205 } } or Microsoft.Data.SqlClient.SqlException { Number: 1205 })
        {
            MainLogger.LogError("Concurrent secret recovery attempt was rolled back: " + ex.Message);
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            return Results.Json(new { success = false, error = "The recovery attempt conflicted with another operation. Please try again." });
        }
        catch (DbUpdateException ex)
        {
            MainLogger.LogError($"An error occurred while restoring access. Exception: {ex.Message}");
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            return Results.Json(new { success = false, error = "Something went wrong. Please try again later." });
        }
        catch (DbException ex)
        {
            MainLogger.LogError($"An error occurred while restoring access. Exception: {ex.Message}");
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            return Results.Json(new { success = false, error = "Something went wrong. Please try again later." });
        }
    }



}


