FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY global.json NuGet.Config AutoMigration.slnx ./
COPY src/AutoMigration.Core/AutoMigration.Core.csproj src/AutoMigration.Core/
COPY src/AutoMigration.Cli/AutoMigration.Cli.csproj src/AutoMigration.Cli/
RUN dotnet restore src/AutoMigration.Cli/AutoMigration.Cli.csproj

COPY src/ src/
RUN dotnet publish src/AutoMigration.Cli/AutoMigration.Cli.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
WORKDIR /app

COPY --from=build /app/publish .
COPY migrations/ /app/migrations/

ENTRYPOINT ["dotnet", "/app/AutoMigration.Cli.dll"]
