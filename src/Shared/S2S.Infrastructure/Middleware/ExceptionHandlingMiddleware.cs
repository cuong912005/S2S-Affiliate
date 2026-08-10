using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using S2S.Contracts.Common;
using S2S.SharedKernel.Exceptions;

namespace S2S.Infrastructure.Middleware;

public sealed class ExceptionHandlingMiddleware(
    RequestDelegate next,
    ILogger<ExceptionHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (DomainException ex)
        {
            logger.LogWarning(ex, "Business error {Code}.", ex.Code);
            await WriteErrorAsync(context, StatusCodes.Status400BadRequest, ex.Code, ex.Message);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled error.");
            await WriteErrorAsync(context, StatusCodes.Status500InternalServerError, "system_error", "He thong dang gap loi, vui long thu lai sau.");
        }
    }

    private static async Task WriteErrorAsync(HttpContext context, int statusCode, string code, string message)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json";

        var response = ApiResponse<object>.Fail(code, message);
        await context.Response.WriteAsJsonAsync(response);
    }
}
