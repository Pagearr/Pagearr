<p align="center"><img src="Logo/128.png" alt="Pagearr logo" width="128" height="128"></p>

# Pagearr

Self-hosted manager and automation for **books, audiobooks and podcasts**, in one application.
Inspired by [Sonarr](https://github.com/Sonarr/Sonarr) and [Radarr](https://github.com/Radarr/Radarr),
and built to sit next to them and [Prowlarr](https://github.com/Prowlarr/Prowlarr) in the Arr ecosystem.

> **Status: early development.** Podcasts, books and audiobooks work end to end: search Open
> Library or a podcast directory, add to the library, search Prowlarr/Torznab/Newznab indexers,
> send releases to your download client, and import finished downloads into your root folders.
> Expect rough edges and breaking changes until the first release.
> Expect rough edges and keep a backup.

## Features

- Books, audiobooks and podcasts as sections of one app, with one database, API and container
- New releases are grabbed as they appear (RSS sync), with a scheduled search as backup
- File naming formats with rename preview, a recycle bin and disk rescans
- Podcasts: RSS feeds, automatic episode downloads, retention
- Books and audiobooks: Open Library metadata, quality profiles with format preferences and
  upgrades, manual and automatic search with rejection reasons, blocklist
- Indexers: Prowlarr, Torznab, Newznab (with presets for common usenet indexers). Download clients: qBittorrent, Transmission, Deluge, SABnzbd, NZBGet, Torrent Blackhole, Usenet Blackhole
- Login: Forms, Basic, OIDC single sign-on (Authentik, Keycloak, Authelia …) or External (reverse proxy), optionally not required for local addresses
- Live queue with speed, time left, pause/resume, retry and manual import of blocked downloads
- Import with hardlinks when possible (all parts of multi-file audiobooks), remote path mappings
- Watched folders: books and audiobooks dropped there by other tools are matched and imported; unmatched items wait for a manual import
- Activity history with filters, Wanted (missing and cutoff unmet), authors, podcast calendar
- System: status with disk space and client state, health checks, tasks, backups, update check, searchable logs and events
- Notifications: Discord, Telegram, webhook
- Arr-style settings, REST API with API key and OpenAPI document, backups

## Planned

- More metadata providers (Hardcover, Google Books, Audnexus, Podcast Index)
- Renaming options, author and series monitoring, book release dates in the calendar

## Development

Requirements: [.NET 10 SDK](https://dotnet.microsoft.com/download) and Node.js 24.

```sh
dotnet test                              # backend tests
dotnet run --project src/Pagearr.Host    # backend on http://localhost:8585
cd frontend && npm ci && npm run dev     # UI with hot reload, proxies to the backend
```

Settings are read from environment variables:

| Variable | Default | Meaning |
|---|---|---|
| `PAGEARR_CONFIG_DIR` | `%APPDATA%/Pagearr` or `~/.config/Pagearr`, `/config` in Docker | Database, logs, backups |
| `PAGEARR_PORT` | `8585` | HTTP port |
| `PAGEARR_POSTGRES_HOST` | unset (SQLite) | Use PostgreSQL instead of SQLite |
| `PAGEARR_POSTGRES_PORT` / `_USER` / `_PASSWORD` / `_DATABASE` | `5432` / `pagearr` / empty / `pagearr` | PostgreSQL connection |

On first start Pagearr asks you to create the login account. The API key for other apps and
scripts is under **Settings → General** and is sent in the `X-Api-Key` header. The OpenAPI
document is served at `/api/v1/openapi.json` (sign-in or API key required).

See [CONTRIBUTING.md](CONTRIBUTING.md) before opening a pull request.

## Installation

A multi-arch image (`linux/amd64`, `linux/arm64`) is built from the [Dockerfile](Dockerfile).
The image is on Docker Hub: [`aceboyden/pagearr`](https://hub.docker.com/r/aceboyden/pagearr) (`:beta` during the beta,
or a fixed version like `:0.1.0-beta.1`), for `linux/amd64` and `linux/arm64`.

```yaml
services:
  pagearr:
    image: aceboyden/pagearr:beta
    container_name: pagearr
    user: "1000:1000"   # owner of your media folders (no PUID/PGID)
    environment:
      - TZ=Europe/Oslo
    volumes:
      - ./config:/config
      - /data:/data   # media and downloads, same path as in your download client
    ports:
      - "8585:8585"
    restart: unless-stopped
    stop_grace_period: 30s
```

Or with `docker run`:

```sh
docker run -d --name pagearr --user 1000:1000 -e TZ=Europe/Oslo -p 8585:8585 -v "$(pwd)/config:/config" -v /data:/data --restart unless-stopped --stop-timeout 30 aceboyden/pagearr:beta
```

Then open `http://<host>:8585`. Full guide (Unraid, permissions, PostgreSQL, upgrading, backup):
[docs/installation.md](docs/installation.md).

## AI assistance

This project is developed with assistance from AI tools. AI-assisted contributions are reviewed,
tested and maintained by the project maintainers.

## Support

If you like the project, you can [buy me a coffee](https://buymeacoffee.com/revdal).

## Acknowledgements

Pagearr's architecture and workflows are inspired by Sonarr, Radarr, Prowlarr and the retired
Readarr, and the web interface is adapted from Sonarr v5 (see [NOTICE](NOTICE.md)). Pagearr is an
independent project and is not affiliated with the Servarr team.

## License

[GPL-3.0-or-later](LICENSE).
