FROM node:22-alpine AS web-build
WORKDIR /src/MetaQuery.Web
COPY src/MetaQuery.Web/package.json src/MetaQuery.Web/package-lock.json ./
RUN npm ci
COPY src/MetaQuery.Web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS dotnet-build
WORKDIR /source
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/ ./src/
RUN dotnet restore src/MetaQuery.Api/MetaQuery.Api.fsproj
RUN dotnet publish src/MetaQuery.Api/MetaQuery.Api.fsproj -c Release --no-restore -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=dotnet-build /app/publish/ ./
COPY --from=web-build /src/MetaQuery.Web/dist/ ./wwwroot/
COPY examples/ ./examples/
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
HEALTHCHECK --interval=10s --timeout=5s --start-period=10s --retries=3 \
    CMD ["curl", "--fail", "--silent", "--show-error", "--output", "/dev/null", "http://localhost:8080/health/ready"]
ENTRYPOINT ["dotnet", "MetaQuery.Api.dll"]
