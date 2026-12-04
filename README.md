# boligoen

Read-only .NET 10 client for [boligoen.dk](https://boligoen.dk): logs in, runs a search and lists the departments that the site marks as free.

It reports three kinds of markings:

| Kind | On the site |
|---|---|
| `ledige` | button **Vis ledige lejemål** (`freeBtn_{type}_{company}_{department}`, `HasAvaliable`) |
| `tidsbegrænsede` | button **Vis tidsbegrænsede lejemål** (`HasAvaliableTimeLimited`) |
| `kort ventetid` | department flagged `ShortWaittime` (turn off with `--no-short-waittime`) |

## PWA (map + filters)

`src/Boligoen.Web` is a .NET 10 minimal API that serves a small PWA: a Leaflet/OpenStreetMap map of the departments plus filters on marking, type, rooms, size, rent, deposit, postcode, move-in date and elevator.

- `GET /api/listings` returns the flattened snapshot (cached for `Boligoen__RefreshMinutes`, default 15). `?refresh=true` forces a new login, at most once a minute.
- `GET /health` for health checks.

### Deploy (Docker / Coolify)

Build from the repo root `Dockerfile` (port 8080) and set:

| Env var | Value |
|---|---|
| `Boligoen__Username` | brugernummer or e-mail on boligoen.dk |
| `Boligoen__Password` | password |
| `Boligoen__RefreshMinutes` | optional, default 15 |

Locally: `dotnet user-secrets set Boligoen:Username ... --project src/Boligoen.Web` and `dotnet run --project src/Boligoen.Web`.

## CLI

```bash
cd src/Boligoen.Cli
dotnet user-secrets set Boligoen:Username "<brugernummer eller e-mail>"
dotnet user-secrets set Boligoen:Password "<kodeord>"
dotnet run              # text list
dotnet run -- --json    # JSON
```

Environment variables `Boligoen__Username` / `Boligoen__Password` work too.

## How it talks to the site

1. `GET /` and read the `ufprt` anti-forgery token from the login form.
2. `POST /` (multipart: `RedirectUrl`, `Username`, `Password`, `ufprt`). Success is a 302 to `/min-side/`.
3. `GET /soeg-bolig/`, read the search form's `ufprt`, and `POST /soeg-bolig/` with the criteria. They are stored in the session.
4. `GET /BoligExtra/aspx/DoSearch` with `X-Requested-With: XMLHttpRequest` and a `Referer` header (without them the site 302s to `/500.html`). This returns every department with `TenancyRenderGroups[].Tenancies[]`.

The client only reads. It never calls the endpoints that apply for a tenancy or change the waiting list.
