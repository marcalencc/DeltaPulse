using DeltaPulse.App;
using DeltaPulse.Core.Odds;
using DeltaPulse.Core.Storage;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(json =>
{
    json.SerializerOptions.TypeInfoResolverChain.Insert(0, OddsJsonContext.Default);
    json.SerializerOptions.TypeInfoResolverChain.Insert(1, ApiJsonContext.Default);
});
builder.Services.AddOddsStore(builder.Configuration);
builder.Services.AddHealthChecks().AddCheck<StoreHealthCheck>("store");

var app = builder.Build();

// Connects to Redis now, so the first requests don't have to wait for it.
app.Services.GetRequiredService<ISnapshotStore>();

app.MapOddsEndpoints();

// Live means the process responds. Ready also needs the store.
app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
app.MapHealthChecks("/health/ready");

app.Run();
