using Byohar.Api.Extensions;
using Byohar.Api.Middlewares;
using Byohar.Application.Configurations;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Byohar.Tests;

public class HardeningTests
{
    private static async Task<(int Status, string Body)> Run(RequestDelegate next)
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        await new ErrorHandlerMiddleware(next, NullLogger<ErrorHandlerMiddleware>.Instance).InvokeAsync(context);
        context.Response.Body.Position = 0;
        return (context.Response.StatusCode, await new StreamReader(context.Response.Body).ReadToEndAsync());
    }

    [Fact]
    public async Task An_unexpected_error_answers_500_without_its_details()
    {
        var (status, body) = await Run(_ => throw new InvalidOperationException("Server=db;Password=hunter2"));
        Assert.Equal(500, status);
        Assert.Contains("\"succeeded\":false", body);
        Assert.Contains("Something went wrong", body);
        Assert.DoesNotContain("hunter2", body);
    }

    [Fact]
    public async Task A_too_large_request_keeps_its_own_status() =>
        Assert.Equal(413, (await Run(_ => throw new BadHttpRequestException("big", 413))).Status);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("too-short")]
    public void The_api_does_not_start_with_a_weak_sign_in_secret(string? secret) =>
        Assert.Throws<InvalidOperationException>(() => ApplicationBuilderExtensions.CheckSecret(new AppConfiguration { Secret = secret! }));

    [Fact]
    public void A_long_sign_in_secret_is_accepted() =>
        ApplicationBuilderExtensions.CheckSecret(new AppConfiguration { Secret = new string('x', 32) });
}
