var builder = WebApplication.CreateBuilder(args);

// Passes /api requests on to the app, so the browser only needs one address.
builder.Services.AddReverseProxy().LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));
builder.Services.AddHealthChecks();

var app = builder.Build();

// The odds page in wwwroot. Browsers check for a newer version on every load.
app.UseFileServer(new FileServerOptions
{
    StaticFileOptions = { OnPrepareResponse = file => file.Context.Response.Headers.CacheControl = "no-cache" },
});

app.MapReverseProxy();
app.MapHealthChecks("/health/live");

app.Run();
