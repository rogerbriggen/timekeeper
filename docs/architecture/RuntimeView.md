# Run-time view

[← Architecture](../Architecture.md)

The first part shows the [deployment options](#deployment-options), the second the most important [scenarios](#scenarios).

## Deployment options

The app is always the same. The options differ in who serves it, where the data goes and how the user is authenticated.

| Option | App served by | Backend database | Sync with | Suitable for |
|--------|---------------|------------------|-----------|--------------|
| [1. Local](#option-1-local-development) | server | SQLite file | API key | development |
| [2. Docker or VM](#option-2-docker-or-vm-with-sqlite) | server | SQLite in a volume | API key, Entra | normal operation |
| [3. App Service](#option-3-azure-app-service-with-azure-sql) | server | Azure SQL | API key, Entra | operation without costs |
| [4. Static](#option-4-static-site-without-a-backend) | any web server | none | – | a single device |
| [5. Separate](#option-5-static-site-with-a-separate-backend) | any web server | SQLite or SQL Server | API key | app and API on different hosts |

Except on `localhost`, HTTPS is required for installation, offline use and the clipboard. The server does not handle
certificates itself; that is the task of what is in front of it.

### Option 1: local development

`dotnet run --project src/Timekeeper.Server` starts one process, which provides app and API on the same address.

```mermaid
flowchart LR
    subgraph pc["Developer PC"]
        browser["Browser<br/>app + IndexedDB"]
        server["Timekeeper.Server<br/>localhost:5080"]
        file[("data/timekeeper.db")]
    end
    browser -- "HTTP: app files, API" --> server
    server --> file
```

The service worker of a development build does nothing, so the app does not start offline.

### Option 2: Docker or VM with SQLite

[compose.yaml](../../compose.yaml) runs the server, and [compose.https.yaml](../../compose.https.yaml) adds Caddy, which gets
the certificate. Another reverse proxy works as well. [Azure.md](../Azure.md#small-vm-about-chf-13-per-month) describes this
setup on a small VM.

```mermaid
flowchart TB
    pwa["App + IndexedDB<br/>on each device"]
    shortcut["iPhone Shortcut"]
    subgraph host["Docker host"]
        caddy["caddy<br/>ports 80 and 443"]
        server["timekeeper<br/>port 8080"]
        volume[("Volume timekeeper-data<br/>timekeeper.db, keys")]
        certs[("Volume caddy-data<br/>certificates")]
    end
    entra["Entra ID, optional"]

    pwa -- "HTTPS" --> caddy
    shortcut -- "HTTPS" --> caddy
    caddy -- "HTTP" --> server
    caddy --> certs
    server --> volume
    server -- "metadata,<br/>signing keys" --> entra
```

- With Caddy, the port of the server is not published, so nobody can go around the proxy. Without it, `compose.yaml` publishes the port
  only on `127.0.0.1`; `TIMEKEEPER_BIND_ADDRESS` sets another address, for example for a proxy on another computer.
- `ASPNETCORE_FORWARDEDHEADERS_ENABLED` has to be on behind a proxy. Otherwise the server believes that it is called with HTTP,
  builds the wrong address for the return from Entra and does not tell browsers to use only HTTPS.
- The volume also contains the keys which protect the sessions, so that they survive a new container.
- [compose.image.yaml](../../compose.image.yaml) takes the finished image from the GitHub container registry instead of building it.
- SQLite needs a real disk. Network shares, as in App Service and Container Apps, do not lock reliably.

### Option 3: Azure App Service with Azure SQL

This option is for hosts without a real disk. See [Azure.md](../Azure.md#app-service-free-chf-0-with-limits).

```mermaid
flowchart TB
    pwa["App + IndexedDB<br/>on each device"]
    shortcut["iPhone Shortcut"]
    subgraph azure["Azure"]
        front["App Service front end"]
        server["Timekeeper.Server<br/>stops when idle"]
        home[("/home<br/>keys of the sessions")]
        sql[("Azure SQL<br/>pauses when idle")]
    end
    entra["Entra ID, optional"]

    pwa -- "HTTPS" --> front
    shortcut -- "HTTPS" --> front
    front -- "HTTP" --> server
    server --> home
    server -- "managed identity" --> sql
    server -- "metadata,<br/>signing keys" --> entra
```

Server and database stop when nobody uses them. The [cold start](#cold-start-with-a-paused-azure-sql-database) explains what this means.

### Option 4: static site without a backend

`dotnet publish src/Timekeeper.Web` creates files for any web server. Unknown paths have to be answered with `index.html`.

```mermaid
flowchart LR
    subgraph device["Device"]
        pwa["App"]
        idb[("IndexedDB")]
    end
    web["Static web server"]
    web -- "HTTPS: app files" --> pwa
    pwa <--> idb
```

Everything except sync and the stamp endpoint works. The data exists only on this device, so an export is the only backup.
The web server has to set the [security headers](Backend.md#response-headers) itself, also with option 5.

### Option 5: static site with a separate backend

The app comes from one origin and syncs with another one, whose address is entered under *Settings*.

```mermaid
flowchart LR
    web["Static web server<br/>app.example.com"]
    pwa["App + IndexedDB"]
    server["Timekeeper.Server<br/>api.example.com"]
    db[("Database")]
    web -- "app files" --> pwa
    pwa -- "sync with<br/>API key" --> server
    server --> db
```

- The server must allow the origin of the app in `Timekeeper:AllowedOrigins`.
- The server needs HTTPS, except on `localhost` and `127.0.0.1`. The app does not sync with another address.
- The sync works only with the API key. The cookie of the Entra sign-in is valid only for the app which the server itself provides.

## Scenarios

### Start of the app

```mermaid
sequenceDiagram
    participant B as Browser
    participant P as Program
    participant DB as IndexedDB
    participant L as Layout, page
    participant S as SyncService

    B->>B: load index.html, runtime and<br/>assemblies from the service worker
    B->>P: Main
    P->>P: register services,<br/>import platform.js
    P->>DB: load the settings
    DB-->>P: settings
    P->>P: set the language
    P->>L: render Routes
    L->>S: Start()
    L->>DB: load the entries of the day
    DB-->>L: entries
    L-->>B: page is visible
    S->>S: sync in the background
```

On the first visit the files come from the web server, because the service worker is not installed yet.

The language is set before the first component is rendered, because the resources of a language are loaded only once. If the storage
cannot be read, the app starts with default settings.

### Add a timestamp and sync it

```mermaid
sequenceDiagram
    actor U as User
    participant P as DayPage
    participant E as EntryService
    participant St as IEntryStore
    participant Sy as SyncService,<br/>SyncClient
    participant API as Server

    U->>P: taps the button
    P->>E: StampNowAsync()
    E->>E: EntryFactory<br/>creates the entry
    E->>St: store it as dirty
    E->>Sy: RequestSync()
    E-->>P: event Changed
    P->>St: load the day again
    P-->>U: timestamp, undo

    Note over Sy: 2 seconds later, so that several<br/>changes lead to one run
    Sy->>Sy: wait until no other tab syncs
    Sy->>Sy: read the settings again,<br/>another tab may have changed them
    Sy->>St: state, dirty entries
    Sy->>API: POST /api/v1/sync
    API-->>Sy: accepted entries and<br/>changes of other devices
    Sy->>St: store the result,<br/>not dirty any more
    Sy-->>P: event Changed, if something was received
```

The user sees the result after the local write. If the sync fails, the entry stays dirty and is sent with the next run.

A sync runs:

- when the app starts, becomes visible again or the device comes online,
- two seconds after the last change of an entry or of the sync settings,
- after *Sync now* in the settings.

There is no periodic sync. A timestamp from another device therefore appears only after the next of these events.

### Sync with several pages and a reset

One run consists of as many requests as necessary. Each one sends and receives at most 500 entries. The rules are in
[Domain and sync rules](DomainAndSync.md#sync).

```mermaid
sequenceDiagram
    participant St as IEntryStore
    participant C as SyncClient
    participant API as Server

    loop until everything is sent and received
        C->>St: sync state and up to 500 dirty entries
        C->>C: end the run if the sync state<br/>or the settings have changed since
        C->>API: DatasetId, cursor, changes
        alt the data set is another one
            API-->>C: ResetRequired and the new DatasetId
            C->>St: if the sync state is unchanged:<br/>mark all entries dirty, cursor = 0
            Note over C: start again, at most once per run
        else normal case
            API->>API: apply changes, assign revisions
            API-->>C: entries above the cursor, new cursor, HasMore
            C->>St: if the sync state is unchanged:<br/>store entries and cursor<br/>in one transaction
        end
    end
```

If the sync state has changed when the response arrives, another tab has synced in the meantime. The store then ignores the response, the
run ends, and `SyncService` starts another one with the settings read again, see [Several tabs of a device](DomainAndSync.md#several-tabs-of-a-device).

A reset happens if the device syncs with another server, or if the database was replaced or restored. The devices then fill the
server again, which is why a new database can start empty. Only old entries with a [date outside the limits](DomainAndSync.md#dates-outside-the-limits)
are not taken over. After a change of the server address the user has to turn on the sync again first, see
[Domain and sync rules](DomainAndSync.md#sync).

### Timestamp from a link

`/add` opens the app, so it uses the local store and works offline.

```mermaid
sequenceDiagram
    participant X as Shortcut, bookmark
    participant A as AddPage
    participant L as LinkLimiter
    participant E as EntryService
    participant D as DayPage

    X->>A: /add?time=08:15&note=Office
    A->>A: AddRequest checks the parameters
    alt invalid
        A-->>X: error message, nothing is added
    else valid
        A->>A: replace the entry in the history by the link with confirm=true
        A->>L: count it, unless there are already two within 15 minutes
        opt limit reached, or counting failed
            A-->>X: show date, time and note, nothing is added
            X->>A: confirm
        end
        A->>E: add the timestamp
        A->>D: go to the day, replaces the entry in the history
        D-->>X: day with the new timestamp and undo
    end
```

Because the history entry is replaced, reloading or going back does not add another timestamp.

Before the timestamp is counted, the page already replaces its address by the same link with `confirm=true`, which always asks. So going
back to it adds nothing by itself, also if the page was left before the timestamp was stored. The same applies if the question is
loaded again later, for example with the tabs of the last session. The time shown is not part of the address.

### Timestamp from an iPhone Shortcut

On iOS a link opens Safari, whose storage is separate from the installed app. A shortcut therefore calls the server.

```mermaid
sequenceDiagram
    participant X as iPhone Shortcut
    participant API as Server
    participant DB as Database
    participant App as App

    X->>API: POST /api/v1/stamps<br/>with the stamp key in X-Api-Key
    API->>API: StampService creates the entry,<br/>without a time: now in the<br/>configured time zone
    API->>DB: new entry with the next revision
    API-->>X: 201 with the entry
    Note over App: later, with the next sync
    App->>API: POST /api/v1/sync
    API-->>App: the new entry
```

Each call creates a new entry, also if it is repeated. The shortcut should have the stamp key (`Timekeeper:StampApiKey`), which cannot
read or change anything; the API key works as well.

### Sign-in with Entra ID

```mermaid
sequenceDiagram
    actor U as User
    participant A as App
    participant S as Server
    participant M as Entra ID

    U->>A: Sign in with Microsoft
    A->>A: store a random id<br/>of this attempt
    A->>S: GET /api/auth/signin?attempt=id
    S-->>A: redirect to Entra
    A->>M: sign-in page
    U->>M: account and second factor
    M-->>S: ID token, by form post to<br/>/api/auth/callback
    S->>S: check the token,<br/>compare the object id
    alt the configured account
        S-->>A: session cookie, redirect to<br/>/settings?signin=ok&attempt=id
        A->>A: compare the id
        A->>S: GET /api/v1/session
        S-->>A: signed in, name
        A->>A: use the account for the sync,<br/>remove the API key
        A->>S: POST /api/v1/sync, cookie
    else another account or an error
        S-->>A: redirect to<br/>/settings?signin=failed
    end
```

If the session ends after 90 days, the sync gets a 401. The app continues to work offline and shows a banner to sign in again.

Signing out in the settings calls `POST /api/auth/signout`, which ends the session. If the sync uses it, the app then turns the sync off
and removes a stored API key, while the entries stay on the device; a sync with the API key goes on. To sync again, the user signs in, or enters the API key and turns the sync on. If the server
cannot be reached, nothing changes and the app says that the user is still signed in.

### Update of the app

```mermaid
sequenceDiagram
    participant S as Web server
    participant SW as New service worker
    participant J as update.js
    participant L as MainLayout
    actor U as User

    J->>S: check at the start and<br/>when the app is visible again
    S-->>SW: new version
    SW->>S: download all files<br/>into a new cache
    SW-->>J: installed, waits
    J-->>L: OnUpdateAvailable
    L-->>U: banner with a reload button
    U->>L: reload
    L->>J: ApplyUpdateAsync
    J->>SW: skipWaiting
    SW->>SW: becomes active,<br/>deletes old caches
    J->>J: reload the page
```

An installed iOS app is rarely closed completely. Without the banner a new version would wait for a long time. The server
sends `index.html` and the files of the service worker with `no-cache`, so that an update is noticed.

### Cold start with a paused Azure SQL database

```mermaid
sequenceDiagram
    participant A as App
    participant S as Server
    participant T as SqlServerWrite-<br/>Transactions
    participant DB as Azure SQL, paused

    A->>S: load the app
    S-->>A: files, without the database
    A->>S: POST /api/v1/sync
    S->>S: authenticate
    S->>T: BeginAsync
    loop until it is online, up to about a minute
        T->>DB: open the connection
        DB-->>T: not available
    end
    alt database is available
        DB-->>T: connected
        T->>DB: migrations, only once per process
        S->>DB: apply and read changes
        S-->>A: 200
    else it stays away
        S-->>A: 503 with Retry-After
    end
```

- Visitors without a key or session and calls of `/health` never wake up the database, because each time it costs a part of the free amount.
- With a 503 the app keeps its entries dirty and tries again with the next sync. A shortcut has to be repeated by the user.
