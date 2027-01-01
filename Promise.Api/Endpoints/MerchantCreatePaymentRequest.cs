using System.Data;
using System.Data.Common;

namespace Promise.Api.Endpoints;

internal static class MerchantCreatePaymentRequest
{
    private const byte TypeOneTime = 1;
    private const byte TypeSubscription = 2;
    private const byte StatusPending = 1;

    public static async Task<IResult> Run(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            var request = await context.Request.ReadFromJsonAsync<CreatePaymentRequestInput>().ConfigureAwait(false);
            if (request?.Auth is null || request.AmountCents < 1 || (request.TypeId != TypeOneTime && request.TypeId != TypeSubscription))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return Results.Json(new { success = false, error = "No data or wrong data provided." });
            }
            if (request.TypeId == TypeSubscription && (request.IntervalDays is null || request.IntervalDays < 1 || request.IntervalDays > 36500))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return Results.Json(new { success = false, error = "Subscription requires IntervalDays between 1 and 36500." });
            }

            request.ExpiresDate = request.ExpiresDate is { } expires ? UtcTimestamp.Normalize(expires) : null;
            request.SubscriptionExpiresDate = request.SubscriptionExpiresDate is { } subscriptionExpires ? UtcTimestamp.Normalize(subscriptionExpires) : null;

            if (request.Description?.Length > 247 || request.CallbackUrl?.OriginalString.Length > 512 ||
                request.ExpiresDate <= DateTime.UtcNow || request.SubscriptionExpiresDate <= DateTime.UtcNow ||
                (request.TypeId == TypeOneTime && (request.IntervalDays is not null || request.SubscriptionExpiresDate is not null)))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return Results.Json(new { success = false, error = "Invalid payment request details." });
            }

            using var db = context.RequestServices.GetRequiredService<PromiseDb>();
            using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable).ConfigureAwait(false);
            var merchant = MerchantAuth.Authenticate(db, request.Auth, context.RequestServices.GetRequiredService<IConfiguration>());
            if (merchant is null)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Results.Json(new { success = false, error = "Invalid merchant credentials." });
            }

            var token = MerchantAuth.GenerateCredential();

            var paymentRequest = new MerchantPaymentRequest
            {
                Token = token,
                MerchantId = merchant.UserId,
                AmountCents = request.AmountCents,
                Description = request.Description,
                TypeId = request.TypeId,
                StatusId = StatusPending,
                CallbackUrl = request.CallbackUrl,
                CreatedDate = DateTime.UtcNow,
                ExpiresDate = request.ExpiresDate,
                IntervalDays = request.IntervalDays,
                SubscriptionExpiresDate = request.SubscriptionExpiresDate
            };

            db.MerchantPaymentRequests.Add(paymentRequest);
            await db.SaveChangesAsync().ConfigureAwait(false);

            await transaction.CommitAsync().ConfigureAwait(false);
            return Results.Json(new ApiResponsePaymentRequest
            {
                Success = true,
                Id = paymentRequest.Id,
                Token = token,
                PaymentUrl = new Uri("/pay/" + token, UriKind.Relative),
                AmountCents = paymentRequest.AmountCents,
                Description = paymentRequest.Description,
                TypeId = paymentRequest.TypeId,
                StatusId = paymentRequest.StatusId,
                CreatedDate = paymentRequest.CreatedDate,
                ExpiresDate = paymentRequest.ExpiresDate,
                IntervalDays = paymentRequest.IntervalDays,
                SubscriptionExpiresDate = paymentRequest.SubscriptionExpiresDate
            });
        }
        catch (InvalidOperationException ex) when (MerchantDeadlock.IsWrappedDeadlock(ex))
        {
            return MerchantDeadlock.Conflict(context, "MerchantCreatePaymentRequest", ex);
        }
        catch (DbUpdateException ex)
        {
            MainLogger.LogError("Merchant database update failed: " + ex.Message);
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            return Results.Json(new { success = false, error = "Server error..." });
        }
        catch (DbException ex)
        {
            MainLogger.LogError("Error in MerchantCreatePaymentRequest: " + ex);
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            return Results.Json(new { success = false, error = "Server error..." });
        }
    }
}
