# Instructions for coding agents

This file complements the documentation. Read first:

- [Specification.md](Specification.md): requirements and the decisions taken. They are binding.
- [docs/Architecture.md](docs/Architecture.md): overview and entry point to the detailed documents in `docs/architecture/`. Read the matching one, including its rules, before you change an area.
- [README.md](README.md): how to run and configure the app, and how to create migrations.
- [docs/Azure.md](docs/Azure.md): how to operate it in Azure.

## Workflow

- `main` is changed only by merging pull requests. Never commit or push to it directly.
- Before you open a pull request, build and test in Release like the CI does.
- A pull request may be merged only if the CI is green **and** the Codex review below is done. Only pull requests from Dependabot do not need the review.

### Always update the documentation

Every change updates all affected documents **in the same pull request**, never later:

| Document | Update it when this changes |
|----------|-----------------------------|
| `README.md` | Features, settings, links and shortcuts, installation, backup, development commands |
| `Specification.md` | A requirement or a decision; add a dated section |
| `docs/Architecture.md` | Components, project references, important decisions, the list of documents |
| `docs/architecture/Assemblies.md` | Projects, folders, important types, test tools |
| `docs/architecture/RuntimeView.md` | Deployment options, flows at run time |
| `docs/architecture/Blazor.md` | Pages, components, services, host interfaces, storage in the browser, offline support |
| `docs/architecture/Backend.md` | Endpoints, pipeline, authentication, data model, databases, configuration |
| `docs/architecture/DomainAndSync.md` | Rules for time, changes and sync |
| `docs/Azure.md` | Settings, sign-in, rights in the database, deployment, operation, costs |
| `AGENTS.md` | Workflow, conventions, things which are easy to miss |

- Search all documents for the names and values you change, also in tables and Mermaid diagrams. The same fact can be in several documents.
- Check the documentation against the code, not against your plan.
- If no document is affected, say so in the pull request.

### Mandatory before every merge, except for Dependabot: Codex review

Every pull request, except those from Dependabot, needs a review by Codex for **security and best practices**, with the model **Astra 6.3** (`gpt-6.3-astra`)
and reasoning effort **medium**. A review by another model or tool does not replace it.

Run it in the checked-out branch, with everything committed:

```powershell
git fetch origin
codex review -c review_model=gpt-6.3-astra -c model_reasoning_effort=medium "Review the changes of this branch against origin/main (git diff origin/main...HEAD) for security problems and violations of best practices. Follow AGENTS.md. Report each finding with severity, file and line."
```

- Pass the model and the effort explicitly, because the personal Codex configuration may contain others. The output starts with the values used; check them.
- Check in the output that Codex could read the diff. On Windows its sandbox can block commands, and "no findings" without the diff is not a review.
- `--base` cannot be combined with own instructions, therefore the prompt names the diff.
- Double-check every finding against the code, the specification and the architecture before you change anything. Codex can be wrong.
- If you are in doubt whether a finding is valid or how to fix it, ask the user before you change anything.
- Fix the findings which you have confirmed. If you do not fix one, give the reason in the pull request.
- The review must cover the last commit. Repeat it after every further change.
- Note the result in the pull request: model, effort, reviewed commit, findings and what was done about them.
- If the review cannot run, do not merge. Tell the user instead.

## Build and test

```powershell
dotnet build Timekeeper.slnx -c Release
dotnet test Timekeeper.slnx -c Release --no-build
```

- Warnings are errors in all projects.
- `Timekeeper.Server.Tests` takes by far the longest, because it starts SQL Server in a container. While you work, run only the project you need, for example `dotnet test tests/Timekeeper.Core.Tests`.
- Without Docker the SQL Server tests are skipped locally. Check the number of skipped tests, and say so if they did not run.
- After one build, the test projects can run at the same time with `--no-build`. Do not run several builds of the same checkout at once.

## Conventions

- Code, comments, documentation and commit messages are in English. Commit subjects are in the imperative, without a prefix.
- Comments explain why, not what.
- Test names are sentences with underscores: `German_and_English_have_the_same_keys_and_placeholders`.
- Tests never use the real clock. Use `FakeTimeProvider` or `FakeClock`, and the existing fakes and `TestServer` instead of a mocking library.

## Easy to miss

- **JSON:** a new type which is stored or sent must be registered in `CoreJsonContext`. Serialization by reflection can work in a debug build and fail in the published, trimmed app.
- **Texts:** every text of the user interface needs an entry in both `Texts.resx` (English) and `Texts.de.resx` (German). Keys such as `Sync…`, `State…` and `Add…` are built from enum names, so a new enum value needs a text too.
- **Database:** a change of the model needs a migration for SQLite and one for SQL Server.
- **Sync contract:** an installed PWA can be older than the server. Changes to the API must stay compatible with it.
- **Server paths:** put new endpoints below `/api/`. The service worker answers navigations to other paths, except `/health`, with `index.html`.
- **New project:** add it to `Timekeeper.slnx`. If the server depends on it, also add its project file to the restore step in the `Dockerfile`.
- **Service worker:** `dotnet run` uses an empty development version. Test offline use and updates with a published build.
- **Packages:** the project files explain why some versions are fixed; `.github/dependabot.yml` contains the matching rules. Do not remove or raise these packages without reading both.
- **GitHub Actions:** pin every action to the full commit SHA, with the exact version as a comment (`uses: actions/checkout@<sha> # v7.0.1`), because a tag can be moved. Dependabot updates both. For an annotated tag take the commit, not the tag object.
- **Secrets:** API keys and connection strings belong in user secrets or environment variables, never in `appsettings*.json`, tests or logs.

## Review guidelines

In addition to general security and best practices, check these points:

- Every new endpoint requires the right policy; it is anonymous only if there is a stated reason. An endpoint which accepts requests without a JSON body must not accept the session cookie.
- Data is read and written only through `UserDataWriter` and only for the user from `ICurrentUser`, never for a user id from the request.
- Input is validated on the server, including sizes and counts.
- Neither API keys, connection strings, cookies nor personal data appear in logs, error messages or URLs.
- Text from users is never rendered as raw HTML, and is written to Excel files as text, never as a formula.
- The documentation matches the change, see [Always update the documentation](#always-update-the-documentation).
- Workflows keep minimal permissions, and new packages have no known vulnerabilities.
