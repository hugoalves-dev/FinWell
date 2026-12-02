# syntax=docker/dockerfile:1
# FinWell — single image: React SPA built into wwwroot and served by ASP.NET Core.

FROM node:24-alpine AS web
WORKDIR /repo/web
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/ ./
RUN mkdir -p /repo/src/FinWell.Host && npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY global.json Directory.Build.props Directory.Packages.props FinWell.slnx ./
COPY src/FinWell.Domain/FinWell.Domain.csproj src/FinWell.Domain/
COPY src/FinWell.Application/FinWell.Application.csproj src/FinWell.Application/
COPY src/FinWell.Infrastructure/FinWell.Infrastructure.csproj src/FinWell.Infrastructure/
COPY src/FinWell.Host/FinWell.Host.csproj src/FinWell.Host/
RUN dotnet restore src/FinWell.Host/FinWell.Host.csproj
COPY src/ src/
COPY --from=web /repo/src/FinWell.Host/wwwroot src/FinWell.Host/wwwroot
RUN dotnet publish src/FinWell.Host/FinWell.Host.csproj -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=0
COPY --from=build /app ./
# Non-root user provided by the official image.
USER $APP_UID
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 CMD ["dotnet", "FinWell.Host.dll", "healthcheck"]
ENTRYPOINT ["dotnet", "FinWell.Host.dll"]
