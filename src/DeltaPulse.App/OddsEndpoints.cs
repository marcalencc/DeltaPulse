using System.Globalization;
using DeltaPulse.Core.Odds;
using DeltaPulse.Core.Storage;

namespace DeltaPulse.App;

/// <summary>Every request reads the store, so the odds are as fresh as the last write.</summary>
internal static class OddsEndpoints
{
    private const int DefaultLimit = 100;
    private const int MaxLimit = 500;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);

    public static void MapOddsEndpoints(this IEndpointRouteBuilder app)
    {
        var logger = app.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(OddsEndpoints));

        // Limit and offset are read as text so that a bad one gets the same error format as one out of range.
        app.MapGet("/api/v1/events/live", (
            ISnapshotStore store, TimeProvider time, CancellationToken aborted,
            string[] source, string? search, string? limit, string? offset) =>
        {
            var errors = new Dictionary<string, string[]>();
            if (!TryParse(limit, DefaultLimit, out var take) || take is < 1 or > MaxLimit)
                errors["limit"] = [$"Must be between 1 and {MaxLimit}."];
            if (!TryParse(offset, 0, out var skip))
                errors["offset"] = ["Must be a whole number, 0 or more."];
            if (errors.Count > 0)
                return Task.FromResult(Results.ValidationProblem(errors));

            return ReadAsync(store.GetLiveAsync, logger, aborted, prices =>
                Results.Ok(OddsQueries.Find(prices, time.GetUtcNow(), source, search, take, skip)));
        });

        app.MapGet("/api/v1/events/{source}/{eventId}", (
            ISnapshotStore store, CancellationToken aborted, string source, string eventId) =>
            ReadAsync(store.GetLiveAsync, logger, aborted, prices =>
                OddsQueries.Get(prices, source, eventId) is { } match
                    ? Results.Ok(match)
                    : Results.Problem(statusCode: StatusCodes.Status404NotFound)));

        app.MapGet("/api/v1/sources", (ISnapshotStore store, TimeProvider time, CancellationToken aborted) =>
            ReadAsync(
                async () => (Prices: await store.GetLiveAsync(), Sources: await store.GetSourcesAsync()),
                logger, aborted,
                read => Results.Ok(OddsQueries.GetSources(read.Prices, time.GetUtcNow(), read.Sources))));
    }

    /// <summary>Reads the store and builds the response, or returns 503 if the store can't be read.</summary>
    private static async Task<IResult> ReadAsync<T>(
        Func<Task<T>> read, ILogger logger, CancellationToken aborted, Func<T, IResult> respond)
    {
        T result;
        try
        {
            result = await read().WaitAsync(ReadTimeout, aborted);
        }
        catch (Exception ex) when (!aborted.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not read live odds from the store");
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        return respond(result);
    }

    private static bool TryParse(string? text, int fallback, out int value)
    {
        value = fallback;
        return text is null || int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
