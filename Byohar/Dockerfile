# syntax=docker/dockerfile:1
# Shagun API. Build from this folder:  docker build -t shagun-api .

FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
WORKDIR /src
# Project files first: packages are downloaded again only when one of these changes.
COPY Directory.Build.props Directory.Packages.props ./
COPY Byohar.Api/Byohar.Api.csproj Byohar.Api/
COPY Byohar.Application/Byohar.Application.csproj Byohar.Application/
COPY Byohar.Domain/Byohar.Domain.csproj Byohar.Domain/
COPY Byohar.Infrastructure/Byohar.Infrastructure.csproj Byohar.Infrastructure/
COPY Byohar.Persistance/Byohar.Persistance.csproj Byohar.Persistance/
COPY Byohar.Shared/Byohar.Shared.csproj Byohar.Shared/
RUN dotnet restore Byohar.Api/Byohar.Api.csproj -r linux-x64
COPY . .
RUN dotnet publish Byohar.Api/Byohar.Api.csproj -c Release -r linux-x64 --self-contained false --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble
# Chrome makes the card and book PDFs (Ubuntu's own chromium package needs snap, which containers don't have).
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl ca-certificates fonts-noto-core \
    && curl -fsSL -o /tmp/chrome.deb https://dl.google.com/linux/direct/google-chrome-stable_current_amd64.deb \
    && apt-get install -y --no-install-recommends /tmp/chrome.deb \
    && rm -rf /tmp/chrome.deb /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
# Photos, design files and encryption keys: the only folder the app writes to.
RUN mkdir -p /data && chown "$APP_UID" /data
ENV ASPNETCORE_HTTP_PORTS=8080 \
    Gallery__Root=/data/gallery \
    ShareImages__Root=/data/share-images \
    DesignFiles__Root=/data/design-files \
    DataProtection__KeysPath=/data/keys \
    Printing__InContainer=true \
    HOME=/tmp
VOLUME /data
EXPOSE 8080
USER $APP_UID
HEALTHCHECK --interval=30s --timeout=5s --start-period=60s CMD curl -fsS http://localhost:8080/health/live || exit 1
ENTRYPOINT ["dotnet", "Byohar.Api.dll"]
