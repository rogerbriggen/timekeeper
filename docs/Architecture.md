# Architecture

```
Timekeeper.Core    Model, calculation, export, sync client. No UI, no browser, no database.
Timekeeper.UI      Razor class library: pages, components, texts, application services.
Timekeeper.Web     Blazor WebAssembly host (PWA): IndexedDB, file download, manifest, service worker.
Timekeeper.Server  ASP.NET Core: sync API, stamp endpoint, SQLite or SQL Server, serves Timekeeper.Web.
```

References: `UI -> Core`, `Web -> UI`, `Server -> Core, Web`.

A MAUI Blazor Hybrid app can reuse `Core` and `UI`. It has to implement the host interfaces: `IEntryStore`,
`ISettingsStore` and `IPlatform`. Nothing in `UI` may therefore use browser storage, JavaScript or
`WebAssembly` packages directly.

## Rules

### Time

- A timestamp is a local time with its UTC offset, cut to the whole minute. `TimeEntry.Date` is the local date of the timestamp.
- A day is self-contained. Its timestamps are sorted by instant and paired 1–2, 3–4, ...
- An open last timestamp runs until now if the day is today (never less than zero), otherwise it counts zero and the day is incomplete.
- An inactive timestamp (`IsInactive`) is only shown. It is left out of pairs, totals, state, due days and the first recorded day. Activating or editing it makes it a normal timestamp.
- Worked time = sum of slices + sum of durations (which may be negative).
- A period's target only includes days that are due. Not due are future days without entries, and days before the first entry ever recorded.
- "Now" and the local time zone always come from an injected `TimeProvider`.

### Changes

- Every change goes through `EntryFactory` (Core), which validates and sets `ModifiedAt` to `max(now, previous + 1 ms)`. An edit is therefore always newer than what it replaces, even if the clocks of two devices differ.
- Deleting sets `IsDeleted` and keeps the entry as a tombstone.

### Sync

- Offline first: the app reads and writes only the local store. Sync runs in the background and its failure never blocks the user.
- `POST /api/v1/sync` pushes up to 500 local changes and returns everything above the client's cursor, in pages.
- Last write wins by `ModifiedAt`. If equal, the version on the server stays. If a pushed entry loses, the response contains the server version.
- The server gives each accepted change a revision from a counter per user, in the same transaction as the change. The cursor is the highest revision received.
- Each user's data set has a random id. If the client's id differs (other server, other key, restored database), the server answers `ResetRequired`; the client marks everything dirty and starts from cursor 0.
- Settings are not synced.

### Database

- `UserDataWriter` is the only way to the data, also for reading. It runs each request in one transaction which holds a lock of the user, so that revisions become visible in the order of their assignment. `IWriteTransactions` contains what depends on the database.
- **SQLite** is the default. `BEGIN IMMEDIATE` takes the write lock of the whole file. Migrations run when the server starts.
- **SQL Server / Azure SQL** locks only the row of the user, with `UPDLOCK, HOLDLOCK`. If the row does not exist yet, this locks the gap in which it would be, so that two first requests cannot both create it.
- A free or serverless Azure SQL database pauses itself. The first connection wakes it up, fails and has to be repeated for up to a minute. Each time it wakes up costs a part of the free amount. The server therefore uses it only for authenticated requests: migrations run with the first of them, not at the start, and `/health` does not check the database.
- Only opening the connection is repeated. After that it could be unknown whether something was already saved; a repeated stamp would then be there twice. If the database stays away, the API answers with 503.
- `SqlServerDbContext` derives from `TimekeeperDbContext` because EF Core finds migrations by the type of the context. It adds only what a key in SQL Server needs: a maximum length and a collation which distinguishes upper and lower case like SQLite.

### Authentication

- The API only depends on the claim `NameIdentifier` of the authenticated user, read through `ICurrentUser`. All rows carry that user id.
- `ApiKey` (header `X-Api-Key`) maps the configured key to the configured user id. It always exists.
- `Session` exists only if Entra is configured. The server itself signs the user in (`GET /api/auth/signin`, OpenID Connect, ID token by form post) and issues an `HttpOnly`, `SameSite=Strict` cookie for 90 days. The one allowed account is mapped to the same configured user id, so both ways lead to the same data.
- The app never sees a token. That is safer than tokens in the browser, and their refresh would require a new sign-in every day. No client secret is needed, because the server calls no other API.
- The policy `TimekeeperApi` (sync) accepts both schemes, `TimekeeperApiKey` (stamps) only the key: that endpoint accepts requests without a JSON body, which a foreign page could send together with a cookie.
- The keys which protect the cookies are files, so that sessions survive a new container: next to the SQLite file, or in `KeysPath`. They are not in SQL Server, because then every start of the server would wake up a paused database.
- The app asks `GET /api/v1/session` what is available. `SyncSettings.UseAccount` selects the session instead of the key, `SyncAuthenticator` applies it.
- The cookie works only for the app which the server itself provides. An app on another origin uses the key. For a MAUI app add `AddJwtBearer` as another scheme of `TimekeeperApi` and another `ISyncAuthenticator`.

### Links and shortcuts

- `/add` adds the current time, `/add?date=2026-12-24&time=08:15&note=Text` a specific one. The page then replaces itself in the browser history, so that a reload does not add another timestamp, and offers to undo.
- `POST /api/v1/stamps` does the same directly in the backend, for iPhone Shortcuts.
- Both accept `inactive`, for automations whose time is only approximate.
