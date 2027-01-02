# API for other programs

Everything the web interface does goes through the same REST API that your program can use. This page covers how
to sign in, how to add books and follow downloads, and the Arr-compatible API that lets existing tools work
with Pagearr without changes.

| Base address | For |
|---|---|
| `/api/v1` | Pagearr's own API: request managers, scripts, mobile apps |
| `/arr/api/v1` | [Arr-compatible API](#arr-compatible-api): indexer managers and dashboards |
| `/feed/v1/calendar/pagearr.ics` | [Calendar feed](#calendar-feed) |
| `/ping` | Is Pagearr running? No sign-in needed |

The full list of endpoints and fields is the OpenAPI document at `/api/v1/openapi.json`. You can generate a
client from it.

## Sign-in

Send the API key from **Settings → General** in a header, or as a query parameter where headers are not possible:

```sh
curl -H "X-Api-Key: $KEY" http://localhost:8585/api/v1/system/status
curl "http://localhost:8585/feed/v1/calendar/pagearr.ics?apikey=$KEY"
```

The key gives full access. Keep it on the server side of your program and out of logs, and prefer the header.
A missing or wrong key gives `401`.

## Conventions

- JSON in and out, `camelCase` names, dates in UTC (ISO 8601).
- Enums are text: `mediaType` is `book`, `audiobook` or `podcast`.
- Invalid input gives `400` with an `errors` object (field → messages) that can be shown to the user.
- Fields may be added at any time, so ignore the ones you do not know. Removing or changing one means a new
  version in the address.

## Add a book and have it downloaded

This is the whole flow for a request manager.

**1. Read the choices once.** Both lists contain a `mediaType`; use entries that match what you add.

```sh
curl -H "X-Api-Key: $KEY" http://localhost:8585/api/v1/rootfolder
curl -H "X-Api-Key: $KEY" http://localhost:8585/api/v1/qualityprofile
```

**2. Search** by title, author or ISBN. Each result has a `foreignId`, which identifies the work.

```sh
curl -H "X-Api-Key: $KEY" "http://localhost:8585/api/v1/book/lookup?term=the%20hobbit&mediaType=book"
```

**3. Check if it is there already.** The answer is a list, empty when the book is not in the library.
`fileCount` above 0 means it is available. The ebook and the audiobook of a work are two separate items.

```sh
curl -H "X-Api-Key: $KEY" "http://localhost:8585/api/v1/book?foreignId=openlibrary:OL27482W&mediaType=audiobook"
```

**4. Add it.** `searchNow` starts a search right away. `tags` is optional, comma-separated text.

```sh
curl -X POST -H "X-Api-Key: $KEY" -H "Content-Type: application/json" http://localhost:8585/api/v1/book -d '{
  "foreignId": "openlibrary:OL27482W",
  "mediaType": "book",
  "rootFolderId": 1,
  "qualityProfileId": 1,
  "monitored": true,
  "searchNow": true,
  "tags": "requested"
}'
```

The answer is `201` with the book, including its `id`.

**5. Follow it** with a [webhook](#webhooks), or by asking for `/api/v1/book/{id}` (`fileCount`) and
`/api/v1/queue/book` (`bookId`, `status`, `size`, `remaining`, `etaSeconds`, `message`).

`DELETE /api/v1/book/{id}` removes the book from the library again.

Podcasts are added by feed address with `POST /api/v1/podcast`; `GET /api/v1/podcast/lookup?term=` finds feeds.

## Books in a series

`GET /api/v1/series?name=Dune&mediaType=book` lists every known book of a series in order. `bookId` is the book in the
library, and null when you do not have it.

## Follow authors, series and lists

`POST /api/v1/follow` adds new books on its own. `kind` is `author`, `series` or `list`; for a list, `foreignId` is
its address. With `newOnly`, only books that appear from now on are added.

```json
{
  "kind": "author",
  "foreignId": "openlibrary:OL26320A",
  "name": "J. R. R. Tolkien",
  "mediaType": "book",
  "rootFolderId": 1,
  "qualityProfileId": 1,
  "newOnly": true
}
```

`GET`, `POST`, `PUT` and `DELETE` on `/api/v1/autotagging` manage the rules that give books tags.

## Commands

Longer work runs as a command. Start it with `POST /api/v1/command` and follow it at `/api/v1/command/{id}`.

```json
{ "name": "BookSearch", "itemId": 12 }
```

| Name | Does |
|---|---|
| `BookSearch` | Searches for one book (`itemId`) |
| `MissingBookSearch` | Searches for all monitored books without files |
| `RssSync` | Reads new releases from the indexers |
| `RescanBooks` | Looks for changed files on disk |
| `RefreshAuthors` | Checks followed authors, series and import lists for new books |
| `RefreshPodcasts` | Reads the podcast feeds |

## Webhooks

Add one under **Settings → Connect → Webhook** and choose the events. Pagearr sends JSON like this:

```json
{
  "eventType": "import",
  "title": "The Hobbit",
  "message": "…",
  "instanceName": "Pagearr",
  "date": "2026-01-01T12:00:00.0000000Z",
  "book": {
    "id": 12,
    "foreignId": "openlibrary:OL27482W",
    "mediaType": "book",
    "title": "The Hobbit",
    "author": "J. R. R. Tolkien",
    "year": 1937,
    "isbn": "9780261103344",
    "path": "/data/books/J. R. R. Tolkien/The Hobbit",
    "tags": ["requested"]
  }
}
```

`eventType` is one of `added`, `grab`, `import`, `importFailed`, `downloadFailed`, `manualInteraction`,
`rename`, `deleted`, `healthIssue`, `healthRestored` or `test`. `book` is `null` when the event is not about
one book. `title` and `message` are written for people; use `eventType` and `book` in code.

## Arr-compatible API

Programs that support the book manager of the Arr family (API v1) can use Pagearr as it is. Give them this
server address, with the same API key:

```
http://pagearr:8585/arr
```

**Indexer managers** can add, test, change and remove Newznab and Torznab indexers:

| Endpoint | |
|---|---|
| `GET system/status` | Version |
| `GET indexer`, `GET indexer/{id}`, `GET indexer/schema` | Read |
| `POST indexer`, `PUT indexer/{id}`, `DELETE indexer/{id}`, `POST indexer/test` | Write |

- Fields: `baseUrl`, `apiPath`, `apiKey`, `categories`, `additionalParameters`, and for Torznab also
  `minimumSeeders`, `seedCriteria.seedRatio` and `seedCriteria.seedTime`. Unknown fields are ignored.
- `categories` is one list of numbers. Pagearr uses those in the 3000 range for audiobooks and the rest for books.
  Without any for one of them, the indexer is not used for that kind.
- A saved API key is returned as `********`. Send that back to keep it.
- Errors are a list of `propertyName` and `errorMessage` with status `400`.

**Dashboards** can read `book`, `wanted/missing`, `queue/status`, `calendar`, `health`, `rootfolder`,
`qualityprofile` and `tag`.

Not included: adding books, authors and the detailed queue. Use `/api/v1` for those. The calendar holds podcast
episodes and the books whose exact release day is known.

## Calendar feed

`/feed/v1/calendar/pagearr.ics?apikey=…` gives podcast episodes and books with a known release day to calendar apps. `pastDays` and `futureDays`
(default 30) set the range.

## Something missing?

[Open an issue](https://github.com/Pagearr/Pagearr/issues) and describe what your program needs. Integrations are welcome.
