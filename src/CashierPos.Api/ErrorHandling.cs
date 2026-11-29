using CashierPos.Domain.Common;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace CashierPos.Api;

/// <summary>
/// Turns business-rule failures into RFC 7807 problem responses whose title is in the caller's language
/// (Accept-Language or ?culture=ar). The stable error code is returned in "code" for the POS client.
/// </summary>
public sealed class DomainExceptionHandler(IStringLocalizer<SharedResource> localizer, IProblemDetailsService problems) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var (status, code, args) = exception switch
        {
            DomainException e => (StatusFor(e.Code), e.Code, e.Args),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, ErrorCodes.Concurrency, Array.Empty<object>()),
            _ => (0, "", Array.Empty<object>()),
        };
        if (status == 0) return false;

        context.Response.StatusCode = status;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            Exception = exception,
            ProblemDetails =
            {
                Status = status,
                Title = localizer[code, args].Value,
                Type = code,
                Extensions = { ["code"] = code },
            },
        });
    }

    private static int StatusFor(string code) => code switch
    {
        ErrorCodes.NotFound or ErrorCodes.ProductNotFound => StatusCodes.Status404NotFound,
        ErrorCodes.InvalidCredentials => StatusCodes.Status401Unauthorized,
        ErrorCodes.ManagerApprovalRequired => StatusCodes.Status403Forbidden,
        ErrorCodes.DuplicateBarcode or ErrorCodes.DuplicateSku or ErrorCodes.DuplicateName
            or ErrorCodes.ShiftAlreadyOpen or ErrorCodes.TableNotAvailable or ErrorCodes.OrderAlreadyPaid => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status400BadRequest,
    };
}
