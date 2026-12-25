# Assemblies

[← Architecture](../Architecture.md)

The solution [Timekeeper.slnx](../../Timekeeper.slnx) has four assemblies in `src` and three test projects in `tests`. Common
settings (target framework, nullable, warnings as errors) are in [Directory.Build.props](../../Directory.Build.props).

| Assembly | SDK | Runs in | References |
|----------|-----|---------|------------|
| [Timekeeper.Core](#timekeepercore) | `Microsoft.NET.Sdk` | browser and server | nothing |
| [Timekeeper.UI](#timekeeperui) | `Microsoft.NET.Sdk.Razor` | browser | `Core` |
| [Timekeeper.Web](#timekeeperweb) | `Microsoft.NET.Sdk.BlazorWebAssembly` | browser | `UI` |
| [Timekeeper.Server](#timekeeperserver) | `Microsoft.NET.Sdk.Web` | server | `Core`, `Web` |

```mermaid
flowchart BT
    subgraph src
        core["Timekeeper.Core"]
        ui["Timekeeper.UI"]
        web["Timekeeper.Web"]
        server["Timekeeper.Server"]
    end
    subgraph tests
        coretests["Timekeeper.Core.Tests"]
        uitests["Timekeeper.UI.Tests"]
        servertests["Timekeeper.Server.Tests"]
    end

    ui --> core
    web --> ui
    server --> core
    server --> web
    coretests --> core
    uitests --> ui
    servertests --> server
```

## Timekeeper.Core

The domain. It has no UI, no browser, no database and no NuGet package, so it runs everywhere .NET runs.

| Folder | Content | Important types |
|--------|---------|-----------------|
| `Model` | Entries and settings, and the only place which creates or changes entries. | `TimeEntry`, `EntryFactory`, `TimeEntryValidator`, `DateLimits`, `AppSettings`, `WorkSettings` |
| `Calculation` | Pairs timestamps and sums up days and periods. | `WorkCalculator`, `DaySummary`, `PeriodSummary`, `Periods`, `DurationFormat` |
| `Storage` | Interfaces of the local store; each host implements them. | `IEntryStore`, `ISettingsStore`, `ILinkStore`, `SyncState` |
| `Sync` | Client side of the sync, and the contract which app and server share. | `SyncClient`, `SyncServer`, `ISyncAuthenticator`, `ApiRoutes`, `SyncRequest`, `SyncResponse`, `CoreJsonContext` |
| `Export` | Excel, PDF, CSV and JSON as byte arrays. | `ExportData`, `XlsxExporter`, `PdfExporter`, `CsvExporter`, `JsonExporter` |

- The exporters write the file formats themselves. Translated texts are passed in (`ExportTexts`, `PdfTexts`), because `Core` has no resources.
- JSON uses source generation (`CoreJsonContext`), since reflection does not survive the trimming of the WebAssembly build. A new
  type which is sent or stored has to be registered there.
- The time always comes from an injected `TimeProvider`.

## Timekeeper.UI

A Razor class library with the complete user interface, independent of the host.

| Folder | Content |
|--------|---------|
| `Pages` | One component per route. |
| `Layout` | `MainLayout` with navigation, banners and toasts. |
| `Components` | Shared parts, for example `DayList`, `EntryDialog`, and `LiveComponent` as the base of the pages which show time. |
| `Services` | Application services between the pages and `Core`, for example `EntryService` and `SyncService`. |
| `Platform` | What the UI needs from its host in addition to the stores: `IPlatform`, and `ISyncLock` to coordinate several tabs. |
| `Resources` | Texts in English (`Texts.resx`) and German (`Texts.de.resx`). |
| `wwwroot` | `timekeeper.css`, the styles of the app. |

`AddTimekeeperUi()` registers all services. Nothing in this assembly may use browser storage, JavaScript or a `WebAssembly`
package directly; otherwise a MAUI app could not reuse it. The structure is described in [Blazor structure](Blazor.md).

## Timekeeper.Web

The host for the browser. It is the only place which knows that the app runs in one.

| File | Content |
|------|---------|
| `Program.cs` | Entry point: registers the services, loads the settings, sets the language, starts the app. |
| `IndexedDbStore.cs`, `js/store.js` | `IEntryStore`, `ISettingsStore` and `ILinkStore` with IndexedDB. |
| `WebPlatform.cs`, `js/platform.js` | `IPlatform`: file download, clipboard, dialogs, resume events. |
| `WebSyncLock.cs`, `js/sync-lock.js` | `ISyncLock` with the Web Locks API, which all tabs share. |
| `js/update.js` | Registers the service worker and reports new versions. |
| `service-worker.js`, `service-worker.published.js` | The first does nothing and is for development; the second makes the published app work offline. |
| `index.html`, `manifest.webmanifest`, `icons` | Start page and data for the installation as a PWA. |

`dotnet publish` of this project alone creates a static site, which works without the server.

## Timekeeper.Server

The backend: sync API, stamp endpoint, sign-in and database access. It also serves the files of `Timekeeper.Web`.

| Folder | Content |
|--------|---------|
| `Auth` | API keys, Entra sign-in, session endpoints, `ICurrentUser`. |
| `Data` | EF Core contexts, entities, migrations and the single write path `UserDataWriter`. |
| `Hosting` | CORS and response headers, including the security headers. |
| `Options` | `TimekeeperOptions` and its validation when the server starts. |
| `Stamps` | Endpoint and service for a single timestamp. |
| `Sync` | Endpoint, validation and service for the sync. |

The server does not use any type of `UI` or `Web`. The reference to `Web` exists only so that the build adds the published app as
static files. The structure is described in [Backend structure](Backend.md).

### What a published server contains

```mermaid
flowchart LR
    subgraph publish["dotnet publish src/Timekeeper.Server"]
        subgraph process["Server process"]
            s["Timekeeper.Server.dll"]
            c["Timekeeper.Core.dll"]
        end
        subgraph www["wwwroot, sent to the browser"]
            f["index.html, js, css, manifest, icons"]
            w["_framework: .NET runtime and<br/>Timekeeper.Web, UI and Core as .wasm"]
        end
    end
    s --> c
    s -- "serves" --> www
```

`Core` is therefore there twice: once for the server and once, trimmed, for the browser. The browser loads about 3 MB
(compressed). `Timekeeper.UI.dll` and `Timekeeper.Web.dll` also lie next to the server because of the project reference, but it
does not use them.

## Tests

| Project | Tests | Tools |
|---------|-------|-------|
| `Timekeeper.Core.Tests` | Calculation, changes, sync client and exports. | xUnit; Open XML SDK and PdfPig read the exported files |
| `Timekeeper.UI.Tests` | Pages and services with a fake store, platform and backend; completeness of the translations. | bUnit, `FakeTimeProvider` |
| `Timekeeper.Server.Tests` | The complete server in memory, on SQLite and SQL Server; also with several devices which sync through the real `SyncClient`. | `WebApplicationFactory`, Testcontainers |

The tests with SQL Server need Docker. Without it they are skipped, except in a CI build, where they fail.

## Where does new code belong?

| Code | Assembly |
|------|----------|
| A rule about time, entries or sync; an export format | `Core` |
| Something visible, or a workflow of the user | `UI` |
| A function of the browser | Method in `IPlatform` (`UI`), implementation in `Web` |
| An endpoint, or something which needs the database | `Server`; its contract in `Core/Sync` if the app calls it |
