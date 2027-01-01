var builder = WebApplication.CreateBuilder(args);

// Passes /api requests on to the app, so the browser only needs one address. The app's name is looked up again every
// few seconds and requests are shared between all the addresses found, so copies can come and go.
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddDnsDestinationResolver(dns => dns.RefreshPeriod = TimeSpan.FromSeconds(5));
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
