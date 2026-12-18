# syntax=docker/dockerfile:1
# Multi-arch without emulation: both build stages run on the build machine
# (.NET cross-publishes for TARGETARCH) and the final stage only copies files.
ARG DOTNET_VERSION=10.0

FROM --platform=$BUILDPLATFORM node:24-alpine AS frontend
WORKDIR /src/frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY frontend/ ./
RUN npm run build

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS backend
ARG TARGETARCH
ARG VERSION=0.1.0-dev
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props Pagearr.slnx ./
COPY src/Pagearr.Common/Pagearr.Common.csproj src/Pagearr.Common/
COPY src/Pagearr.Core/Pagearr.Core.csproj src/Pagearr.Core/
COPY src/Pagearr.Host/Pagearr.Host.csproj src/Pagearr.Host/
RUN dotnet restore src/Pagearr.Host -a $TARGETARCH
COPY src/ src/
RUN dotnet publish src/Pagearr.Host -c Release -a $TARGETARCH --no-restore --self-contained false \
      -p:Version=$VERSION -o /app \
 && mkdir -p /config

# Chiseled: no shell, no package manager, runs as non-root user "app" (UID 1654).
FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION}-noble-chiseled-extra
ARG VERSION=0.1.0-dev
LABEL org.opencontainers.image.title="Pagearr" \
      org.opencontainers.image.description="Self-hosted manager for books, audiobooks and podcasts" \
      org.opencontainers.image.licenses="GPL-3.0-or-later" \
      org.opencontainers.image.version="$VERSION"
WORKDIR /app
COPY --from=backend /app ./
COPY --from=frontend /src/frontend/dist ./wwwroot
# Empty /config owned by the app user, so a new named volume is writable.
COPY --from=backend --chown=1654:1654 /config /config
# ASPNETCORE_HTTP_PORTS from the base image is cleared: Pagearr binds PAGEARR_PORT itself.
ENV PAGEARR_CONFIG_DIR=/config \
    PAGEARR_PORT=8585 \
    ASPNETCORE_HTTP_PORTS=
VOLUME /config
EXPOSE 8585
HEALTHCHECK --interval=30s --timeout=10s --start-period=30s --retries=3 \
  CMD ["dotnet", "/app/Pagearr.dll", "--healthcheck"]
ENTRYPOINT ["dotnet", "/app/Pagearr.dll"]
