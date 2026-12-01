# syntax=docker/dockerfile:1

# Stage 1: Restore & publish .NET 10 Web API
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy project files first for Docker layer caching
COPY src/BuildZync.Domain/BuildZync.Domain.csproj src/BuildZync.Domain/
COPY src/BuildZync.Contracts/BuildZync.Contracts.csproj src/BuildZync.Contracts/
COPY src/BuildZync.Application/BuildZync.Application.csproj src/BuildZync.Application/
COPY src/BuildZync.Infrastructure/BuildZync.Infrastructure.csproj src/BuildZync.Infrastructure/
COPY src/BuildZync.Api/BuildZync.Api.csproj src/BuildZync.Api/

RUN dotnet restore src/BuildZync.Api/BuildZync.Api.csproj

# Copy source code and publish Release build
COPY src/ src/
RUN dotnet publish src/BuildZync.Api/BuildZync.Api.csproj \
    -c Release \
    -o /app/publish \
    --no-restore \
    /p:UseAppHost=false

# Stage 2: Minimal ASP.NET Core runtime image (Render.com Free Tier optimized)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Render injects PORT dynamically (default 10000); Program.cs binds http://0.0.0.0:${PORT}
ENV PORT=10000 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_EnableDiagnostics=0

COPY --from=build --chown=$APP_UID:$APP_UID /app/publish ./

USER $APP_UID
EXPOSE 10000

ENTRYPOINT ["dotnet", "BuildZync.Api.dll"]
