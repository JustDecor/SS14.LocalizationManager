# syntax=docker/dockerfile:1

# Спільний етап збірки для бота і CLI.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Спершу копіюємо лише csproj, щоб відновлення пакетів кешувалося між збірками.
COPY Directory.Build.props global.json ./
COPY src/Localization.Core/Localization.Core.csproj src/Localization.Core/
COPY src/Localization.FtlReader/Localization.FtlReader.csproj src/Localization.FtlReader/
COPY src/Localization.FtlCleaner/Localization.FtlCleaner.csproj src/Localization.FtlCleaner/
COPY src/Localization.RepositoryScanner/Localization.RepositoryScanner.csproj src/Localization.RepositoryScanner/
COPY src/Localization.Database/Localization.Database.csproj src/Localization.Database/
COPY src/Localization.Manager/Localization.Manager.csproj src/Localization.Manager/
COPY src/Localization.DiscordBot/Localization.DiscordBot.csproj src/Localization.DiscordBot/
COPY src/Localization.Cli/Localization.Cli.csproj src/Localization.Cli/
RUN dotnet restore src/Localization.DiscordBot/Localization.DiscordBot.csproj \
    && dotnet restore src/Localization.Cli/Localization.Cli.csproj

COPY src ./src
RUN dotnet publish src/Localization.DiscordBot/Localization.DiscordBot.csproj -c Release --no-restore -o /out/bot \
    && dotnet publish src/Localization.Cli/Localization.Cli.csproj -c Release --no-restore -o /out/cli

# CLI (localization) — для міграцій, імпорту репозиторіїв і експорту. Потрібен git.
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS cli
RUN apt-get update \
    && apt-get install -y --no-install-recommends git \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out/cli ./
ENTRYPOINT ["dotnet", "localization.dll"]

# Бот — образ за замовчуванням (останній stage).
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS bot
RUN apt-get update \
    && apt-get install -y --no-install-recommends git \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out/bot ./
ENTRYPOINT ["dotnet", "Localization.DiscordBot.dll"]