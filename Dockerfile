# syntax=docker/dockerfile:1

# The SDK image is intentionally aligned with global.json (.NET 11).
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY ["global.json", "Directory.Build.props", "Factory.sln", "./"]
COPY ["src/Factory.Core/Factory.Core.csproj", "src/Factory.Core/"]
COPY ["src/Factory.Agents/Factory.Agents.csproj", "src/Factory.Agents/"]
COPY ["src/Factory.Git/Factory.Git.csproj", "src/Factory.Git/"]
COPY ["src/Factory.Integrations/Factory.Integrations.csproj", "src/Factory.Integrations/"]
COPY ["src/Factory.Learn/Factory.Learn.csproj", "src/Factory.Learn/"]
COPY ["src/Factory.Orchestration/Factory.Orchestration.csproj", "src/Factory.Orchestration/"]
COPY ["src/Factory.Review/Factory.Review.csproj", "src/Factory.Review/"]
COPY ["src/Factory.Ship/Factory.Ship.csproj", "src/Factory.Ship/"]
COPY ["src/Factory.Verify/Factory.Verify.csproj", "src/Factory.Verify/"]
COPY ["src/Factory.CLI/Factory.CLI.csproj", "src/Factory.CLI/"]

RUN dotnet restore src/Factory.CLI/Factory.CLI.csproj

COPY src/ ./src/
RUN dotnet publish src/Factory.CLI/Factory.CLI.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS runtime
WORKDIR /app

ENV DOTNET_EnableDiagnostics=0 \
    Factory__DataPath=/app/data

RUN apt-get update && apt-get install -y --no-install-recommends adduser \
    && rm -rf /var/lib/apt/lists/* \
    && addgroup --system --gid 10001 factory \
    && adduser --system --uid 10001 --ingroup factory --home /app factory \
    && mkdir -p /app/data /app/docs/factory \
    && chown -R factory:factory /app

COPY --from=build --chown=factory:factory /app/publish ./

USER factory

ENTRYPOINT ["dotnet", "factory.dll"]
CMD ["--help"]
