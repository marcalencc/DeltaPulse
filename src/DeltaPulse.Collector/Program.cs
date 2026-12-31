using DeltaPulse.Collector;
using DeltaPulse.Collector.Pipeline;
using DeltaPulse.Collector.Sources;
using DeltaPulse.Core.Storage;

// Run only one collector: each would ask the bookmakers for the same odds.
var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(json =>
    json.SerializerOptions.TypeInfoResolverChain.Insert(0, CollectorJsonContext.Default));
builder.Services.AddOddsStore(builder.Configuration);
builder.Services.AddOddsPipeline(builder.Configuration);

// Add new bookmakers here.
builder.Services.AddMockOddsSource(builder.Configuration);
builder.Services.AddPolymarketOddsSource(builder.Configuration);
builder.Services.AddKalshiOddsSource(builder.Configuration);
builder.Services.AddSxBetOddsSource(builder.Configuration);

builder.Services.AddHealthChecks().AddCheck<StoreHealthCheck>("store");

var app = builder.Build();

app.MapGet("/api/v1/stats", (PipelineMetrics metrics, SnapshotQueue queue) => new PipelineStats(
    metrics.Received, metrics.Changed, metrics.Ignored, metrics.Dropped, metrics.Failed, queue.Count));

// Live means the process responds. Ready also needs the store.
app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
app.MapHealthChecks("/health/ready");

app.Run();
