# DeltaPulse

Collects soccer betting odds from several sources into one format and serves the latest prices.
The sources so far
are Polymarket, Kalshi, SX Bet and a mock generator with made-up teams. Each source is listed separately; the same
match is not yet linked between them.

## Projects

| Project | What it does | Development address |
|---|---|---|
| `DeltaPulse.Web` | Serves the odds page and passes `/api` requests on to the app | http://localhost:5151 |
| `DeltaPulse.App` | Serves the API, from the odds in Redis | http://localhost:5152 |
| `DeltaPulse.Collector` | Asks the bookmakers for odds and writes them to Redis. Run only one | http://localhost:5153 |
| `DeltaPulse.Core` | The odds format and Redis storage that the app and the collector share. Doesn't run by itself | |

## Run

Needs the .NET 10 SDK and Redis. In Development, Redis is expected at `localhost:6379`. Start each in its own terminal:

    dotnet run --project src/DeltaPulse.Collector
    dotnet run --project src/DeltaPulse.App
    dotnet run --project src/DeltaPulse.Web

- http://localhost:5151: the odds page, with a tab per bookmaker. It checks for new prices every 2 seconds; a price
  flickers green when it goes up and red when it goes down. Matches are grouped by league, with the local kick-off
  time or the live score. The page is in `src/DeltaPulse.Web/wwwroot`
- http://localhost:5151/api/v1/events/live: latest prices, grouped by match, with
  the league, kick-off time and live score where the source has them. Optional: `source` (repeatable),
  `search` (text in the market name), `limit` (1-500, default 100) and `offset`
- http://localhost:5151/api/v1/events/Mock/mock-001: one match, by source and event id
- http://localhost:5151/api/v1/sources: each source, with its number of live prices and the time of the latest one
- http://localhost:5153/api/v1/stats: how many prices the collector received, changed, ignored and dropped
- `/health/live` on all three, and `/health/ready` on the app and the collector, which also checks Redis

Each project has its own `appsettings.json`. In Development the sources that need no key are on. Everywhere else, every
source is off until you turn it on in the collector, and the collector and the app don't start without
`ConnectionStrings:Redis`. The web project finds the app at `ReverseProxy:Clusters:app:Destinations:app1:Address`.

### With Docker

Needs only Docker, which also runs its own Redis:

    docker compose up --build

The page is then at http://localhost:8080. This starts one collector, three copies of the app, the web project and
Redis. Polymarket and Kalshi are on. For SX Bet, copy `.env.example` to `.env` and add your key there. Stop everything
with Ctrl+C, or with `docker compose down`, which also removes the containers.

## Sources

All real sources cover soccer match results (home, draw, away) and are asked for prices every `PollInterval`. On an
exchange, the price is the best ask: what it costs to buy that result now, before fees. A price is skipped when the
best buy and sell offers are more than `MaxSpread` (0.10) apart, because those are usually placeholders.

- **Polymarket** (`Sources:Polymarket`): every soccer match that kicks off within `DaysAhead` days.
- **Kalshi** (`Sources:Kalshi`): the competitions listed in `Series`, one request each per poll.
- **SX Bet** (`Sources:SxBet`, needs a key): every soccer match it has open.

Leagues are named as each source names them. Scores come from the same sources, once per poll, so they can be half a
minute behind. A match can lack a score, and Kalshi's prices are still collected when its scores can't be.

Failed requests are retried with growing waits. Every running collector polls for itself, so run only one. The app and
the page can run as several copies.

### Add an API key

Keys stay on your computer, outside the repository. This asks for the key, then turns the source on in Development:

    dotnet user-secrets set "Sources:SxBet:ApiKey" (Read-Host "SX Bet key") --id deltapulse-api
    dotnet user-secrets set "Sources:SxBet:Enabled" true --id deltapulse-api

`Read-Host` is PowerShell. Outside Development, set environment
variables such as `Sources__SxBet__ApiKey`. The app doesn't start if a source is on without its key.

## Test

    dotnet test

The Redis tests are skipped unless `DELTAPULSE_TEST_REDIS` is set, for example to `localhost:6379`.

## How it fits together

    Collector:  IOddsSource(s) -> SnapshotQueue (bounded, drops oldest) -> workers -> Redis
    Browser  -> Web -> App -> Redis

Every odds request reads the store, so it always returns the newest prices. If the store can't be read within
2 seconds, the odds endpoints return 503.

## Add a bookmaker

1. Write a class that implements `IOddsSource` and yields `EventSnapshot`s, built with
   `EventSnapshot.FromProbability` or `EventSnapshot.FromDecimalOdds`.
2. Register it in `src/DeltaPulse.Collector/Program.cs`:
   `builder.Services.AddOddsSource<MyBookie>(builder.Configuration, "MyBookie");`
3. Turn it on in the collector's `appsettings.json`: `"Sources": { "MyBookie": { "Enabled": true } }`.

If the bookmaker has a web API to poll, inherit `PollingOddsSource` instead, which only needs a method that fetches
the current prices, and register it with `AddPollingOddsSource`. That adds timeouts and retries.
`PolymarketOddsSource` is an example.
