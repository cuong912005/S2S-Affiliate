using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using S2S.Contracts.Common;
using S2S.SharedKernel.Exceptions;

namespace S2S.Infrastructure.Middleware;

public sealed class ExceptionHandlingMiddleware(
    RequestDelegate next,
    ILogger<ExceptionHandlingMiddleware> logger)
{
    // Giữ mã lỗi nghiệp vụ nhưng che chi tiết lỗi hệ thống trước khi trả ra ngoài.
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (DomainException ex)
        {
            logger.LogWarning(ex, "Business error {Code}.", ex.Code);
            await WriteErrorAsync(context, ex.StatusCode, ex.Code, ex.Message);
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

        var correlationId = context.Items.TryGetValue(CorrelationIdMiddleware.ItemName, out var value)
            ? value?.ToString()
            : null;
        var response = ApiResponse<object>.Fail(code, message, correlationId);
        await context.Response.WriteAsJsonAsync(response);
    }
}
