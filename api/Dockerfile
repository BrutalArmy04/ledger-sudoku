# Two images from one file. Build from the repository root (see docs/local-dev.md):
#   docker build -f api/Dockerfile --target api        --build-arg GIT_COMMIT=<40-character hash> -t ledger-sudoku-api .
#   docker build -f api/Dockerfile --target migrations -t ledger-sudoku-migrations .

# The SDK tag must satisfy global.json; dotnet stops with an error if it does not.
FROM mcr.microsoft.com/dotnet/sdk:10.0.405-noble AS source
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
WORKDIR /src
COPY global.json Directory.Packages.props ./
COPY .config/dotnet-tools.json .config/
COPY api/LedgerSudoku.Api.csproj api/
COPY shared/LedgerSudoku.Core/LedgerSudoku.Core.csproj shared/LedgerSudoku.Core/
RUN dotnet restore api/LedgerSudoku.Api.csproj
COPY api/ api/
COPY shared/ shared/

FROM source AS build-api
# Optional. Without it /api/health reports the commit as "unknown".
ARG GIT_COMMIT=""
RUN if [ -n "$GIT_COMMIT" ] && ! printf '%s' "$GIT_COMMIT" | grep -Eqx '[0-9a-f]{40}'; then \
        echo "GIT_COMMIT must be a full 40-character lowercase commit hash." >&2; \
        exit 1; \
    fi; \
    dotnet publish api/LedgerSudoku.Api.csproj --configuration Release --no-restore \
        -p:UseAppHost=false ${GIT_COMMIT:+-p:SourceRevisionId=$GIT_COMMIT} --output /out

FROM source AS build-migrations
RUN dotnet tool restore
# dotnet-ef creates the DbContext while it builds the bundle but does not connect,
# so the value below is only a placeholder. It is not stored in the final image.
RUN ConnectionStrings__DefaultConnection="Server=placeholder-for-build" \
    dotnet tool run dotnet-ef migrations bundle \
        --project shared/LedgerSudoku.Core --startup-project api \
        --configuration Release --self-contained --target-runtime linux-x64 \
        --output /out/efbundle

# "extra" includes ICU, which SqlClient needs. The image has no shell or package manager.
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble-chiseled-extra AS api
WORKDIR /app
COPY --from=build-api /out/ ./
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "LedgerSudoku.Api.dll"]

# Applies pending migrations once and exits with the bundle's exit code.
# Needs ConnectionStrings__DefaultConnection at run time.
FROM mcr.microsoft.com/dotnet/runtime-deps:10.0.16-noble-chiseled-extra AS migrations
WORKDIR /app
COPY --from=build-migrations /out/efbundle ./
USER $APP_UID
ENTRYPOINT ["/app/efbundle"]
