# Timekeeper

Create an app to add either just several hours and/or several timestamps.
There needs to be a button to add a current timestamp.

I need to be able to add, edit or delete timestamps.

You calculate the time between the timestamps and add up all hours or time slices per day.
And you show the difference to the workday.

In the settings, I can add how long a workday is.

Store the timestamps so I can hold one year easily.

I need to be able to export it as excel or as raw data.

Create for now a Blazor app which I can run as PWA on an iPhone. 
The app needs to run also on Windows and be able to be served from as WebApp.
Create also links for adding a timestamp, so I can then use shortcuts to automate it.

Later, there might be a MAUI app using the same code.

I need to see a day, a week or a month.
The timestamps need to be stored locally.

Create also a backend in dotnet, so the timestamps can be synched to a backend.

## Clarifications (2026-12-24)

Questions raised before the implementation, and the decisions taken.

| # | Question | Decision |
|---|----------|----------|
| 1 | How are timestamps turned into working time? | **Alternating in/out.** The timestamps of a day are sorted and paired: 1st–2nd, 3rd–4th, and so on. One button and one link are enough. An open last timestamp keeps running until now if it is today; on a past day it is flagged as incomplete. |
| 2 | How is the length of a workday configured? | **One value plus workdays.** A single duration, and a selection of the weekdays that are workdays. |
| 3 | Who uses the backend and how is access protected? | **API key to start with.** A connection to Microsoft Entra will probably follow. Only the API key is implemented now, but the architecture must allow for that extension. |
| 4 | Which language does the user interface have? | **German and English.** It follows the browser language and can be switched in the settings. |
| 5 | How do iPhone Shortcuts add a timestamp, given that iOS separates the storage of Safari and of an installed PWA? | **Link and backend call.** The link `/add` works everywhere. In addition the backend has an endpoint which a shortcut can call directly with the API key, without opening an app. The PWA fetches the timestamp with the next sync. |
| 6 | What happens with work past midnight? | **Days are strictly separate.** For night work, add timestamps at 23:59 and 00:00 yourself. A forgotten timestamp therefore never distorts the following day. |
| 7 | How is the app delivered? | **The backend serves the PWA, with Docker.** A single ASP.NET Core service provides the API and the PWA from the same origin. The PWA can still be hosted separately as static files. |
| 8 | May manually entered hours be negative? | **Yes.** Manual entries can add or subtract time (for example -0:30 for a break), each with an optional note. |

## Extension: inactive timestamps (2026-12-24)

It must be possible to send inactive timestamps automatically. The user then activates them or sets a time.

Use case: geofencing adds a timestamp when arriving at or leaving a place. The time may not be exact, but it helps as an orientation.

- An inactive timestamp is shown on its day at its time, but it does not count. It has no influence on the in/out pairs, the totals or the state of the day.
- Activating it uses the time that was sent. Editing it sets a time by hand and activates it as well. It can also be deleted.
- It can be sent with the link `/add?inactive=true` and with the backend call (`"inactive": true`).
- It is synced and exported like any other timestamp, marked as inactive.

## Extension: PDF export (2026-12-24)

It must be possible to export a period, for example a whole month, as PDF.

- The PDF is an A4 report with one row per day: date, times, note, worked time, target and difference, followed by the total. A normal month fits on one page.
- It is available on the export page for any range, and in the month view with one button for the month shown.
- Inactive timestamps are not listed, but their number is mentioned.

## Decision: limit for links (2026-12-25)

A link adds a timestamp as soon as it is opened, and the app cannot tell a foreign link from one of the user.

- Links keep adding timestamps without a click, but at most two within any 15 minutes on a device. All tabs count together, and inactive timestamps count as well. Undoing does not give one back.
- After that the app adds nothing by itself. It shows the date, the time and the note, and adds the timestamp if the user confirms it. A confirmed timestamp does not count.
- If the app cannot count, it asks as well.
- The limit applies neither to the button in the app nor to the backend call, which needs a key.

## Extension: sign-in with Microsoft Entra ID (2026-12-25)

It must be possible to sign in with Microsoft Entra ID. This is only an option; the API key keeps working, also without any Entra configuration.

- Only one user records time. Exactly one configured account may sign in, and it gets the same data as the API key.
- The app offers the sign-in only if the server has it configured. iPhone Shortcuts continue to use the API key.
- If the sign-in expires, the app keeps working offline and asks for a new sign-in.
- A short document describes how to run the app securely in Azure, taking the costs into account: [docs/Azure.md](docs/Azure.md).

## Decision: notes in the CSV export (2026-12-25)

A spreadsheet runs a CSV field as a formula if it starts with a character such as `=`, and a note can come from a foreign link (`/add?note=...`).

- The CSV export puts an apostrophe before a note which starts with `=`, `+`, `-` or `@` (also after white space or in the full-width form), or with a tab or line break.
- Such a note therefore differs from the original, although the CSV is raw data. Opening the file safely is more important, because it is mostly opened in a spreadsheet.
- All other fields are generated by the app and stay unchanged, for example a negative duration or the UTC offset.
- The JSON export contains every note unchanged and is the format for further processing. The Excel export stores notes as text and does not need the apostrophe.
- The protection assumes that the file is read with its separator `;`. If a program splits the lines at another character, a part of a note can still become the start of a field.

## Decision: security headers (2026-12-25)

The server restricts with HTTP headers what a browser may do with the app. The details are in [Backend structure](docs/architecture/Backend.md#response-headers).

- Scripts run only if they come from the server of the app, and no other site can embed the app.
- The app syncs with any server which uses HTTPS. HTTP is allowed only for the server which provides the app, and for `localhost` and `127.0.0.1`. An app which was opened with HTTP can therefore no longer sync with another HTTP server in the local network; that server needs HTTPS.
- A browser which has opened the app with HTTPS uses only HTTPS for this host name for one year, on all ports. This does not apply to `localhost` and to other host names of the domain.
- An installed app gets changed headers with an update.

## Decision: only encrypted connections for the sync (2026-12-25)

With HTTP, anybody in the network could read and change the API key and all entries. The browser blocks such a connection to another server since the decision above, but the app only said that the server cannot be reached.

- The app itself checks the same rule: HTTPS for every server, HTTP only for the server which provides the app, and for `localhost` and `127.0.0.1`.
- The settings reject another address with HTTP and name the reason. Nothing is changed by the attempt.
- An address which was stored before is not used any more. The app sends nothing to it, and the sync status names the reason. The address is not changed to HTTPS automatically, because the user has to confirm another server.
- With Docker, the port of the server is reachable only from the same computer. Another address can be set, for a reverse proxy elsewhere or for a network which the user trusts.

## Decision: allowed dates (2026-12-25)

The app opens only days of the years 1900 to 2200. The stamp endpoint and the sync accepted others, for example after a typing error in a shortcut. Such an entry could not be opened, and it shifted the first recorded day.

- The same limits apply everywhere: in the app, in the stamp endpoint, which rejects the request, and in the sync.
- The sync ignores an entry outside the limits instead of rejecting the request, so that an entry from before this decision cannot stop the sync of a device.
- Existing entries are neither deleted nor changed automatically. A correction or a deletion is accepted.

## Decision: editing while a sync runs (2026-12-25)

A sync can store a newer version of an entry while its edit dialog is open.

- Saving changes only what the user has changed in the dialog. Everything else is taken from the newer version, without asking.
- Day and time of a timestamp are treated as one value. Mixing them could give a point in time which nobody has entered.
- Between devices the later change of an entry still wins as a whole.

## Extension: separate key for timestamps (2026-12-25)

The API key in an iPhone Shortcut also gives access to the complete sync. Whoever gets the shortcut could read, change and delete all entries.

- The server has an optional second key, `Timekeeper:StampApiKey`. It can only add timestamps with the backend call; the sync rejects it.
- The API key keeps working for both, so that existing installations and shortcuts do not have to be changed.
- The two keys must differ, otherwise the server does not start.
- This is the recommended key for shortcuts. Together with the Entra sign-in, the API key can then stay empty.

## Decision: API key after the sign-in with Entra ID (2026-12-25)

The API key is stored in the browser, where scripts of the app can read it. The session of the sign-in is in a cookie which they cannot read.

- After a successful sign-in the app removes the stored API key from the device. A failed sign-in changes nothing, and neither does a foreign link to the page which completes the sign-in.
- To use the key again on the device, it has to be entered again. It stays valid on the server, for iPhone Shortcuts and other devices.
- The key is not encrypted in the browser. The key for the encryption would have to be there as well, so this would hardly protect it.

## Decision: sign-out ends the sync (2026-12-25)

After signing out, nobody expects that the app still exchanges data with the server.

- Signing out ends the session and turns the sync off on this device. An API key which is still stored there is removed.
- A sign-in which was started before and is completed with Microsoft only afterwards does not turn the sync on again. It creates a new session, because the user has signed in once more. As long as a session exists, the settings show it and offer to sign out, also if the sync does not use it. In that case signing out ends only the session.
- The entries stay on the device, and the app says so.
- The API key is offered as another way. It is used only after the user has entered it and turned on the sync again.
- Other open tabs turn off the sync as well, before they would sync again. If the sync does not use the session, they show its end only when the settings are opened again; the access has ended nevertheless. What was set up in another tab since the sign-out there stays unchanged.
- Without a connection to the server the sign-out fails with a message and changes nothing, because the session would continue to exist.

## Decision: change of the server address (2026-12-25)

The API key and the entries must not reach another server without the user wanting it, for example after a typing error in the address.

- If the server address changes, the app removes the API key, stops using the Microsoft account and turns the sync off. This also applies when the address is emptied or was empty before.
- The user confirms the new server by setting up the access again and turning on the sync. Signing in with Microsoft does both, but only for the server of the app. While the sync is off, the settings say that it sends all entries of the device to the server.
- The confirmation applies only to the address which the settings show. If another tab has changed it in the meantime, the app shows the new address and asks for the input again.
- Another spelling with white space or a slash at the end is the same server.

## Decision: finished Docker image (2026-12-26)

The server should run on a NAS at home. Building the image there or copying it by hand is slow and is easily forgotten, and then the security updates of .NET are missing as well.

- GitHub builds the image and publishes it in its container registry after a change of `main`, and once a week. It is public like the source code and contains no keys and no data.
- Only a build whose tests have passed is published, and only from `main`. Pull requests never publish.
- The image is built for x64 only.
- The user decides when the server is updated. Each image keeps a tag of its own, so that it is possible to go back.
