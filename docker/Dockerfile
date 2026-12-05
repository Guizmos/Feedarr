# ── stage 1: build React UI ───────────────────────────────────────────────────
# $BUILDPLATFORM = native arch of the build host (amd64 or arm64).
# Running node/npm natively avoids QEMU emulation for the build stages.
FROM --platform=$BUILDPLATFORM node:26.14.0-alpine3.24 AS web-build
WORKDIR /app

COPY .nvmrc ./
COPY src/Feedarr.Web/feedarr-web/package*.json ./
RUN test "$(node --version)" = "v$(cat .nvmrc)" \
    && node --version \
    && npm --version \
    && npm ci --engine-strict

COPY src/Feedarr.Web/feedarr-web/ ./
RUN npm run build

# ── stage 2: build .NET API ───────────────────────────────────────────────────
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0.404-noble AS api-build
WORKDIR /src

COPY global.json ./
COPY src/Feedarr.Api/Feedarr.Api.csproj src/Feedarr.Api/
RUN test "$(dotnet --version)" = "10.0.404" \
    && dotnet restore src/Feedarr.Api/Feedarr.Api.csproj

COPY src/Feedarr.Api/ src/Feedarr.Api/
RUN dotnet publish src/Feedarr.Api/Feedarr.Api.csproj -c Release --no-restore -o /out

# ── stage 3: runtime ($TARGETPLATFORM: amd64 or arm64) ────────────────────────
FROM mcr.microsoft.com/dotnet/aspnet:10.0.15-noble
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
ARG FEEDARR_VERSION
ARG FEEDARR_CHANNEL
ARG FEEDARR_REVISION
ARG FEEDARR_BUILD_ID
ENV FEEDARR_VERSION=$FEEDARR_VERSION \
    FEEDARR_CHANNEL=$FEEDARR_CHANNEL \
    FEEDARR_REVISION=$FEEDARR_REVISION \
    FEEDARR_BUILD_ID=$FEEDARR_BUILD_ID

# Apply the Noble util-linux security update (USN-9444-1) to the runtime base.
RUN apt-get update \
  && apt-get install -y --no-install-recommends --only-upgrade \
    bsdutils libblkid1 libmount1 libsmartcols1 libuuid1 mount util-linux \
  && apt-get install -y --no-install-recommends gosu ca-certificates wget \
  && rm -rf /var/lib/apt/lists/*

RUN groupadd --gid 10001 feedarr \
    && useradd --uid 10001 --gid 10001 --no-create-home --shell /usr/sbin/nologin feedarr \
    && mkdir -p /app/data \
    && chown feedarr:feedarr /app /app/data

# Set ownership when copying to avoid storing the application twice in image layers.
COPY --from=api-build --chown=feedarr:feedarr /out ./

# React build → wwwroot (served as static files by ASP.NET Core)
COPY --from=web-build --chown=feedarr:feedarr /app/dist ./wwwroot/

COPY --chmod=0755 docker/entrypoint.sh /entrypoint.sh

HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
  CMD wget -qO- http://localhost:8080/health || exit 1

EXPOSE 8080

USER root
ENTRYPOINT ["/entrypoint.sh"]
