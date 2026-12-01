# H1Stats

Operational intelligence platform for Hearts 1st.

## Ports (runs alongside GPH_patList_importer)

| Service | Port | Notes |
|---------|------|-------|
| Frontend (Vite) | **5180** | `http://localhost:5180` |
| Backend (ASP.NET) | **5002** | `http://localhost:5002` |
| GPH app (for reference) | 5173 / 3001 | Leave unchanged |

## Prerequisites

- **Node.js** 18+ (frontend)
- **.NET 8 SDK** (backend) — [download](https://dotnet.microsoft.com/download/dotnet/8.0)
- **SQL Server** access to H1PACS (192.168.12.205) — read-only login `h1stats`

## Quick Start

### Frontend

```bash
cd frontend
npm install
npm run dev
```

Open http://localhost:5180

Default dev login (until SQL auth is wired): **admin** / **admin**

### Backend

Install .NET 8 SDK, then:

```bash
cd backend
dotnet restore
dotnet run --project src/H1Stats.Api
```

API: http://localhost:5002  
Health: http://localhost:5002/api/health

Configure SQL connection in `backend/src/H1Stats.Api/appsettings.Development.json`.

### Medications (AMT lookup)

The **Medications** menu searches the Australian Medicines Terminology through a FHIR terminology
server (Ontoserver), proxied by `api/medications`. The `Amt` section of `appsettings.json` defaults to
the public CSIRO demonstration server so it works out of the box, but that server is rate limited and has
no service guarantee. For daily clinical use, register for free NCTS client credentials and set:

| Setting (`Amt:*`) | Environment variable | Value |
| --- | --- | --- |
| `BaseUrl` | `AMT_BASE_URL` | `https://api.healthterminologies.gov.au/integration/v2/fhir` |
| `ClientId` | `AMT_CLIENT_ID` | NCTS client id |
| `ClientSecret` | `AMT_CLIENT_SECRET` | NCTS client secret |

Credentials stay on the server and are never sent to the browser.

#### PBS data (ATC class and PBS uses)

The medicine details also show the ATC classification and PBS-subsidised uses (indications and
restriction text). These come from the Department of Health PBS API
(`https://data-api.health.gov.au/pbs/api/v3`), which needs a free `Subscription-Key` from
<https://data-api-portal.health.gov.au/>. Without a key the page still works and shows a note instead.

| Setting (`Pbs:*`) | Environment variable | Value |
| --- | --- | --- |
| `SubscriptionKey` | `PBS_SUBSCRIPTION_KEY` | Key from the PBS developer portal |
| `BaseUrl` | `PBS_BASE_URL` | Optional; defaults to the URL above |

The PBS API is rate limited (the key's quota is shared by all users, and the API reports it in its
`X-Rate-Limit-*` headers), so lookups never call it. When a key is set, the API downloads the current monthly
schedule in the background (shortly after start-up, then it checks every 12 hours for a new schedule) and keeps a
condensed copy in `App_Data/pbs-data.json`. The first download takes
a long time (many paged requests); an interrupted download resumes from the tables already fetched
(`App_Data/pbs-staging`). To start a download without restarting, `POST api/medications/pbs/refresh`;
progress is at `GET api/medications/pbs/status`.

PBS uses are subsidy criteria for PBS-listed medicines, not the full approved indications. The details panel
links to the TGA Product Information for those.

## Project Structure

```
H1Stats/
├── docs/           PRD, engineering principles
├── frontend/       React + TypeScript + Tailwind (Hearts 1st branding)
└── backend/
    └── src/
        ├── H1Stats.Api/           Web API, controllers, DI bootstrap
        ├── H1Stats.Core/          Domain models, module registry, interfaces
        └── H1Stats.Infrastructure/ SQL repositories, auth, configuration
```

## Branding

Hearts 1st palette (from logo):

- Primary teal: `#33758F`
- Accent burgundy: `#A63746`

See `frontend/tailwind.config.js` for full `brand.*` tokens.

## Documentation

- [PRD](docs/PRD.md)
- [Engineering Principles](docs/ENGINEERING_PRINCIPLES.md)
