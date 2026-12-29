using DeltaPulse.Api;
using DeltaPulse.Core.Odds;
using DeltaPulse.Core.Pipeline;
using DeltaPulse.Core.Sources;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(json =>
{
    json.SerializerOptions.TypeInfoResolverChain.Insert(0, OddsJsonContext.Default);
    json.SerializerOptions.TypeInfoResolverChain.Insert(1, ApiJsonContext.Default);
});
builder.Services.AddOddsPipeline(builder.Configuration);

// Add new bookmakers here.
builder.Services.AddMockOddsSource(builder.Configuration);
builder.Services.AddPolymarketOddsSource(builder.Configuration);
builder.Services.AddKalshiOddsSource(builder.Configuration);
builder.Services.AddSxBetOddsSource(builder.Configuration);

builder.Services.AddHealthChecks().AddCheck<StoreHealthCheck>("store");

var app = builder.Build();

// The odds page in wwwroot. Browsers check for a newer version on every load.
app.UseFileServer(new FileServerOptions
{
    StaticFileOptions = { OnPrepareResponse = file => file.Context.Response.Headers.CacheControl = "no-cache" },
});

app.MapOddsEndpoints();
app.MapGet("/api/v1/stats", (PipelineMetrics metrics, SnapshotQueue queue) => new PipelineStats(
    metrics.Received, metrics.Changed, metrics.Ignored, metrics.Dropped, metrics.Failed, queue.Count));

// Live means the process responds. Ready also needs the store.
app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
app.MapHealthChecks("/health/ready");

app.Run();
