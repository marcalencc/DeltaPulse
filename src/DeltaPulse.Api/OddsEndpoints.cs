using System.Globalization;
using DeltaPulse.Core.Sources;

namespace DeltaPulse.Api;

internal static class OddsEndpoints
{
    private const int DefaultLimit = 100;
    private const int MaxLimit = 500;

    public static void MapOddsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/events/live", GetLive);
        app.MapGet("/api/v1/events/{source}/{eventId}", (string source, string eventId, LiveOddsView.Holder live) =>
            live.Current is not { } view ? NotReady()
            : view.Get(source, eventId) is { } match ? Results.Ok(match)
            : Results.Problem(statusCode: StatusCodes.Status404NotFound));
        app.MapGet("/api/v1/sources", (LiveOddsView.Holder live, IEnumerable<IOddsSource> sources) =>
            live.Current is { } view ? Results.Ok(view.GetSources(sources.Select(s => s.Name))) : NotReady());
    }

    // Limit and offset are read as text so that a bad one gets the same error format as one out of range.
    private static IResult GetLive(
        LiveOddsView.Holder live, string[] source, string? search, string? limit, string? offset)
    {
        var errors = new Dictionary<string, string[]>();
        if (!TryParse(limit, DefaultLimit, out var take) || take is < 1 or > MaxLimit)
            errors["limit"] = [$"Must be between 1 and {MaxLimit}."];
        if (!TryParse(offset, 0, out var skip))
            errors["offset"] = ["Must be a whole number, 0 or more."];
        if (errors.Count > 0)
            return Results.ValidationProblem(errors);

        return live.Current is { } view ? Results.Ok(view.Find(source, search, take, skip)) : NotReady();
    }

    private static bool TryParse(string? text, int fallback, out int value)
    {
        value = fallback;
        return text is null || int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static IResult NotReady() => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
}
