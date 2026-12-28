# DeltaPulse

Collects soccer betting odds from several sources into one format and serves the latest prices.
The sources so far
are Polymarket, Kalshi and a mock generator with made-up teams. Each source is listed separately; the same
match is not yet linked between them.

## Run

Needs the .NET 10 SDK.

    dotnet run --project src/DeltaPulse.Api

- http://localhost:5151/api/v1/events/live: latest prices, grouped by match. Optional: `source` (repeatable),
  `search` (text in the market name), `limit` (1-500, default 100) and `offset`
- http://localhost:5151/api/v1/events/Mock/mock-001: one match, by source and event id
- http://localhost:5151/api/v1/sources: each source, with its number of live prices and the time of the latest one
- http://localhost:5151/api/v1/stats: how many prices were received, changed, ignored and dropped
- http://localhost:5151/health/live and `/health/ready`

Settings are in `src/DeltaPulse.Api/appsettings.json`. In Development all three
sources are on. Everywhere else, every source is off until you turn it on.
Prices are kept in memory unless `ConnectionStrings:Redis` is set, for example to `localhost:6379`.

## Sources

Both real sources cover soccer match results (home, draw, away), use public endpoints that need no sign-in,
and are asked for prices every 30 seconds (`PollInterval`). The price is the best ask: what it costs to buy that
result now, before fees. A price is skipped when the best
buy and sell offers are more than `MaxSpread` (0.10) apart, because those are usually placeholders.

- **Polymarket** (`Sources:Polymarket`): every soccer match that kicks off within `DaysAhead` days.
- **Kalshi** (`Sources:Kalshi`): the competitions listed in `Series`, one request each per poll.

Failed requests are retried with growing waits. Every running copy of the app polls for itself, so before running
several, let only one copy at a time poll each source, for example by holding a short lock in Redis.

## Test

    dotnet test

The Redis tests are skipped unless `DELTAPULSE_TEST_REDIS` is set, for example to `localhost:6379`.

## How it fits together

    IOddsSource(s) -> SnapshotQueue (bounded, drops oldest) -> workers -> ISnapshotStore -> LiveOddsView -> API

The API copies the store into a read-only `LiveOddsView` once a second and answers every odds request from that, so
visitors add no load on the store. If the copy is more than 10 seconds old, the odds endpoints return 503.

## Add a bookmaker

1. Write a class that implements `IOddsSource` and yields `EventSnapshot`s, built with
   `EventSnapshot.FromProbability` or `EventSnapshot.FromDecimalOdds`.
2. Register it in `src/DeltaPulse.Api/Program.cs`:
   `builder.Services.AddOddsSource<MyBookie>(builder.Configuration, "MyBookie");`
3. Turn it on in `appsettings.json`: `"Sources": { "MyBookie": { "Enabled": true } }`.

If the bookmaker has a web API to poll, inherit `PollingOddsSource` instead, which only needs a method that fetches
the current prices, and register it with `AddPollingOddsSource`. That adds timeouts and retries.
`PolymarketOddsSource` is an example.
