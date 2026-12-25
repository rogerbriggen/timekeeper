# Domain and sync rules

[← Architecture](../Architecture.md)

The rules which app and server share. They are implemented in `Timekeeper.Core`; the server part of the sync is in
`Timekeeper.Server/Sync`.

## Model

```mermaid
classDiagram
    direction LR
    class TimeEntry {
        +Guid Id
        +EntryKind Kind
        +DateOnly Date
        +DateTimeOffset? Timestamp
        +int? DurationMinutes
        +string? Note
        +DateTimeOffset ModifiedAt
        +bool IsDeleted
        +bool IsInactive
    }
    class PeriodSummary {
        +DateOnly From
        +DateOnly To
        +int WorkedMinutes
        +int DueTargetMinutes
        +int DifferenceMinutes
    }
    class DaySummary {
        +DateOnly Date
        +int WorkedMinutes
        +int TargetMinutes
        +bool IsDue
        +DayState State
    }
    class TimeSlice {
        +int Minutes
    }
    PeriodSummary "1" *-- "many" DaySummary : Days
    DaySummary "1" *-- "many" TimeSlice : Slices
    DaySummary --> "many" TimeEntry : Entries, Inactive
    TimeSlice --> "1..2" TimeEntry : Start, End
```

Only `TimeEntry` is stored. An entry is either a **timestamp** or a **duration** entered by hand. All summaries are calculated when
they are needed, by `WorkCalculator`.

## Time

- A timestamp is a local time with its UTC offset, cut to the whole minute. `TimeEntry.Date` is the local date of the timestamp.
- A day is self-contained. Its timestamps are sorted by instant and paired 1–2, 3–4, ...
- An open last timestamp runs until now if the day is today (never less than zero), otherwise it counts zero and the day is incomplete.
- An inactive timestamp (`IsInactive`) is only shown. It is left out of pairs, totals, state, due days and the first recorded day.
  Activating or editing it makes it a normal timestamp.
- Worked time = sum of slices + sum of durations (which may be negative).
- A period's target only includes days that are due. Not due are future days without entries, and days before the first entry ever recorded.
- Only days of the years 1900 to 2200 can be recorded and opened. `DateLimits` defines this once for the app, the stamp endpoint and
  the sync on the server.
- "Now" and the local time zone always come from an injected `TimeProvider`.

An example with 8 hours as target:

| Entry | Pair | Minutes |
|-------|------|--------:|
| 08:00 | in | |
| 12:00 | out | 240 |
| 12:40, inactive | – | – |
| 13:00 | in | |
| 17:30 | out | 270 |
| Duration `-0:15` | – | -15 |
| **Worked** | | **495 = 8:15** |
| **Difference** | | **+0:15** |

The state of a day depends only on whether its last active timestamp is open:

```mermaid
flowchart LR
    q1{"Number of active<br/>timestamps"} -- even --> complete["Complete"]
    q1 -- odd --> q2{"Is the day today?"}
    q2 -- yes --> running["Running<br/>counts until now"]
    q2 -- no --> incomplete["Incomplete<br/>the open one counts zero"]
```

## Changes

- Every change goes through `EntryFactory`, which validates and sets `ModifiedAt` to `max(now, previous + 1 ms)`. An edit is
  therefore always newer than what it replaces, even if the clocks of two devices differ.
- An edit changes only what the user has changed compared with the version shown in the dialog. Everything else comes from the version which
  is stored when the user saves, because sync can have received a newer one in the meantime. Day and time of a timestamp count as one
  value, so that the result is never a point in time which nobody has entered. Day and length of a duration are separate values.
  If another device has deactivated the timestamp in the meantime, it becomes active again only if the user has changed its day or time.
- An entry is immutable. A change creates a copy with the same `Id`.
- Deleting sets `IsDeleted` and keeps the entry as a tombstone, so that the deletion reaches the other devices. Undo restores it.

```mermaid
stateDiagram-v2
    [*] --> Active : add
    [*] --> Inactive : add with inactive
    Inactive --> Active : activate or edit
    Active --> Inactive : undo the activation
    Active --> Active : edit
    Active --> Deleted : delete
    Inactive --> Deleted : delete
    Deleted --> Active : undo
    Deleted --> Inactive : undo
```

Undoing a deletion leads back to the state before it.

## Sync

- Offline first: the app reads and writes only the local store. Sync runs in the background and its failure never blocks the user.
- `POST /api/v1/sync` pushes up to 500 local changes and returns everything above the client's cursor, in pages.
- Last write wins by `ModifiedAt`, for the whole entry. If equal, the version on the server stays. If a pushed entry loses, the response contains the server version.
- The server gives each accepted change a revision from a counter per user, in the same transaction as the change. The cursor is the
  highest revision received.
- Each user's data set has a random id. If the client's id differs (other server, other user, new database) or its cursor is higher than
  the last revision (restored database), the server answers `ResetRequired`; the client marks everything dirty and starts from cursor 0.
- A restored database is noticed with certainty only if it gets a new id, see the [README](../../README.md#backup-and-restore).
- A change whose date is outside `DateLimits` never wins, see [below](#dates-outside-the-limits).
- Settings are not synced.
- Every server needs HTTPS, except the one which provides the app, `localhost` and `127.0.0.1`. `SyncServer` contains this rule. The settings
  use it to reject an address, and `SyncClient` checks it before each run, because an address can be stored since before the rule. The
  result is then `NotEncrypted`, and nothing is sent. The [content security policy](Backend.md#response-headers) enforces the same in the browser.
- The access belongs to one server. If the server address changes, `SettingsPage` removes the API key, stops using the account and turns
  the sync off. Entering the access again and turning on the sync is the consent to send all entries to the other server; the Entra
  sign-in does both for the server of the app. The page accepts them only if the stored address is the one which it shows, because another
  tab can have changed it. White space or a slash at the end of the address is not a change.

### Who knows what

| Value | Where | Meaning |
|-------|-------|---------|
| `ModifiedAt` | in each entry | When the user changed it. Decides conflicts. |
| dirty | only on the device | The server has not processed this version yet. |
| `Revision` | only on the server | Order in which the server accepted the versions. |
| `Cursor` | device, per data set | Highest revision which the device has received. |
| `DatasetId` | server and device | Identifies the data to which the cursor belongs. |

### What happens to a pushed entry

```mermaid
flowchart TB
    push["Entry from the device"] --> exists{"Known on<br/>the server?"}
    exists -- no --> limits1{"Date within the limits<br/>or deleted?"}
    limits1 -- yes --> accept["Store it with<br/>the next revision"]
    limits1 -- no --> ignore["Ignore it"]
    exists -- yes --> limits2{"Date within the limits<br/>or deleted?"}
    limits2 -- no --> same
    limits2 -- yes --> newer{"ModifiedAt newer than<br/>on the server?"}
    newer -- yes --> accept
    newer -- no --> same{"Same content?"}
    same -- yes --> nothing["Nothing to do"]
    same -- no --> loser["Keep the server version<br/>and send it back"]
```

On the device, a received entry replaces the local one unless that one is dirty and newer. An entry which the user changes while its older
version is being sent therefore stays dirty and is sent with the next request.

### Several tabs of a device

All tabs share the entries and the sync state. Normally only one of them syncs, see [Several tabs](Blazor.md#several-tabs), but this is not
guaranteed. A response which arrives late must therefore do no harm:

- A response, also `ResetRequired`, is accepted only if the sync state (`DatasetId` and `Cursor`) is still the one with which the request was
  built. The store checks this in the transaction which applies the response, and otherwise changes nothing. Without this check, an older
  version could replace a newer one which is not dirty any more, and the cursor could go back.
- `SyncClient` then ends the run with the status `Busy`.
- Before each request `SyncClient` first reads the dirty entries, and then the sync state and the settings again. If one of them has changed,
  it sends nothing and ends the run with `Busy` as well, because the entries may already be meant for another server. The order matters:
  settings which are still the same after reading the entries were also valid while reading them.
- `SyncService` reads the settings again and starts a new run. After the third such run in a row it stops, because another tab does the work.
  Nothing is lost: the changes stay dirty until a response to them is accepted.
- Within a data set the cursor never goes back, except after a reset. A response with a lower one is invalid.

### Dates outside the limits

Servers and devices can still have entries from before the limits. One of them must not stop the sync, therefore:

- The server ignores such a change instead of rejecting the request with 400. Otherwise the device would send it again and again, and
  nothing after it would arrive. The server only logs how many changes it ignored.
- If the server knows the entry, it sends its version back, as after a lost conflict. If it does not, the entry stays only on the device
  and is not sent again until the next reset.
- A correction to a date within the limits and a deletion are accepted.
- Entries which the server already has are still delivered. `TimeEntryValidator` does not check the limits, because the app also uses it to
  check the responses.

### Example: two devices change the same entry

```mermaid
sequenceDiagram
    participant P as Phone
    participant S as Server
    participant D as Desktop

    Note over P,D: Both have entry A, cursor 7
    P->>P: 10:00 edit A, offline
    D->>D: 10:05 edit A
    D->>S: A (10:05), cursor 7
    S->>S: accept, revision 8
    S-->>D: A, cursor 8
    P->>S: A (10:00), cursor 7
    S->>S: reject, older than 10:05
    S-->>P: A (10:05), cursor 8
    Note over P,D: Both have the version of 10:05
```

The flow of a complete run is in the [run-time view](RuntimeView.md#sync-with-several-pages-and-a-reset).

## Links and shortcuts

- `/add` adds the current time, `/add?date=2026-12-24&time=08:15&note=Text` a specific one. The page then replaces itself in the browser
  history, so that a reload does not add another timestamp, and offers to undo.
- Links add at most two timestamps within 15 minutes without asking (`LinkLimiter`), because a foreign link looks like one of the user.
  The window slides, and each device has its own. What counts is the time at which the link was opened, not the time in the link.
  After that, or if the counter cannot be read or saved, the user has to confirm the timestamp; a confirmed one does not count.
- If the clock of the device was set back, stored times in the future are treated as now, so they expire after 15 minutes at the latest.
- `POST /api/v1/stamps` adds a timestamp directly in the backend, for iPhone Shortcuts. It needs a key and has no such limit.
- Both accept `inactive`, for automations whose time is only approximate.
