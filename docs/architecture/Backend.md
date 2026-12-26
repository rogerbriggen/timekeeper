# Backend structure

[← Architecture](../Architecture.md)

`Timekeeper.Server` is a single ASP.NET Core process with minimal APIs and EF Core. It has no background jobs and keeps no state in
memory apart from caches, so it can be stopped at any time.

It uses the workstation garbage collector instead of the server one, which is the default for ASP.NET Core and meant for many parallel
requests. For one user the server needs less memory that way, which matters on a NAS, a small VM or App Service Free. The project file
sets it; `DOTNET_gcServer=1` in the environment restores the default without a new build.

## Building blocks

```mermaid
flowchart LR
    syncep["SyncEndpoint"] --> syncsvc["SyncService"]
    syncep --> syncval["SyncRequestValidator"]
    stampep["StampEndpoint"] --> stampsvc["StampService"]
    stampep --> reader["StampRequestReader"]
    syncep --> current["ICurrentUser"]
    stampep --> current
    syncsvc --> writer["UserDataWriter"]
    stampsvc --> writer
    writer --> tx["IWriteTransactions"]
    writer --> ctx["TimekeeperDbContext"]
```

The code is organized by feature. An endpoint handles HTTP, a service contains the logic, and `UserDataWriter` is the only way to the data.
Around them are the [authentication](#authentication) (`Auth`), the [configuration](#configuration) (`Options`), and CORS and response headers
(`Hosting`).

[Program.cs](../../src/Timekeeper.Server/Program.cs) puts everything together.

## Request pipeline

```mermaid
flowchart TB
    req(["Request"]) --> h["Response headers"]
    h --> p["Only for /api: problem details for empty errors,<br/>503 if the database is not available"]
    p --> r["Routing, CORS"]
    r --> an["Authentication, also handles /api/auth/callback"]
    an --> az["Authorization"]
    az --> api["API"]
    az --> health["/health"]
    az --> nf["unknown /api path<br/>404"]
    az --> static["files of the app,<br/>index.html for deep links"]
```

- The [response headers](#response-headers) are set first, so that errors have them too.
- Unknown paths under `/api` have their own endpoint. Otherwise they would be answered with `index.html`.

## Response headers

`ResponseHeaders` adds them to every response:

| Header | Value | Reason |
|--------|-------|--------|
| `Content-Security-Policy` | see below | Even if foreign text got into a page as HTML, no foreign script would run, and no other site can embed the app. |
| `Permissions-Policy` | camera, microphone, location, payment and other functions are off | The app does not use them. |
| `Strict-Transport-Security` | one year, without subdomains and preloading | Browsers use only HTTPS from then on. It is sent only with HTTPS and never for `localhost`. |
| `X-Content-Type-Options` | `nosniff` | Browsers do not guess the type of a file. |
| `Referrer-Policy` | `no-referrer` | Other sites do not see the address, which can contain a date. |
| `Cache-Control` | `no-cache` for HTML, the manifest and the files of the service worker | An installed app notices an update. |

The policy forbids everything (`default-src 'none'`) and then allows only what the app needs:

- **Scripts, styles, images, manifest and service worker** only as files of the server. Inline scripts, inline styles and `style` attributes
  in the HTML are blocked. `'wasm-unsafe-eval'` allows compiling WebAssembly, but not `eval()` in JavaScript.
- **Connections** to the server itself, to any server with HTTPS, and with HTTP only to `localhost` and `127.0.0.1`. `SyncServer` in `Core`
  checks the same rule, so that the app can name the reason; change both together. The user can enter
  any server for the sync, so the server which serves the app does not know its address. The policy therefore does not prevent
  a script from sending data away; it prevents foreign scripts from running. In the environment `Development`, WebSockets to
  `localhost` are allowed too, for hot reload.
- **Forms** are not sent anywhere. The app handles them itself, and the Entra sign-in is a redirect.

Behind a reverse proxy, `ASPNETCORE_FORWARDEDHEADERS_ENABLED` has to be on. Otherwise the server does not know that the browser uses
HTTPS and omits `Strict-Transport-Security`.

The service worker stores `index.html` together with its headers. After a change of the headers, raise `headersRevision` in
`service-worker.published.js`; otherwise an installed app could keep the old ones, because the files themselves are the same.

## Endpoints

The routes which the app calls are in `ApiRoutes` in `Timekeeper.Core`.

| Endpoint | Access | Purpose |
|----------|--------|---------|
| `POST /api/v1/sync` | API key or session | Exchange changes, up to 500 entries and 2 MB per request |
| `POST /api/v1/stamps` | API key or stamp key, no session | Add one timestamp; the body is optional, up to 16 KB |
| `GET /api/v1/session` | anonymous | Is the Entra sign-in available, and who is signed in? |
| `GET /api/auth/signin` | anonymous | Starts the sign-in; 404 without Entra. The optional GUID `attempt` is returned to the app after a successful sign-in |
| `POST /api/auth/callback` | Entra | Receives the ID token; exists only with Entra |
| `POST /api/auth/signout` | anonymous | Ends the session, if there is one |
| `GET /health` | anonymous | The process is running; does not check the database |
| everything else | anonymous | Files of the app |

| Status | Meaning |
|--------|---------|
| 400 | The request is invalid. The body is a problem details document. |
| 401 | No valid key or session. |
| 413 | The body is too large. |
| 503 | The database is not available, with `Retry-After: 60`. |

CORS applies only to `sync` and `stamps`, and allows only the configured origins.

## A write request

```mermaid
sequenceDiagram
    participant E as Endpoint
    participant S as SyncService, StampService
    participant W as UserDataWriter
    participant T as IWriteTransactions
    participant DB as Database

    E->>E: validate the request
    E->>S: user id, request
    S->>W: ExecuteAsync(user id, work)
    W->>T: BeginAsync
    T->>DB: begin the transaction, lock the user
    W->>DB: load or create the row of the user
    W->>S: work(context, user)
    S->>DB: read and change entries, assign revisions
    W->>DB: save and commit
    W-->>S: result
    S-->>E: result
```

Each request runs in one transaction which holds a lock of the user, also if it only reads. Revisions therefore become visible in
the order in which they were assigned, and no client can miss one.

## Data model

```mermaid
erDiagram
    Users ||--o{ Entries : "UserId"
    Users {
        string UserId PK
        guid DatasetId "random id of the data set"
        long LastRevision "counter for the entries"
    }
    Entries {
        string UserId PK
        guid Id PK "created by the app"
        int Kind "0 timestamp, 1 duration"
        date Date "local day"
        long TimestampTicks "local time"
        int TimestampOffsetMinutes "UTC offset"
        int DurationMinutes
        string Note "up to 500 characters"
        long ModifiedAtTicks "UTC, decides conflicts"
        bool IsDeleted "tombstone"
        bool IsInactive
        long Revision "unique per user"
    }
```

- The relation is only logical; there is no foreign key.
- Times are stored as ticks, because clients compare `ModifiedAt` for equality and the value must not be rounded.
- The unique index on `UserId, Revision` serves the query of the sync.
- Settings are not in the database. Each device has its own.

## Databases

`Timekeeper:Database` selects one of two implementations. What differs is behind `IWriteTransactions`:

```mermaid
classDiagram
    class UserDataWriter {
        +ExecuteAsync(userId, work)
    }
    class IWriteTransactions {
        <<interface>>
        +BeginAsync(db, userId)
    }
    class TimekeeperDbContext {
        +Users
        +Entries
    }
    UserDataWriter --> IWriteTransactions
    UserDataWriter --> TimekeeperDbContext
    IWriteTransactions <|.. SqliteWriteTransactions
    IWriteTransactions <|.. SqlServerWriteTransactions
    TimekeeperDbContext <|-- SqlServerDbContext
```

| | SQLite (default) | SQL Server / Azure SQL |
|---|---|---|
| Lock | the write lock of the whole file, `BEGIN IMMEDIATE` | the row of the user, `UPDLOCK, HOLDLOCK` |
| Migrations | when the server starts | with the first authenticated request |
| Folder of the migrations | `Data/Migrations` | `Data/SqlServerMigrations` |
| Database not available | the server does not start | up to about a minute of retries, then 503 |

- **SQL Server lock:** if the row of the user does not exist yet, `HOLDLOCK` locks the gap in which it would be. Two first requests
  therefore cannot both create it.
- **Paused database:** a free or serverless Azure SQL database pauses itself. The first connection wakes it up, fails and has to
  be repeated for up to a minute. Each time it wakes up costs a part of the free amount. The server therefore uses it only for
  authenticated requests: migrations run with the first of them, not at the start, and `/health` does not check the database.
- **Only opening the connection is repeated.** After that it could be unknown whether something was already saved, and a repeated stamp
  would then be there twice.
- **Own context:** `SqlServerDbContext` derives from `TimekeeperDbContext` because EF Core finds migrations by the type of the context.
  It adds only what a key in SQL Server needs: a maximum length, and a collation which distinguishes upper and lower case like SQLite.

A change of the model needs a migration for both databases, see the [README](../../README.md#development).

## Authentication

```mermaid
flowchart LR
    key["X-Api-Key header"] --> s1["Scheme ApiKey"]
    key --> s3["Scheme StampApiKey"]
    cookie["Session cookie"] --> s2["Scheme Session<br/>only with Entra"]
    s1 --> p1["Policy TimekeeperApi"]
    s2 --> p1
    s1 --> p2["Policy TimekeeperApiKey"]
    s3 --> p2
    p1 --> sync["sync"]
    p2 --> stamps["stamps"]
    sync --> user["ICurrentUser<br/>claim NameIdentifier"]
    stamps --> user
```

- The API depends only on the claim `NameIdentifier`, read through `ICurrentUser`. All rows carry that user id.
- **API key:** maps the configured key to the configured user id. The scheme always exists, but without a configured key it accepts none.
- **Stamp key:** an optional second key in the same header, for automations. It has its own scheme, which only the policy of the stamps
  names. `sync` therefore rejects it, and so does every new endpoint unless its policy names the scheme. It maps to the same user id.
- **Session:** exists only if Entra is configured. The server signs the user in with OpenID Connect and issues an `HttpOnly`,
  `SameSite=Strict` cookie for 90 days. The one allowed account is mapped to the same user id, so both ways lead to the same data. A changed
  configuration also applies to existing sessions.
- **No token in the app:** that is safer than tokens in the browser, and their refresh would require a new sign-in every day. No client secret is
  needed, because the server calls no other API.
- **Stamps accept only the keys:** the endpoint accepts requests without a JSON body, which a foreign page could send together with a cookie.
- **The keys which protect the cookies are files**, so that sessions survive a new container: next to the SQLite file, or in
  `KeysPath`. They are not in SQL Server, because then every start of the server would wake up a paused database.
- **In the app:** it asks `GET /api/v1/session` what is available. `SyncSettings.UseAccount` selects the session instead of the key, and
  `SyncAuthenticator` applies it. After a successful sign-in the app does not keep the key,
  and signing out turns the sync off if it uses the session.
- **Extension for MAUI:** the cookie works only for the app which the server itself provides. For a MAUI app add `AddJwtBearer` as another
  scheme of `TimekeeperApi`, and another `ISyncAuthenticator`.

The flow of the sign-in is in the [run-time view](RuntimeView.md#sign-in-with-entra-id).

## Configuration

`TimekeeperOptions` contains all settings of the section `Timekeeper`; the [README](../../README.md#server-configuration) lists them.
`TimekeeperOptionsValidator` checks them when the server starts. A wrong configuration therefore stops the server at once instead of
causing errors later. The messages never contain the key or the connection string.

The database and the Entra sign-in are chosen while the services are registered, because their services must not exist otherwise.

## Rules

- Access the data only through `UserDataWriter`, also for reading.
- Take the user id only from `ICurrentUser`, never from the request.
- Validate entries from outside with `TimeEntryValidator`, and check new dates with `DateLimits`. The sync ignores a date outside the limits
  instead of rejecting the request, see [Domain and sync rules](DomainAndSync.md#dates-outside-the-limits).
- Put routes and contracts which the app uses into `Timekeeper.Core/Sync`, and new types into `CoreJsonContext`.
- Do not use the database before the caller is authenticated.
- Extend the `Content-Security-Policy` as little as possible if the app needs something new, and test it with a published build in the browser.
