# Architecture

Timekeeper is an offline-first Blazor WebAssembly app with an optional ASP.NET Core backend. This page is the overview and
the entry point; the details are in the documents below.

| Document | Answers |
|----------|---------|
| [Assemblies](architecture/Assemblies.md) | Which projects exist, what belongs where, and who may reference whom? |
| [Run-time view](architecture/RuntimeView.md) | How can it be deployed, and what happens at run time: start, stamp, sync, sign-in, update? |
| [Blazor structure](architecture/Blazor.md) | How is the app built: host, pages, components, services, refresh, storage, offline support? |
| [Backend structure](architecture/Backend.md) | How is the server built: pipeline, endpoints, authentication, databases, configuration? |
| [Domain and sync rules](architecture/DomainAndSync.md) | How is time calculated, how are entries changed, and how do devices stay in sync? |

The requirements are in the [specification](../Specification.md), usage and configuration in the [README](../README.md), and
the operation in Azure in [Azure.md](Azure.md).

## Goals which shape the design

| Goal | Consequence |
|------|-------------|
| Works without a network | The app reads and writes only its local store. Sync is a background task, and the backend is optional. |
| One user, several devices | Last write wins is enough. One configured user id owns the data, there is no user administration. |
| The same code for a later MAUI app | The UI knows its host only through five interfaces. |
| Cheap to operate | One process provides the app and the API. SQLite by default; a paused Azure SQL database is woken up only when it is needed. |
| Automation, for example iPhone Shortcuts | Timestamps can be added with a link or with a single HTTP call. |

## High-level components

```mermaid
flowchart TB
    user(["User"])
    shortcut(["iPhone Shortcut<br/>or other automation"])

    subgraph device["Device: browser or installed PWA"]
        idb[("IndexedDB<br/>entries, settings,<br/>sync state, link counter")]
        app["Timekeeper app<br/>Blazor WebAssembly"]
        sw["Service worker<br/>offline copy of the app"]
    end

    subgraph backend["Backend, optional"]
        server["Timekeeper server<br/>ASP.NET Core"]
        db[("SQLite<br/>or SQL Server / Azure SQL")]
    end

    entra["Microsoft Entra ID<br/>optional"]

    user --> app
    app <--> idb
    sw -- "app files" --> app
    app -- "sync" --> server
    server -- "app files" --> sw
    shortcut -- "stamp" --> server
    server --> db
    server -- "sign-in" --> entra
```

All connections between device, automation and backend are HTTPS with JSON; the sign-in uses OpenID Connect.

| Component | Responsibility | Required? |
|-----------|----------------|-----------|
| **App** | Everything the user sees, and all calculations and exports. It contains the complete logic and needs no server for it. | yes |
| **IndexedDB** | The data of this device. For the app this is the only source; the backend is just another copy. | yes |
| **Service worker** | Keeps the files of the app, so that it starts offline, and installs updates. | only in a published build |
| **Server** | Stores the entries for all devices, resolves conflicts, accepts stamps from automations and serves the app. | no |
| **Database** | SQLite file by default, SQL Server or Azure SQL as an alternative. | with the server |
| **Entra ID** | Sign-in as an alternative to entering the API key. | no |

## Projects

An arrow means "references". Dashed parts do not exist yet.

```mermaid
flowchart BT
    core["<b>Timekeeper.Core</b><br/>model, calculation, export,<br/>sync client and contracts"]
    ui["<b>Timekeeper.UI</b><br/>pages, components,<br/>application services"]
    web["<b>Timekeeper.Web</b><br/>PWA host for the browser"]
    server["<b>Timekeeper.Server</b><br/>API, database, serves the app"]
    maui["MAUI app"]

    ui --> core
    web --> ui
    server --> core
    server -- "only to serve its files" --> web
    maui -.-> ui

    style maui stroke-dasharray: 5 5
```

The dependencies point from the technical outside to the domain inside. `Core` knows neither the UI nor a browser or a
database. More in [Assemblies](architecture/Assemblies.md).

## Important decisions

| Decision | Reason | Details |
|----------|--------|---------|
| The local store is the source, not the API | Every function works offline, and a slow server never blocks the user. | [Stamp and sync](architecture/RuntimeView.md#add-a-timestamp-and-sync-it) |
| `UI` is separate from `Web` | A MAUI Blazor Hybrid app can reuse it completely. | [Host interfaces](architecture/Blazor.md#host-interfaces) |
| App and server share the contracts in `Core` | Both sides use the same types, limits, validation and JSON metadata. | [Assemblies](architecture/Assemblies.md#timekeepercore) |
| Deleted entries stay as tombstones | A deletion has to reach the other devices, too. | [Changes](architecture/DomainAndSync.md#changes) |
| A revision per user, assigned under a lock | A client can fetch everything new with a single number and never misses an entry. | [Sync](architecture/DomainAndSync.md#sync) |
| The server handles the Entra sign-in and issues a cookie | The browser never holds a token. | [Authentication](architecture/Backend.md#authentication) |
| Excel and PDF are written by own code | `Core` has no NuGet dependency, which keeps the download small. | [Assemblies](architecture/Assemblies.md#timekeepercore) |
