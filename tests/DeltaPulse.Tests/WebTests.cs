extern alias web;

using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;

namespace DeltaPulse.Tests;

public class WebTests
{
    [Theory]
    [InlineData("/", "text/html")]
    [InlineData("/site.js", "text/javascript")]
    [InlineData("/site.css", "text/css")]
    public async Task Odds_page_is_served(string path, string mediaType)
    {
        await using var web = CreateWeb("http://127.0.0.1:1"); // Nothing listens there: the page doesn't need the app.
        var response = await web.CreateClient().GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(mediaType, response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoCache);
    }

    [Fact]
    public async Task Api_requests_are_passed_to_the_app()
    {
        await using var app = WebApplication.CreateSlimBuilder().Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.MapGet("/api/v1/events/live", (HttpRequest request) => request.QueryString.Value);
        await app.StartAsync();

        await using var web = CreateWeb(app.Urls.Single());
        Assert.Equal("?source=SX+Bet&limit=500",
            await web.CreateClient().GetStringAsync("/api/v1/events/live?source=SX+Bet&limit=500"));
    }

    [Fact]
    public async Task Api_requests_fail_while_the_app_is_down()
    {
        await using var web = CreateWeb("http://127.0.0.1:1");
        Assert.Equal(HttpStatusCode.BadGateway, (await web.CreateClient().GetAsync("/api/v1/sources")).StatusCode);
    }

    private static WebApplicationFactory<web::Program> CreateWeb(string appAddress) =>
        new WebApplicationFactory<web::Program>().WithWebHostBuilder(host => host
            .UseSetting("ReverseProxy:Clusters:app:Destinations:app1:Address", appAddress));
}
