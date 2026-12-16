using System.Net;
using System.Text.Json;
using HostPortal.Exceptions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace HostPortal.UnitTests;

public class ExceptionHandlerTests
{
    private static Task<HttpClient> StartAsync() => TestApp.StartAsync(
        builder => builder.Services.AddPortalExceptions(),
        app =>
        {
            app.UsePortalExceptions();
            app.MapGet("/missing", () => { throw new NotFoundException("Order 7 does not exist.", "ORDERS.NOT_FOUND"); });
            app.MapGet("/invalid", () => { throw new ValidationException(new Dictionary<string, string[]> { ["name"] = ["Required."] }); });
            app.MapGet("/boom", () => { throw new InvalidOperationException("connection string with password=secret"); });
        });

    private static async Task<JsonElement> ReadProblem(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
    }

    [Fact]
    public async Task Portal_exceptions_become_problem_details_with_their_code()
    {
        var client = await StartAsync();

        var response = await client.GetAsync("/missing");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await ReadProblem(response);
        Assert.Equal("ORDERS.NOT_FOUND", problem.GetProperty("code").GetString());
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("traceId").GetString()));
    }

    [Fact]
    public async Task Validation_errors_list_each_field()
    {
        var client = await StartAsync();

        var problem = await ReadProblem(await client.GetAsync("/invalid"));

        Assert.Equal(ErrorCodes.Validation, problem.GetProperty("code").GetString());
        Assert.Equal("Required.", problem.GetProperty("errors").GetProperty("name")[0].GetString());
    }

    [Fact]
    public async Task Unexpected_errors_do_not_leak_details_outside_development()
    {
        var client = await StartAsync();

        var response = await client.GetAsync("/boom");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(ErrorCodes.Unexpected, body);
        Assert.DoesNotContain("password", body);
    }

    [Fact]
    public async Task Plain_status_codes_also_get_problem_details()
    {
        var client = await StartAsync();

        var problem = await ReadProblem(await client.GetAsync("/no-such-route"));

        Assert.Equal(ErrorCodes.NotFound, problem.GetProperty("code").GetString());
    }
}
