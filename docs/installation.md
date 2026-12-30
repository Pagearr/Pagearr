# Installation

Pagearr runs as a single Docker container. The web UI listens on port 8585.

## Requirements

- Docker (with Compose for the compose route), on `linux/amd64` or `linux/arm64`
- A folder for Pagearr's data (`/config`) and a folder for each library you want to manage
- The image: [`aceboyden/pagearr`](https://hub.docker.com/r/aceboyden/pagearr)

Image tags:

| Tag | What it is |
|---|---|
| `:latest` | Newest stable release |
| `:1.0` | Newest fixes for 1.0 |
| `:1.0.0` | A fixed version; pin this if you want to upgrade on your own schedule |
| `:beta` | Newest build, including betas of the next version |

## Docker Compose

Save as `docker-compose.yml` (also available as
[docker-compose.example.yml](../docker-compose.example.yml)):

```yaml
services:
  pagearr:
    image: aceboyden/pagearr:latest
    container_name: pagearr
    user: "1000:1000"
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
  -v /data:/data \
  --restart unless-stopped \
  --stop-timeout 30 \
  aceboyden/pagearr:latest
```

## Unraid

Open the **Apps** tab (Community Applications), search for **Pagearr** and click **Install**. Set the
**Data** path to the same share your download client uses. The template already sets `--user 99:100`.

Or fill in **Add Container** by hand with these values:

| Field | Value |
|---|---|
| Repository | `aceboyden/pagearr:latest` |
| Port | host `8585` to container `8585` |
| Path | `/config` to `/mnt/user/appdata/pagearr` |
| Path | `/data` to your data share, e.g. `/mnt/user/data/` (the same `/data` your download client and Radarr/Sonarr use) |
| Variable | `TZ` = your time zone |
| Extra parameters | `--user 99:100` (Unraid's `nobody:users`) |

## Synology and other platforms

Use the same values as above: image, port 8585, `/config` and library volumes, and a user that
owns those folders. On Synology that means a shared folder for `/config`, your media shares for
the libraries, and `user` set to the UID:GID of the account that owns them.

## First start

1. Open `http://<host>:8585`.
2. Create the login account when asked.
3. Add root folders under **Settings > Media Management**, using the container paths
   (for example `/data/media/books`, `/data/media/audiobooks`, `/data/media/podcasts`). Create the
   folders first if they do not exist.
4. Podcasts: **Podcasts > Add New**, search by name (Apple's podcast directory) or paste an RSS URL.
5. Books and audiobooks: add an indexer under **Settings > Indexers** (Prowlarr is easiest: URL
   like `http://prowlarr:9696` and its API key) and a download client under
   **Settings > Download Clients** (for example qBittorrent, Transmission, Deluge, rTorrent, SABnzbd or NZBGet), press **Test** on both, then
   **Books > Add New**. Pagearr reads new releases from your indexers every
   15 minutes (RSS sync) and searches every 6 hours, or press **Search** on a book.

The API key is under **Settings > General** and is sent in the `X-Api-Key` header.

What works today: podcasts (feeds refreshed hourly, new episodes downloaded automatically,
retention), books and audiobooks (Open Library metadata, following authors and series, search, download,
import and upgrades), notifications, login and API key, and system status, tasks, logs and backup.

## Importing an existing library

Already have books or audiobooks on disk? Add the folder as a root folder, then open **Books** or **Audiobooks** → **Library Import**. Pagearr lists every folder that is not in the library yet (`Author/Title` or just `Title`), looks up a match for each one, and imports the ones you tick. The files stay where they are; nothing is moved or renamed.

## Moving from Readarr

1. Import the files first: add your Readarr folder as a root folder and use **Library Import**, as above.
2. Open **Settings > Import Lists > Move from Readarr**, and enter the address of Readarr and its API key.
3. Choose what to move. Monitored authors are followed for new books, and monitored books without a file are added as
   wanted. Pagearr finds them again by title and author, and lists the ones it could not find.

Pagearr only reads from Readarr. Indexers come from Prowlarr, or are added again under **Settings > Indexers**.

## Better audiobook data

Add **Audible** under **Settings > Metadata**. It is asked first for audiobooks, so searches for them show narrator and length, and new books get the series and cover of the audiobook. It needs no account.
It is not on by default, as Audible does not document this service and may change it.

## When a book has the wrong details

Open the book and choose **Correct Details**. Search and pick the right book to fill in the fields, or type them
yourself, and save. Your changes stay: Pagearr does not fetch the details of a book again. The folder and files keep
their names; use **Preview Rename** to rename the files.

## Importing downloads

When a download finishes, Pagearr reads it from the path the download client reports. That path
must exist inside the Pagearr container:

- Easiest: mount the same `/data` folder in Pagearr and the download client (as in the
  examples), so downloads have the same path in both, like `/data/torrents/books`.
- Different paths: add a **Remote Path Mapping** under **Settings > Download Clients**
  (host as in the client settings, the client's path, and the same folder as Pagearr sees it).
- Pagearr hardlinks the file into the library when downloads and library are on the same
  filesystem and the same mount, otherwise it copies. Torrents keep seeding either way.
- If an import fails, **Queue** shows the reason and **System > Status** shows a warning.
- Separate folders for ebooks and audiobooks: set **Category** (e.g. `ebooks`) and **Audiobook
  Category** (e.g. `audiobooks`) on the download client, and give those categories their own save
  paths in the client (e.g. `/data/torrents/ebooks` and `/data/torrents/audiobooks`).

A layout that works well with Sonarr, Radarr and Audiobookshelf:

```text
/data/media/ebooks        /data/torrents/ebooks        /data/usenet/complete/ebooks
/data/media/audiobooks    /data/torrents/audiobooks    /data/usenet/complete/audiobooks
/data/media/podcasts
```

## Folders and permissions

Pagearr runs as a non-root user (UID 1654 by default). There is no PUID/PGID. Set
`user: "1000:1000"` (compose) or `--user 1000:1000` (docker run) to the owner of your media
folders.

- `/config` must be writable by that user, e.g. `chown -R 1000:1000 ./config`.
- Library folders must be writable by that user too, or downloads fail.
- Inside Pagearr always use the **container** path (`/data/media/books`), never the host path
  (`/mnt/user/data/media/books`).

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

## HTTPS (optional)

A reverse proxy is the usual way to get HTTPS. To let Pagearr do it, mount a certificate as a PFX file and set:

| Variable | Default |
|---|---|
| `PAGEARR_SSL_CERT_PATH` | unset (no HTTPS) |
| `PAGEARR_SSL_CERT_PASSWORD` | empty |
| `PAGEARR_SSL_PORT` | `8586` |

HTTP stays open on `PAGEARR_PORT`, because the container's health check uses it. Only publish the HTTPS port if
nothing else should reach it. Restart Pagearr when the certificate is renewed.

## Outgoing proxy (optional)

Pagearr uses the standard variables `HTTP_PROXY`, `HTTPS_PROXY` and `ALL_PROXY`, such as
`HTTPS_PROXY=http://user:password@proxy:3128` or `ALL_PROXY=socks5://proxy:1080`. List your own services in
`NO_PROXY`, such as `NO_PROXY=localhost,prowlarr,qbittorrent`. The proxy looks up addresses itself, so Pagearr
cannot stop a podcast feed from pointing to an address inside the proxy's network. The proxy for podcasts and covers
cannot be on `localhost`.

## Reverse proxy

A domain of its own, such as `pagearr.example.com`, needs no settings in Pagearr. To use a path on a shared domain,
such as `example.com/pagearr`, set `PAGEARR_URL_BASE=/pagearr` and restart. The proxy must pass the path on unchanged:

```nginx
location /pagearr/ {
    proxy_pass http://pagearr:8585;
    proxy_set_header Host $host;
    proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
}
```

API addresses get the same prefix, for example `/pagearr/api/v1`. With single sign-on, include the path in the
Application URL under Settings > General.

## Upgrading

```sh
docker compose pull
docker compose up -d
```

With `docker run`: `docker pull <image>`, then `docker rm -f pagearr` and run the same command
again. Database migrations run automatically at start. With SQLite, Pagearr first saves a copy of the
database under **System > Backup** when the new version changes it. To go back to an older version,
restore that copy and use the older image tag. With PostgreSQL, take a backup yourself.

## Backup and restore

- Backup: **System > Backup**. A backup runs weekly and is kept for 28 days; change both
  under **Settings > General**.
  You can also stop the container and copy `/config`.
- Restore: **System > Backup**, restore the backup, then restart the container.

## Troubleshooting

- Logs: `docker logs pagearr` and the files in `/config/logs`. System > Logs shows them in the UI.
- The container has a built-in health check: `docker ps` shows `healthy` or `unhealthy`.
- Won't start or can't save: see [Folders and permissions](#folders-and-permissions).
- Slow or unclean stop: keep `stop_grace_period: 30s` so Pagearr can shut down gracefully.
- Podcast not found: try pasting the RSS URL instead of searching.

## Login and single sign-on

**Settings > General > Security** chooses how Pagearr asks for a login:

- **Forms**: Pagearr's own login page (default).
- **Basic**: the browser's login popup. Useful for simple scripts.
- **OIDC**: sign in through an identity provider such as Authentik, Keycloak or Authelia.
  Create an OAuth2/OpenID client there with the redirect URI shown in Pagearr
  (`https://<your-pagearr>/signin-oidc`), then enter the issuer URL, client ID and client
  secret. Behind a reverse proxy, set **Application URL** to the public address. The password
  login stays available as a fallback.
- **External**: no login in Pagearr. Only use this when a reverse proxy protects every route
  and Pagearr cannot be reached any other way.

**Authentication Required: Disabled for Local Addresses** skips the login for requests from
your own network (127.0.0.1, 10.x, 172.16-31.x, 192.168.x). Requests that come through a reverse
proxy always need a login. Other apps use the API key in either case.

Security notes:

- With **OIDC**, everyone your identity provider lets sign in to the Pagearr application becomes
  an administrator. Limit access in the provider (for example an Authentik group binding).
- With **External**, anyone who can reach port 8585 directly is an administrator. Do not publish
  the port; only the reverse proxy should reach Pagearr.
- **Disabled for Local Addresses** only applies when Pagearr is opened by IP address, `localhost`
  or the host name in **Application URL**. On Docker Desktop, rootless Docker or with Docker's
  userland proxy, every connection can look like it comes from the local Docker network
  (172.17.x.x); do not use this option there if the port is reachable from outside.
- Changes through the API from other web sites are blocked. Scripts and apps use the API key
  (`X-Api-Key` header).
