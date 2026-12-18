<p align="center"><img src="Logo/128.png" alt="Pagearr logo" width="128" height="128"></p>

# Pagearr

Self-hosted manager and automation for **books, audiobooks and podcasts**, in one application.
Inspired by [Sonarr](https://github.com/Sonarr/Sonarr) and [Radarr](https://github.com/Radarr/Radarr),
and built to sit next to them and [Prowlarr](https://github.com/Prowlarr/Prowlarr) in the Arr ecosystem.

> **Status: early development.** Nothing is usable yet. Do not point it at a real library.

## Planned

- Books, audiobooks and podcasts as sections of one app, with one database, API and container
- Pluggable metadata providers (Open Library, Hardcover, Google Books, Audnexus, Podcast Index, RSS)
- Prowlarr, Newznab/Torznab indexers and download clients (qBittorrent, SABnzbd, more later)
- Root folders, quality profiles, renaming, library import and an Arr-style settings experience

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

## Docker

A multi-arch image (`linux/amd64`, `linux/arm64`) is built from the [Dockerfile](Dockerfile).
It runs as a non-root user without a shell; set `user:` to the owner of your folders instead of
PUID/PGID. See [docker-compose.example.yml](docker-compose.example.yml).

## AI assistance

This project is developed with assistance from AI tools. AI-assisted contributions are reviewed,
tested and maintained by the project maintainers.

## Support

If you like the project, you can [buy me a coffee](https://buymeacoffee.com/revdal).

## Acknowledgements

Pagearr's architecture and workflows are inspired by Sonarr, Radarr, Prowlarr and the retired
Readarr. Pagearr is an independent project and is not affiliated with the Servarr team.

## License

[GPL-3.0-or-later](LICENSE).
