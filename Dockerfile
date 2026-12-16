# syntax=docker/dockerfile:1.7

# Pinned multi-arch base images (manifest-list digests). Update deliberately and record the
# change in docs/release-engineering/release-process.md.
FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd AS build
WORKDIR /src
ENV DOTNET_NOLOGO=true \
    DOTNET_CLI_TELEMETRY_OPTOUT=true \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=true

COPY Directory.Build.props Directory.Packages.props global.json ./
COPY src ./src
RUN dotnet restore src/Trex.Api/Trex.Api.csproj --locked-mode \
    && dotnet publish src/Trex.Api/Trex.Api.csproj \
        --configuration Release \
        --output /app \
        --no-restore \
        /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0@sha256:5cc5fe85eb117efd296c76547c44d24ff2aea1e90000a881f0a1c15748efda60 AS runtime
# Apply the security update that is newer than the base image layer. Pin the exact package
# versions so a missing package fails the build instead of silently drifting.
RUN apt-get update \
    && apt-get install --yes --no-install-recommends \
        libc-bin=2.39-0ubuntu8.13 \
        libc6=2.39-0ubuntu8.13 \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /var/lib/trex/keys \
    && chown -R 65534:65534 /var/lib/trex
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    DOTNET_EnableDiagnostics=0
COPY --from=build /app ./
USER 65534:65534
EXPOSE 8080
ENTRYPOINT ["dotnet", "Trex.Api.dll"]
