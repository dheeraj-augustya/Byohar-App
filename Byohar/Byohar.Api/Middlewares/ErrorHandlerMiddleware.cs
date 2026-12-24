using System.Text.Json;
using Byohar.Shared.Wrapper;

namespace Byohar.Api.Middlewares;

/// <summary>
/// The last stop for errors nobody handled: writes them to the log and answers in the same shape as every
/// other endpoint ({ succeeded, messages }). Details never leave the server.
/// </summary>
public class ErrorHandlerMiddleware(RequestDelegate next, ILogger<ErrorHandlerMiddleware> log)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The caller left (closed the app, lost signal): nobody to answer, nothing went wrong.
        }
        catch (BadHttpRequestException ex) when (!context.Response.HasStarted)
        {
            log.LogWarning(ex, "Unreadable request to {Path}", context.Request.Path);
            await AnswerAsync(context, ex.StatusCode, "The request could not be read.");
        }
        catch (Exception ex) when (!context.Response.HasStarted)
        {
            log.LogError(ex, "{Method} {Path} failed", context.Request.Method, context.Request.Path);
            await AnswerAsync(context, StatusCodes.Status500InternalServerError, "Something went wrong");
        }
    }

    private static Task AnswerAsync(HttpContext context, int status, string message)
    {
        context.Response.Clear();
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(Result.Fail(message), JsonSerializerOptions.Web);
    }
}
