# Timekeeper

[![CI](https://github.com/rogerbriggen/timekeeper/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/rogerbriggen/timekeeper/actions/workflows/ci.yml)

Track your working time with timestamps, manually entered hours, or both. Timekeeper is a Blazor WebAssembly app
which works offline and can be installed as a PWA on iPhone, Windows and everywhere else a current browser runs.
An optional ASP.NET Core backend keeps several devices in sync, protected by an API key or a sign-in with Microsoft Entra ID.

- **Stamp with one button.** The timestamps of a day are paired in/out alternately, and an open one keeps running.
- **Add hours directly**, positive or negative, for example `-0:30` for a break.
- **Day, week and month view** with worked time, target and difference to the workday.
- **Offline first.** All data is stored on the device (IndexedDB); sync runs in the background.
- **Export** as Excel, PDF, CSV or JSON; the month view creates a PDF of the month with one tap. In the CSV, an apostrophe precedes notes which a spreadsheet could run as a formula; JSON contains them unchanged.
- **Links and shortcuts** to add a timestamp automatically, also as an inactive one which you confirm later.
- **German and English**, light and dark.

The requirements are in [Specification.md](Specification.md), the design is explained in [docs/Architecture.md](docs/Architecture.md).

## Quick start

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download), at least in the version given in [global.json](global.json).

```powershell
dotnet user-secrets set Timekeeper:ApiKey "<at least 16 characters>" --project src/Timekeeper.Server
dotnet run --project src/Timekeeper.Server
```

Open <http://localhost:5080>. The server provides both the app and the API. The API key is only needed for sync.
Offline support is active only in a published build, not with `dotnet run`.

## Run with Docker

```powershell
$env:TIMEKEEPER_API_KEY = "<at least 16 characters>"
docker compose up -d --build
```

The app is then available at <http://localhost:8080>, the database is in the volume `timekeeper-data`. You can also put the
variables into a `.env` file next to `compose.yaml`.

Only the computer which runs Docker can connect, because HTTP does not encrypt the API key and your entries. That is enough for
a reverse proxy on the same computer. If the proxy runs on another computer or in a container of its own, set
`TIMEKEEPER_BIND_ADDRESS` to the address on which it reaches the server; `0.0.0.0` opens the port on all networks.

**Existing installations:** before this change the port was open on all networks. If other devices open the app directly with
`http://<computer>:8080`, they cannot connect any more after you have updated `compose.yaml`. Set up HTTPS as described below;
`TIMEKEEPER_BIND_ADDRESS=0.0.0.0` restores the old behavior, but only use it in a network which you trust. With `compose.https.yaml`
nothing changes.

The image is built with the .NET SDK of its base image, which must be at least the version in [global.json](global.json). If the
build reports that no compatible SDK was found, your local base image is too old: run `docker compose build --pull`.

### Use the finished image

GitHub builds an image for x64 from `main`, so the computer which runs it needs neither the source code nor the .NET SDK. It needs
only [compose.yaml](compose.yaml), [compose.image.yaml](compose.image.yaml) and your `.env` file. Install and update it with:

```powershell
docker compose -f compose.yaml -f compose.image.yaml pull
docker compose -f compose.yaml -f compose.image.yaml up -d --no-build
```

This takes the newest image. To stay on a certain one or to go back, set `TIMEKEEPER_IMAGE_TAG` to its tag, for example
`2026-12-26-042530-1a2b3c4`; the [package page](https://github.com/rogerbriggen/timekeeper/pkgs/container/timekeeper) lists them. Make a
[backup](#backup-and-restore) before an update, because an older version may not work with a database which a newer one has changed.
Always use `--no-build`, because `--build` would still build the image from the source code. With the included Caddy, which is described
below, `compose.image.yaml` comes last:

```powershell
$env:TIMEKEEPER_HOST = "time.example.com"
docker compose -f compose.yaml -f compose.https.yaml -f compose.image.yaml pull
docker compose -f compose.yaml -f compose.https.yaml -f compose.image.yaml up -d --no-build
```

The processor must support x86-64-v2, which .NET 11 requires.

### HTTPS

**HTTPS is required** for installation, offline use and the clipboard on every device except `localhost`. Put a reverse
proxy with a certificate in front (for example Caddy, Traefik or nginx) and set `TIMEKEEPER_FORWARDED_HEADERS=true`.
Or let the included Caddy do it, which gets a certificate for your public host name:

```powershell
$env:TIMEKEEPER_HOST = "time.example.com"
docker compose -f compose.yaml -f compose.https.yaml up -d --build
```

A browser which has opened the app with HTTPS once uses only HTTPS for this host name from then on, for one year and on all ports.

[docs/Azure.md](docs/Azure.md) describes how to run it securely in Azure, for about CHF 13 per month on a small VM
or for free with some limits.

### Server configuration

Settings can come from `appsettings.json`, from environment variables (`Timekeeper__ApiKey`) or from user secrets.

| Setting | Default | Meaning |
|---------|---------|---------|
| `Timekeeper:ApiKey` | empty | Key for the whole API, at least 16 printable ASCII characters. If empty, only the Entra sign-in can sync; without Entra nothing can. |
| `Timekeeper:StampApiKey` | empty | Optional second key which can only add timestamps, for iPhone Shortcuts and other automations. Same rules, and it must differ from `ApiKey`. In Docker `TIMEKEEPER_STAMP_API_KEY`. |
| `Timekeeper:UserId` | `default` | User to whom the data of this key belongs. |
| `Timekeeper:TimeZone` | `Europe/Zurich` | Time zone for timestamps which the server creates itself. |
| `Timekeeper:Database` | `Sqlite` | `Sqlite` or `SqlServer` (also for Azure SQL Database). |
| `Timekeeper:DatabasePath` | `data/timekeeper.db` | SQLite file; in Docker `/data/timekeeper.db`. |
| `Timekeeper:SqlServerConnectionString` | empty | Connection string for `SqlServer`, see below. |
| `Timekeeper:KeysPath` | empty | Folder for the keys which protect the Entra sessions. If empty, `keys` next to the SQLite file; must be set for Entra with `SqlServer`. |
| `Timekeeper:AllowedOrigins` | empty | Origins allowed by CORS, needed only if the app is hosted separately from the server. |
| `Timekeeper:Entra:TenantId`, `:ClientId`, `:UserObjectId` | empty | Optional sign-in with Entra ID, see below. Set all three or none. |

### SQL Server instead of SQLite (optional)

SQLite is the right choice wherever the server has a real disk. For hosts without one, for example Azure App Service, the
data can be in SQL Server or Azure SQL Database:

```powershell
$env:Timekeeper__Database = "SqlServer"
$env:Timekeeper__SqlServerConnectionString = "Server=<server>;Database=timekeeper;User ID=<user>;Password=<password>"
```

In Azure use `Authentication=Active Directory Managed Identity` instead of user and password. The database must exist, and the
user needs the roles `db_datareader`, `db_datawriter` and `db_ddladmin` in it. The server creates the tables with the first
authenticated request, not when it starts, so that a paused Azure SQL database is only woken up when it is needed. While the
database cannot be reached, the app is still served and the API answers with 503.

To move from one database to the other, just start with an empty one: every synced device uploads its entries again.
The exception are old entries dated outside the years 1900 to 2200, which the server does not accept any more. They stay
only on the devices, so keep the old database if you need them. The same applies after restoring a backup.

### Sign-in with Microsoft Entra ID (optional)

Instead of entering the API key you can sign in with your Microsoft account. Register an application in Entra ID:

1. Supported accounts: only this organizational directory.
2. Redirect URI of type *Web*: `https://<your server>/api/auth/callback` (for tests also `http://localhost:5080/api/auth/callback`).
3. Under *Authentication*, allow *ID tokens*. A client secret is not needed.

Set the three settings above to the directory (tenant) id, the application (client) id and the object id of your user.
Only this user can sign in, and gets the same data as the API key. The app then shows *Sign in with Microsoft* under
*Settings*. The sign-in lasts 90 days. *Sign out* ends it and turns the sync off on this device; your entries stay
there. A sync which you have set up with the API key instead goes on.

The API key works as before. iPhone shortcuts cannot use the sign-in and still need a key; `Timekeeper:StampApiKey` is enough for
them, so with Entra you can leave `Timekeeper:ApiKey` empty. After a successful sign-in the app removes the API key from
the device, so keep it in your password manager if you use one. The sign-in is only available if the server also provides the app.

### Backup and restore

Stop the server and copy the database file together with the `-wal` and `-shm` files, if there are any. The folder `keys`
next to it exists only with Entra; without it everybody has to sign in again. After restoring
an older copy, give the data set a new id, so that all devices upload their entries again instead of missing some:

```sql
UPDATE Users SET DatasetId = upper(
  hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(2)) || '-' ||
  hex(randomblob(2)) || '-' || hex(randomblob(6)));
```

With SQL Server use its own backups; the statement there is `UPDATE Users SET DatasetId = NEWID();`.

## Host the app without a backend

The app also works as a purely static site without sync:

```powershell
dotnet publish src/Timekeeper.Web -c Release -o publish
```

Serve `publish/wwwroot` at the root of a domain, and answer unknown paths with `index.html`.

The security headers come from the Timekeeper server, so another web server has to set them itself. Take over the values of
[ResponseHeaders.cs](src/Timekeeper.Server/Hosting/ResponseHeaders.cs), above all `Content-Security-Policy`;
[Backend structure](docs/architecture/Backend.md#response-headers) explains them.

## Install as an app

- **iPhone / iPad:** open the address in Safari, then *Share* → *Add to Home Screen*.
- **Windows:** open the address in Edge or Chrome and choose *Install* in the address bar.

Then turn on sync under *Settings* and enter the API key, or sign in with Microsoft if the server offers it. Leave the server address empty if the server also provides the app. Another server needs HTTPS; HTTP works only with `localhost` and `127.0.0.1`.
If an older version of the app has stored another address with `http://`, it is not used any more, and the settings show why. Enter
the address with `https://`, then set up the access again.

Sync sends all entries of the device to the server. If you change the server address, the app therefore turns sync off and
removes the API key. Set up the access to the new server, then turn sync on again.

## Links and shortcuts

| Link | Effect |
|------|--------|
| `/add` | Adds the current time. |
| `/add?time=08:15` | Adds 08:15 today. |
| `/add?date=2026-12-24&time=08:15&note=Office` | Adds a specific timestamp with a note. |
| `/add?inactive=true` | Adds an inactive timestamp; can be combined with the other parameters. |

The app opens the day afterwards and offers to undo. Reloading or going back does not add a second timestamp.

A link adds the timestamp without asking, but on each device only two within 15 minutes. After that the app shows the timestamp of
the link and adds it only if you confirm it. This limits what a foreign link can do. The button in the app and iPhone Shortcuts which
call the server are not limited.

### iPhone Shortcuts

On iOS a link opens Safari, whose storage is separate from the installed app. A shortcut should therefore call the
backend directly; the app receives the timestamp with the next sync:

1. Add the action *Get Contents of URL* with `https://<your server>/api/v1/stamps`.
2. Set the method to `POST`.
3. Add the header `X-Api-Key` with the value of `Timekeeper:StampApiKey`. The API key works too, but gives access to all your data:
   whoever gets the shortcut could then read, change and delete every entry.
4. Optionally add a JSON body: `{ "time": "2026-12-24T08:15:00+01:00", "note": "Office" }`. Both are optional; the time needs a UTC offset and a year from 1900 to 2200.
   With `"inactive": true` the timestamp is inactive.

The shortcut can be started from the Home Screen, with Siri, or by an automation, for example when you arrive at work.

The same call in PowerShell:

```powershell
Invoke-RestMethod -Method Post -Uri "http://localhost:5080/api/v1/stamps" -Headers @{ "X-Api-Key" = "<stamp key>" }
```

### Inactive timestamps, for example with geofencing

An automation which runs when you arrive or leave is often a few minutes off. Let it send inactive timestamps: they are
shown on the day as an orientation, but do not count and do not shift the in/out pairs. In the app you either activate
one with the time that was sent, or open it and set the time yourself.

In the shortcut, set the request body to JSON and add the field `inactive` of type Boolean with the value true.

## How time is calculated

- Days are strictly separate. If you work past midnight, add timestamps at 23:59 and 00:00.
- An open last timestamp counts until now if it is today. On a past day it counts zero and the day is marked as incomplete.
- The target of a week or month includes only days which are due: neither future days nor days before your first entry.
- The workday settings also apply to past days. They are stored per device and are not synced.
- If the same entry was changed on two devices, the later change wins. If the other change arrives while you are editing the entry,
  only what you have changed yourself is replaced.

## Development

| Project | Content |
|---------|---------|
| `src/Timekeeper.Core` | Model, calculation, export, sync client |
| `src/Timekeeper.UI` | Pages and components, independent of the host (reusable for .NET MAUI) |
| `src/Timekeeper.Web` | PWA host: IndexedDB, service worker, manifest |
| `src/Timekeeper.Server` | API, SQLite or SQL Server database, serves the app |

Run all tests:

```powershell
dotnet test Timekeeper.slnx
```

The tests of the server also run against SQL Server in a container. Without Docker these tests are skipped, except in a CI
build (`CI` is set), where they fail.

SQLite and SQL Server have separate migrations. After a change of the model create both, with
[dotnet-ef](https://learn.microsoft.com/ef/core/cli/dotnet):

```powershell
dotnet ef migrations add <Name> --project src/Timekeeper.Server --context TimekeeperDbContext --output-dir Data/Migrations
$env:Timekeeper__Database = "SqlServer"; $env:Timekeeper__SqlServerConnectionString = "Server=design;Database=design"
dotnet ef migrations add <Name> --project src/Timekeeper.Server --context SqlServerDbContext --output-dir Data/SqlServerMigrations
Remove-Item env:Timekeeper__Database, env:Timekeeper__SqlServerConnectionString
```

### Builds on GitHub

[ci.yml](.github/workflows/ci.yml) builds and tests every pull request and every push to `main`; it can also be started
by hand. Each run provides these artifacts on its page under [Actions](https://github.com/rogerbriggen/timekeeper/actions/workflows/ci.yml)
(GitHub sign-in required):

| Artifact | Content |
|----------|---------|
| `timekeeper-server` | Server including the app, for Windows, Linux and macOS. Needs the [ASP.NET Core 11 runtime](https://dotnet.microsoft.com/download). |
| `timekeeper-web` | The app alone as a static site, see [Host the app without a backend](#host-the-app-without-a-backend). |
| `test-results` | Test results as `.trx` files. |

Unzip `timekeeper-server` and start it in that folder:

```powershell
$env:Timekeeper__ApiKey = "<at least 16 characters>"
dotnet Timekeeper.Server.dll --urls http://localhost:5080
```

After a successful build of `main`, the same workflow publishes the Docker image `ghcr.io/rogerbriggen/timekeeper` with the tags
`latest` and `<date>-<time>-<commit>`. Only the newest build changes `latest`, not an older one which is run again. The workflow also runs
every Monday, so that the image gets the security updates of .NET and Linux without a change of the code. Pull requests only build
and start the image. GitHub turns the weekly run off after 60 days without activity in the repository.

The first time, the package is private. Set it to public once under *Package settings*, then it can be fetched without signing in.

## License

See [LICENSE](LICENSE).
