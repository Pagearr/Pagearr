<p align="center"><img src="Logo/128.png" alt="Pagearr logo" width="128" height="128"></p>

# Pagearr

Self-hosted manager and automation for **books, audiobooks and podcasts**, in one application.
Inspired by [Sonarr](https://github.com/Sonarr/Sonarr) and [Radarr](https://github.com/Radarr/Radarr),
and built to sit next to them and [Prowlarr](https://github.com/Prowlarr/Prowlarr) in the Arr ecosystem.

> **Built with help from [Claude Code](https://claude.com/claude-code), reviewed by humans, and looking for
> more developers.** See [how AI is used](#ai-assistance) and [how you can help](#help-wanted).

![The library in dark mode](docs/screenshots/library.png)

## Features

**Library**

- Books, audiobooks and podcasts as sections of one app, with one database, API and container
- Follow an author, a series, an Apple Books chart or a list on Open Library or Hardcover, and new books are added on their own
- Writes `metadata.opf` and the cover next to your files for Audiobookshelf and Calibre, and can import extra files
  such as cue sheets and PDFs (both optional)
- Poster, overview and table views, sorting, filters, and editing many books at once
- Series pages with every book in order, so you see which ones you lack and which is next
- Moving from Readarr: follows your authors and adds the books you still want
- Correct a book by hand or match it with another search result, with narrator and length for audiobooks
- Import of an existing library, disk rescans, naming formats with rename preview, and a recycle bin
- Podcasts: RSS feeds, automatic episode downloads and retention

**Finding and downloading**

- New releases are grabbed as they appear (RSS sync), with a scheduled search as backup
- Quality profiles with upgrades, custom formats with scores, delay profiles, release profiles, tags and auto tagging
- Manual search that shows why a release was rejected, and a blocklist
- Indexers: Prowlarr, or add them directly: Newznab and Torznab (with ready-made settings), MyAnonamouse, FileList, Nyaa,
  IP Torrents, TorrentLeech and any torrent RSS feed
- Download clients: qBittorrent, Transmission, Deluge, rTorrent, aria2, SABnzbd, NZBGet and blackhole folders
- Hardlinks when possible, multi-file audiobooks, remote path mappings and watched folders

**Everything around it**

- Notifications: Discord, Telegram, email, ntfy, Pushover, Gotify, Slack, Apprise, Pushbullet, Prowl, Pushcut,
  Simplepush, Join, Signal and webhook
- Audiobookshelf, Kavita, Jellyfin, Emby and Plex can be told to scan their library after an import
- English and Norwegian interface, and [one file](CONTRIBUTING.md#translations) to add another language
- Live updates in the browser, saved library filters, HTTPS, and a URL base for use behind a reverse proxy
- Sign-in with forms, Basic, OIDC single sign-on (Authentik, Keycloak, Authelia …) or a reverse proxy
- Health checks, scheduled tasks, logs, scheduled database backups, and one before every upgrade that changes the database
- REST API with API key and OpenAPI document, an Arr-compatible API so indexer managers and dashboards work as
  they are, webhooks and a calendar feed ([docs](docs/api.md))
- SQLite by default, PostgreSQL if you want it

| | |
|---|---|
| ![Book page](docs/screenshots/book.png) | ![Light theme](docs/screenshots/light.png) |

## Good to know

- Book data comes from [Open Library](https://openlibrary.org), with Apple Books when it finds nothing. Hardcover and Google Books
  can be added with your own free key, and Audible without one for audiobooks with narrator, length and series. Open Library is free and open, but some books
  have a different title, cover or language than you expect.
- The calendar only shows books whose exact release day is known. For many books Open Library only has the year.
- rTorrent and aria2 cannot delete files, so finished downloads stay on disk when Pagearr removes them there.
- The interface follows the language of your browser. Choose another under Settings → UI. Logs and messages sent to
  other services are in English.

## Installation

**Unraid:** open the **Apps** tab, search for **Pagearr** and click **Install**.

**Docker:** the image is on Docker Hub: [`aceboyden/pagearr`](https://hub.docker.com/r/aceboyden/pagearr) (`:latest`,
or a fixed version like `:1.0.0`), for `linux/amd64` and `linux/arm64`.

```yaml
services:
  pagearr:
    image: aceboyden/pagearr:latest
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
docker run -d --name pagearr --user 1000:1000 -e TZ=Europe/Oslo -p 8585:8585 -v "$(pwd)/config:/config" -v /data:/data --restart unless-stopped --stop-timeout 30 aceboyden/pagearr:latest
```

Then open `http://<host>:8585`. Full guide (Unraid, permissions, PostgreSQL, upgrading, backup):
[docs/installation.md](docs/installation.md).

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
scripts is under **Settings → General** and is sent in the `X-Api-Key` header.

- [API for other programs](docs/api.md): connect your own tool, with examples
- [How Pagearr is built](docs/architecture.md): a map of the code, and how to add an indexer, client or notification

## Help wanted

Pagearr is a small project and would like help from other developers. Good places to start:

- Try it with your own indexers, download clients and library, and [report what breaks](https://github.com/Pagearr/Pagearr/issues)
- [Translations](CONTRIBUTING.md#translations): one JSON file per language, no code
- More metadata sources and import lists
- Support for Pagearr in other programs, with the [API guide](docs/api.md)
- Review of existing code, especially download client handling and import

C#, TypeScript, testing, design and documentation all help. Read [CONTRIBUTING.md](CONTRIBUTING.md) first,
and open an issue before you start on something large.

## AI assistance

Pagearr is made with help from [Claude Code](https://claude.com/claude-code), for code, tests, design and
documentation. The work is reviewed by humans, and the maintainers are responsible for what is released.
Found something that looks wrong? Please open an issue.

## Support

- Questions and ideas: [Discussions](https://github.com/Pagearr/Pagearr/discussions)
- Unraid: [support thread on the Unraid forum](https://forums.unraid.net/topic/201786-support-pagearr-books-audiobooks-and-podcasts/)
- Bugs: [Issues](https://github.com/Pagearr/Pagearr/issues)

If you like the project, you can [buy me a coffee](https://buymeacoffee.com/revdal).

## Acknowledgements

Pagearr's architecture and workflows are inspired by Sonarr, Radarr, Prowlarr and the retired
Readarr, and the web interface is adapted from Sonarr v5 (see [NOTICE](NOTICE.md)). Pagearr is an
independent project and is not affiliated with the Servarr team.

## License

[GPL-3.0-or-later](LICENSE).
