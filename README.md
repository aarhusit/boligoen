# boligoen

Read-only .NET 10 client for [boligoen.dk](https://boligoen.dk): logs in, runs a search and lists the departments that the site marks as free.

It reports three kinds of markings:

| Kind | On the site |
|---|---|
| `ledige` | button **Vis ledige lejemål** (`freeBtn_{type}_{company}_{department}`, `HasAvaliable`) |
| `tidsbegrænsede` | button **Vis tidsbegrænsede lejemål** (`HasAvaliableTimeLimited`) |
| `kort ventetid` | department flagged `ShortWaittime` (turn off with `--no-short-waittime`) |

## Run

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
