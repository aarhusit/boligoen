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

The map and search work without login. boligoen.dk's search is public, so the app runs it anonymously and shares that one cached result (refreshed every `Boligoen__RefreshMinutes`, default 15) between all visitors.

Personal data needs login. Visitors log in on `/login.html` with their own boligoen.dk login to see their queue numbers, waiting list and offers. The form posts to `POST /login`, which logs in on boligoen.dk and keeps only that site's cookies in an in-memory session behind an HttpOnly session cookie. The password is never stored, and personal data is cached per session only. A session ends when the browser closes, after `Boligoen__IdleMinutes` (default 120) without use, on `POST /logout`, or when the app restarts.

- `GET /api/listings` returns the public listings. With a session, it adds that user's queue numbers, waiting list and offers. `?refresh=true` refreshes, at most once a minute. When the boligoen.dk session has expired, the response is anonymous and carries `X-Session: expired`.
- `GET /api/me` returns the logged-in member's name, or 401.
- `GET /health` for health checks.

Login attempts are limited to 10 per 5 minutes per IP.

### Deploy (Docker / Coolify)

Build from the repo root `Dockerfile` (port 8080). No credentials are needed in the environment. Optional settings: `Boligoen__RefreshMinutes`, `Boligoen__IdleMinutes`, `Boligoen__MaxSessions` (default 200).

`Anthropic__ApiKey` (optional) turns on the "Tjek for tidsbegrænsning" button on each offer: the server fetches the offer letter PDF with the member's own session and asks Claude (claude-opus-5-5) what it says about a time-limited lease. Only the PDF is sent; results are cached in memory by the PDF's hash. CLI: `dotnet run --project src/Boligoen.Cli -- analyze-pdf tilbud.pdf`.

Locally: `dotnet run --project src/Boligoen.Web` and log in on http://localhost:5177.

## CLI

```bash
cd src/Boligoen.Cli
dotnet user-secrets set Boligoen:Username "<brugernummer eller e-mail>"
dotnet user-secrets set Boligoen:Password "<kodeord>"
dotnet run              # text list
dotnet run -- --json    # JSON
```

Environment variables `Boligoen__Username` / `Boligoen__Password` work too.

## Ids

A tenancy id is `{CompanyNo}_{DepartmentNo}_{TenancyNo}`, e.g. `167_311_252`: housing company 167 (Civica), department 311, tenancy 252. A department key is the first two parts. Company names come from the site's own `SetCompanyName` helper (`/BoligExtra/Scripts/jsrender.extensions.js`) and live in `Companies.cs`.

## How it talks to the site

1. `GET /` and read the `ufprt` anti-forgery token from the login form.
2. `POST /` (multipart: `RedirectUrl`, `Username`, `Password`, `ufprt`). Success is a 302 to `/min-side/`.
3. `GET /soeg-bolig/`, read the search form's `ufprt`, and `POST /soeg-bolig/` with the criteria. They are stored in the session.
4. `GET /BoligExtra/aspx/DoSearch` with `X-Requested-With: XMLHttpRequest` and a `Referer` header (without them the site 302s to `/500.html`). This returns every department with `TenancyRenderGroups[].Tenancies[]`.

The client only reads. It never calls the endpoints that apply for a tenancy or change the waiting list.
