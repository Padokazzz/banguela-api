using Banguela.Api.Chat;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Banguela.Api.Middleware;

public sealed class SessionCapacityExceptionHandler(
    ILogger<SessionCapacityExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is not SessionCapacityException)
        {
            return false;
        }

        logger.LogWarning("Anonymous session capacity reached; request was rejected.");
        httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await httpContext.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = StatusCodes.Status503ServiceUnavailable,
            Title = "Service Unavailable",
            Detail = "Session capacity reached. Please try again later.",
            Instance = httpContext.Request.Path
        }, cancellationToken);
        return true;
    }
}
