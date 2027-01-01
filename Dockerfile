# Builds the three programs. Each has its own target at the end, which compose.yaml picks from.

# 1. Compile, using the full .NET SDK. None of this stage ends up in the images that run.
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /repo

# Packages first: Docker reuses this step until a project file changes, so most rebuilds skip the download.
COPY global.json Directory.Build.props ./
COPY src/DeltaPulse.App/DeltaPulse.App.csproj src/DeltaPulse.App/
COPY src/DeltaPulse.Collector/DeltaPulse.Collector.csproj src/DeltaPulse.Collector/
COPY src/DeltaPulse.Core/DeltaPulse.Core.csproj src/DeltaPulse.Core/
COPY src/DeltaPulse.Web/DeltaPulse.Web.csproj src/DeltaPulse.Web/
RUN set -e; for name in App Collector Web; do dotnet restore src/DeltaPulse.$name; done

COPY src/ src/
RUN set -e; for name in App Collector Web; do \
      dotnet publish src/DeltaPulse.$name --no-restore -c Release -o /out/$name; \
    done

# 2. What the three have in common: the small .NET runtime, a user without admin rights, and port 8080.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS runtime
WORKDIR /app
USER $APP_UID
EXPOSE 8080

# 3. One image per program.
FROM runtime AS app
COPY --from=build /out/App .
ENTRYPOINT ["dotnet", "DeltaPulse.App.dll"]

FROM runtime AS collector
COPY --from=build /out/Collector .
ENTRYPOINT ["dotnet", "DeltaPulse.Collector.dll"]

FROM runtime AS web
COPY --from=build /out/Web .
ENTRYPOINT ["dotnet", "DeltaPulse.Web.dll"]
