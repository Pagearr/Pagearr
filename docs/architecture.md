# How Pagearr is built

A map for new contributors. Rules and checks are in [CONTRIBUTING.md](../CONTRIBUTING.md).

| Folder | Holds |
|---|---|
| `src/Pagearr.Host` | Web server: endpoints, sign-in, start-up |
| `src/Pagearr.Core` | All the logic: library, search, downloads, import, metadata, tasks, database |
| `src/Pagearr.Common` | Small shared helpers |
| `frontend/src/features` | The React interface, one folder per area |
| `tests` | `Core.Test` for logic, `Host.Test` for the whole app over HTTP with a temporary database |

## From search to file

1. `ReleaseService` asks the indexers and decides which releases fit. `ReleaseTitle` checks that a name is the
   right book, and every rejection carries a reason that is shown in the interface.
2. The chosen release goes to a download client, and `DownloadTracker` follows it.
3. `ImportService` hardlinks or copies the finished files into the library and names them with `BookNaming`.

`RssSync` starts at the same place with the newest releases instead of a search.

## Add an indexer, download client, notification or metadata source

These are providers. Create one class with a settings class; it is found by itself, and the settings form in the
interface is made from the `[Field]` attributes. `src/Pagearr.Core/Notifications/Discord.cs` is a short example.

- Implement `IIndexer`, `IDownloadClient`, `INotification` or `IMetadataProvider` (see `Providers/Contracts.cs`).
- Add the labels and help texts to the language files, see [Translations](../CONTRIBUTING.md#translations).
- Mark secrets with the password field type, so they never leave the server.
- A download client must never touch downloads outside Pagearr's own categories.
- Test against a fake HTTP handler, like the existing provider tests.

## Other common changes

- **Scheduled work:** implement `IPagearrTask`. It shows up under System → Tasks and can be started through the API.
- **Database:** add the next numbered migration in `Datastore/Migrations`. It must work on SQLite and PostgreSQL,
  so quote names in SQL. A backup is made before it runs.
- **API:** endpoints are in `Pagearr.Host/Api/V1`. Update [api.md](api.md) when other programs may use them.
  `Api/ArrApi.cs` must stay compatible with the tools that already use it.
