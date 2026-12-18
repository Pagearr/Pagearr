# Installation

Pagearr runs as a single Docker container. The web UI listens on port 8585.

## Requirements

- Docker (with Compose for the compose route), on `linux/amd64` or `linux/arm64`
- A folder for Pagearr's data (`/config`) and a folder for each library you want to manage
- The image: `registry.revdal.no/pagearr/pagearr:develop`, built by GitLab CI on every push to `main`

The registry is **private until the first public release**, so pulling the image needs access
to it. Until then you can build it yourself from the repository root:

```sh
docker build -t pagearr:local .
```

Then use `pagearr:local` as the image name in the examples below.

After the first public release, release tags `vX.Y.Z` produce the tags `:X.Y.Z`, `:X.Y` and
`:latest`, and public images and an Unraid Community Applications listing follow.

## Docker Compose

Save as `docker-compose.yml` (also available as
[docker-compose.example.yml](../docker-compose.example.yml)):

```yaml
services:
  pagearr:
    image: registry.revdal.no/pagearr/pagearr:develop   # or pagearr:local
    container_name: pagearr
    user: "1000:1000"
    environment:
      - TZ=Europe/Oslo
    volumes:
      - ./config:/config
      - /data/media/podcasts:/podcasts
    ports:
      - "8585:8585"
    restart: unless-stopped
    stop_grace_period: 30s
```

```sh
mkdir -p config && chown -R 1000:1000 config
docker compose up -d
```

## docker run

```sh
mkdir -p config && chown -R 1000:1000 config
docker run -d --name pagearr \
  --user 1000:1000 \
  -e TZ=Europe/Oslo \
  -p 8585:8585 \
  -v "$(pwd)/config:/config" \
  -v /data/media/podcasts:/podcasts \
  --restart unless-stopped \
  --stop-timeout 30 \
  registry.revdal.no/pagearr/pagearr:develop
```

## Unraid

For now, use the Docker tab and **Add Container** with these values:

| Field | Value |
|---|---|
| Repository | `registry.revdal.no/pagearr/pagearr:develop` |
| Port | host `8585` to container `8585` |
| Path | `/config` to `/mnt/user/appdata/pagearr` |
| Path | `/podcasts` to your podcast share, e.g. `/mnt/user/media/podcasts` |
| Variable | `TZ` = your time zone |
| Extra parameters | `--user 99:100` (Unraid's `nobody:users`) |

A Community Applications listing (install from the Apps page) comes with the public release.

## Synology and other platforms

Use the same values as above: image, port 8585, `/config` and library volumes, and a user that
owns those folders. On Synology that means a shared folder for `/config`, your media shares for
the libraries, and `user` set to the UID:GID of the account that owns them.

## First start

1. Open `http://<host>:8585`.
2. Create the login account when asked.
3. Add a root folder under **Settings > Media Management**, using the container path
   (e.g. `/podcasts`).
4. Add a podcast: search by name (Apple's podcast directory) or paste an RSS URL.

The API key is under **Settings > General** and is sent in the `X-Api-Key` header.

What works today: podcasts (feeds refreshed hourly, new episodes downloaded automatically into
the root folder, retention keeps the newest N episodes), login and API key, and system status,
tasks, logs and backup. Books and audiobooks are coming.

## Folders and permissions

Pagearr runs as a non-root user (UID 1654 by default). There is no PUID/PGID. Set
`user: "1000:1000"` (compose) or `--user 1000:1000` (docker run) to the owner of your media
folders.

- `/config` must be writable by that user, e.g. `chown -R 1000:1000 ./config`.
- Library folders must be writable by that user too, or downloads fail.
- Inside Pagearr always use the **container** path (`/podcasts`), never the host path
  (`/data/media/podcasts`).

`/config` contains `pagearr.db`, `logs/`, `Backups/`, `MediaCover/` and `keys/`.

If you see "cannot write" or "permission denied" in the logs: check that the `user` matches the
owner of the host folder (`ls -ln`), then fix with `chown -R <uid>:<gid> <folder>`.

## PostgreSQL (optional)

SQLite is the default and needs no setup. To use PostgreSQL, set:

| Variable | Default |
|---|---|
| `PAGEARR_POSTGRES_HOST` | unset (SQLite) |
| `PAGEARR_POSTGRES_PORT` | `5432` |
| `PAGEARR_POSTGRES_USER` | `pagearr` |
| `PAGEARR_POSTGRES_PASSWORD` | empty |
| `PAGEARR_POSTGRES_DATABASE` | `pagearr` |

Pagearr's built-in backup only covers SQLite. With PostgreSQL, back up the database yourself.
`PAGEARR_PORT` (default `8585`) changes the HTTP port.

## Upgrading

```sh
docker compose pull
docker compose up -d
```

With `docker run`: `docker pull <image>`, then `docker rm -f pagearr` and run the same command
again. Database migrations run automatically at start. Take a backup first.

## Backup and restore

- Backup: **System > Backup**. A backup runs weekly automatically and is kept for 28 days.
  You can also stop the container and copy `/config`.
- Restore: **System > Backup**, restore the backup, then restart the container.

## Troubleshooting

- Logs: `docker logs pagearr` and the files in `/config/logs`. System > Logs shows them in the UI.
- The container has a built-in health check: `docker ps` shows `healthy` or `unhealthy`.
- Won't start or can't save: see [Folders and permissions](#folders-and-permissions).
- Slow or unclean stop: keep `stop_grace_period: 30s` so Pagearr can shut down gracefully.
- Podcast not found: try pasting the RSS URL instead of searching.
