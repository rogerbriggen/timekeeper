# Blazor structure

[← Architecture](../Architecture.md)

The app is a standalone Blazor WebAssembly app: all components run in the browser, and there is no server-side rendering. The code is
in `Timekeeper.UI`; `Timekeeper.Web` only hosts it. See [Assemblies](Assemblies.md) for their content.

## Layers

```mermaid
flowchart TB
    subgraph ui["Timekeeper.UI"]
        pages["Pages and components"]
        services["Application services<br/>EntryService, SyncService, SettingsService,<br/>ExportService, AccountService, ToastService"]
        iplatform["IPlatform"]
        isynclock["ISyncLock"]
    end
    subgraph core["Timekeeper.Core"]
        domain["EntryFactory, WorkCalculator,<br/>exporters, SyncClient"]
        istores["IEntryStore, ISettingsStore,<br/>ILinkStore"]
    end
    subgraph web["Timekeeper.Web"]
        idb["IndexedDbStore"]
        webplatform["WebPlatform"]
        websynclock["WebSyncLock"]
        js["store.js, platform.js, update.js,<br/>sync-lock.js"]
    end

    pages --> services
    pages --> iplatform
    services --> domain
    services --> istores
    services --> iplatform
    services --> isynclock
    domain --> istores
    idb -. implements .-> istores
    webplatform -. implements .-> iplatform
    websynclock -. implements .-> isynclock
    idb --> js
    webplatform --> js
    websynclock --> js
```

Pages never access a store. They read and change entries only through `EntryService`.

## Host interfaces

The host has to provide five interfaces and an `HttpClient`; `AddTimekeeperUi()` registers everything else.

| Interface | Task | In the browser |
|-----------|------|----------------|
| `IEntryStore` | Entries and sync state. Each method is atomic. | `IndexedDbStore`, `store.js` |
| `ISettingsStore` | Settings of this device. A change is atomic. | `IndexedDbStore`, `store.js` |
| `ILinkStore` | Counts the timestamps added by links, atomically for all tabs. | `IndexedDbStore`, `store.js` |
| `IPlatform` | Save a file, clipboard, modal dialogs, reload, updates, and the event `Resumed`. | `WebPlatform`, `platform.js`, `update.js` |
| `ISyncLock` | Lets only one instance of the app sync at a time. | `WebSyncLock`, `sync-lock.js` |

A MAUI Blazor Hybrid app implements the same interfaces, for example with SQLite and the share function of the device. For the sign-in
it also needs another `ISyncAuthenticator`, see [Authentication](Backend.md#authentication).

## Pages

| Route | Page | Content |
|-------|------|---------|
| `/`, `/day/{date}` | `DayPage` | Stamp button, summary and entries of a day |
| `/week/{date}` | `WeekPage` | Total and days of a week |
| `/month/{date}` | `MonthPage` | Total, weeks and days of a month, PDF export |
| `/export` | `ExportPage` | Export of any range as Excel, PDF, CSV or JSON |
| `/settings` | `SettingsPage` | Workday, language, sync, sign-in, links for automation |
| `/add` | `AddPage` | Adds a timestamp from the query parameters and goes to the day. Asks first if links have added too many. |
| `/not-found` | `NotFoundPage` | Unknown address |

Dates in addresses have the form `yyyy-MM-dd`. An invalid one leads to today.

## Component tree

```mermaid
flowchart TB
    routes["Routes<br/>router"] --> layout["MainLayout<br/>navigation, banners"]
    layout --> toast["ToastHost"]
    layout --> body{{"page"}}

    body --> day["DayPage"]
    body --> week["WeekPage"]
    body --> month["MonthPage"]
    body --> other["ExportPage, SettingsPage,<br/>AddPage, NotFoundPage"]

    day --> nav["PeriodNav"]
    week --> nav
    month --> nav
    week --> totals["Totals"]
    month --> totals
    week --> list["DayList"]
    month --> list
    day --> dialog["EntryDialog"]
    dialog --> modal["Modal"]
    day --> diff["Difference"]
    month --> diff
    totals --> diff
    list --> diff
```

| Component | Task |
|-----------|------|
| `PeriodNav` | Switches between day, week and month, moves backward and forward, jumps to a date |
| `Totals` | Worked time, target and difference of a period |
| `DayList` | Table with one row per day |
| `Difference` | A signed difference with its color, or a dash if the day is not due |
| `EntryDialog` | Adds, edits, activates and deletes one entry. Saves only what differs from the version which it has shown. |
| `Modal` | Native `<dialog>` element |
| `ToastHost` | Short message, often with undo; it stays during navigation |

## Services

In WebAssembly a scoped service lives as long as the app, so there is exactly one instance of each service. They hold the shared state and
report changes with .NET events. There is no additional state library.

```mermaid
flowchart LR
    entry["EntryService"] --> sync["SyncService"]
    entry --> settings["SettingsService"]
    export["ExportService"] --> entry
    account["AccountService"] --> settings
    sync --> settings
    sync --> client["SyncClient (Core)"]
    toast["ToastService"]
```

| Service | Task |
|---------|------|
| `EntryService` | All reading and changing of entries. Loads a period including its calculation, stores changes and requests a sync. |
| `SettingsService` | Keeps the settings of this tab, saves changes one after the other, and reads them again before each sync. |
| `SyncService` | Decides when to sync, prevents parallel runs, also in several tabs, and holds the status. It never throws into the UI. |
| `LinkLimiter` | Decides whether a link may add a timestamp without asking. |
| `AccountService` | Entra sign-in and sign-out, asks the server for the session. Removes the API key after the sign-in, and turns a sync with the account off with the sign-out. |
| `ExportService` | Loads the data, translates the texts, calls an exporter and lets the host save the file. Reports whether the user has cancelled. |
| `ToastService` | The current message; it disappears after 8 seconds. |

Next to them there are helpers without state: `Format`, `LanguageResolver` and `AddRequest`.

## Refresh of the pages

`DayPage`, `WeekPage` and `MonthPage` derive from `LiveComponent`. It loads the data again whenever they could have changed:

```mermaid
flowchart LR
    e1["EntryService.Changed<br/>change on this device"] --> live
    e2["SyncService.Changed<br/>entries received"] --> live
    e3["IPlatform.Resumed<br/>app visible or online again"] --> live
    e4["Timer<br/>every 15 seconds"] --> live
    e5["New route parameters"] --> live
    e6["SettingsService.Changed<br/>settings changed, also in another tab"] --> live
    live["LiveComponent"] --> fetch["FetchAsync() of the page"]
    fetch --> latest{"still the<br/>latest load?"}
    latest -- yes --> render["show the data"]
    latest -- no --> drop["discard"]
```

The timer keeps the running time and the current day correct. `FetchAsync` only loads and returns an action which shows the result,
so that an older load which finishes late cannot overwrite a newer one.

A change of an existing entry can meet a running sync. `EntryService` therefore stores it only if the entry is still the version which
was read (`TryReplaceLocalAsync`), and otherwise repeats the change on the new version.

The edit dialog can stay open for a long time, in which sync may store a newer version. It therefore passes the version which it has shown
to `EntryService`, which changes only the fields that differ from it, see [Changes](DomainAndSync.md#changes). There is no message about
the merge; if the entry is on another day afterwards, the toast names that day.

## Several tabs

All tabs of a browser share the storage, but each one has its own services.

**One sync at a time:** before each sync `SyncService` waits for the lock `timekeeper-sync` of the
[Web Locks API](https://developer.mozilla.org/en-US/docs/Web/API/Web_Locks_API), which all tabs share. The browser releases it when a tab is
closed. A tab which the system has frozen in the background keeps it, so another one takes it over after 30 seconds.

The lock only avoids superfluous requests; the data does not depend on it. It does not exist if the app was opened with HTTP, except on
`localhost`, and after a takeover two tabs can overlap. The store therefore accepts the response to a sync request only if the sync state has
not changed since, see [Several tabs of a device](DomainAndSync.md#several-tabs-of-a-device).

**Settings:** `ISettingsStore.UpdateAsync` stores a change only if the settings are still the ones which it has read, and otherwise repeats
it on the newer ones. So two tabs which save at the same moment do not undo each other. The function with the change can run several times;
variables which it sets have to be set in each run, and it sets the value which the user has chosen instead of inverting the stored one.

After it got the lock, `SyncService` reads the settings again (`SettingsService.ReloadAsync`), so that a tab does not go on using a server, a key or an account which was changed in another one.
If something differs, `SettingsService.Changed` lets `SettingsPage` and the pages with times show it.
If the server address differs, `SettingsPage` also discards a key which is just being typed, because it was meant for the previous server.

`SettingsPage` shows the result of a sign-out only in reaction to `SettingsService.Changed`, so that it looks the same in every tab.
It reports that the user is signed out only if the backend confirms it, because the settings alone do not prove it.
The button to sign out is there as long as a session exists, also if the sync does not use it, for example after a change of the server.

A tab learns of such a change only with its next sync request, because the tabs do not notify each other. A sync which is already running
reads the settings again before each request, and starts again if they have changed. Only a request which is already on its way still goes
to the previous server.

## Storage in the browser

`store.js` manages the IndexedDB database `timekeeper`. Each exported function is one transaction.
`IndexedDbStore` combines two of them only to change the settings: read, then `replaceMeta`, which compares with what was read.

| Object store | Key | Content |
|--------------|-----|---------|
| `entries` | `id` | The entry as JSON, plus the fields for the indexes |
| `meta` | `settings`, `sync` | The settings (`AppSettings`) and the sync state (`SyncState`), each as JSON |
| `meta` | `links` | When links have added a timestamp without asking, as an array of milliseconds; at most two |

| Index of `entries` | Contains | Used for |
|--------------------|----------|----------|
| `date` | all entries | Loading a period |
| `activeDate` | entries which are neither deleted nor inactive | First day with an entry |
| `dirty` | entries which the server has not accepted yet | Next entries to send |

The time of the last change is stored as text with a fixed width, because a JavaScript number cannot hold it exactly.

The API key is part of the settings and thus in the IndexedDB of the device, where scripts of the app can read it. It is not encrypted,
because the key for that would have to be in the browser as well. With the Entra sign-in, there is only a cookie which scripts cannot
read: `AccountService` removes the API key as soon as the sign-in has succeeded. It is also removed with the sign-out,
when the server address changes or when the field in the settings is emptied.

The backend returns from the sign-in to `/settings?signin=ok`, but a foreign link can lead there too. `AccountService` therefore stores a
random id in `SyncSettings.SignInAttempt` before the app leaves, and accepts the result only with this id and only once.
A change of the server address removes the id, so that a late result cannot undo it. For the same reason no sign-in starts if another
tab has changed the server address in the meantime.

The sign-out ends the session on the server first. Only then `AccountService` turns the sync off and removes the account, a stored API key
and the id of a pending sign-in from the settings. If the settings do not use the account, only that id is removed, because
the sync was set up independently of the session, maybe in another tab.

## Offline support and installation

- `service-worker.published.js` stores all files of the app when it is installed and answers from this cache. Navigation always gets
  `index.html`.
- The files are stored with their response headers. `headersRevision` in this script renews the cache if only the
  [headers](Backend.md#response-headers) have changed.
- Requests to `/api/` and `/health` are never cached and always go to the server.
- `update.js` reports a new version, `MainLayout` shows it. See [Update of the app](RuntimeView.md#update-of-the-app).
- The app has to be at the root of a domain (`<base href="/">`).

## Language

- The texts are in `Resources/Texts.resx` and `Texts.de.resx`, and components read them with `IStringLocalizer<Texts>`.
- `LanguageResolver` takes the language from the settings or from the browser. The region of the device is kept, for example `de-CH`
  for the date format.
- A change of the language reloads the app, because the culture is set only once at the start. Other open tabs keep their language, and
  show it in the settings, until they are loaded again.

## Errors

- A failed save or export is shown at the place where it happened.
- An export which the user cancels in the share sheet of an installed iOS app shows neither success nor an error. A download cannot report
  that it was cancelled.
- The settings check the server address which they show, not only a new input. Thus an address with HTTP from before HTTPS was required
  is marked as an error too, and no access can be set up for it.
- A failed sync is only shown as a status in the settings. The exception is an ended session, for which the layout shows a banner.
- Everything unexpected ends in the error bar of `index.html`, which offers to reload.

## Rules

- No JavaScript, browser storage or `WebAssembly` package in `Timekeeper.UI`. Extend `IPlatform` instead.
- Take the current time only from `TimeProvider`, so that the tests can control it. The one exception is `countLink` in `store.js`: it has to
  read the clock inside its transaction. There are no automatic tests for JavaScript, so check changes of it in a browser.
- Change entries only through `EntryService`, which triggers the refresh and the sync.
- Add each text in both languages. `LocalizationTests` checks that.
- Unsubscribe from events in `Dispose`: the services live longer than the pages.
