# UAV-PMS — UAV-based Power Line Inspection Management System (Backend)

Capstone project (SEP490). The system manages the full lifecycle of drone inspections on power transmission lines:
project setup and readiness assessment, mission dispatch, on-site check-in, image/video upload, AI defect detection,
result review, maintenance tickets, and PDF inspection reports.

This repository is the **Backend** (.NET 9 microservices behind an Ocelot API Gateway). Related repositories:

| Component | Repository | Role |
|---|---|---|
| Backend (this repo) | `Eau-Claire/UavPms_Org` | REST API, business logic, database, realtime, AI integration |
| Frontend | [`Eau-Claire/UavPms_FE`](https://github.com/Eau-Claire/UavPms_FE) | Angular web app for the 5 roles |
| AI model | [`Eau-Claire/Uav-Powerline-Defect-Detection`](https://github.com/Eau-Claire/Uav-Powerline-Defect-Detection) | YOLO defect detection training, deployed on Modal GPU |
| Telemetry | [`Eau-Claire/uavpms-telemetry-streaming`](https://github.com/Eau-Claire/uavpms-telemetry-streaming) | Streams live drone position over MQTT (EMQX) to the frontend |

Live deployment: <https://uavpms.ddns.net> (Swagger: <https://uavpms.ddns.net/swagger/index.html>).

---

## 1. Business Flows

**Grid model:** Region (City → Ward) → Transmission line → Tower (ordered) → Span.
A **project** covers **one region and one line**. A **mission** flies a **contiguous range of towers** on that line.
Project progress is counted by completed missions (no per-tower inspection status, no make-up flights).

| Flow | What it does | Main roles |
|---|---|---|
| Sign-in | Password + email OTP, trusted devices, silent token refresh | All roles |
| Projects | Create a project on one line, activate, close | SystemAdmin, Manager |
| **MF01** — Readiness assessment | Pick a contiguous tower range, eligible drones, weather, headcount per role | Manager |
| **MF02** — Mission planning & dispatch | Create a mission from MF01, name the Inspector / Analyst / Technician, all three accept | Manager |
| **MF03** — Field execution | GPS check-in within a radius of the first tower, flight logs, incidents, live telemetry | Inspector |
| **MF04** — AI analysis | Upload images (GPS from EXIF) / videos, AI detects defects on Modal GPU, Analyst reviews | Inspector, Analyst |
| Maintenance | Tickets from confirmed defects, Technician repairs and uploads after-repair photos, Manager verifies | Manager, Technician |
| Reports | Mission / project reports as PDF (Vietnam time, UTC+7), statistics | Manager, SystemAdmin |
| Notifications | Realtime in-app bell (SignalR), email, automatic deadline reminders (Hangfire) | All roles |

**Five roles:** `SystemAdmin`, `Manager`, `Inspector`, `Analyst`, `Technician`. A user may hold several roles.
Except SystemAdmin, every role only sees data **inside its assigned regions** (`UserGeographicScopes`); execution roles
only see missions they are assigned to. Details: [`docs/contracts/rbac-matrix.md`](docs/contracts/rbac-matrix.md).

---

## 2. Architecture

```text
Browser (Angular FE)
   │  HTTPS / WebSocket
   ▼
UavPms.ApiGateway (Ocelot) ── JWT, CORS, aggregated Swagger
   ├── IdentityService ........ sign-in, OTP, JWT/refresh tokens, users, roles, trusted devices
   ├── OperationsService ...... grid assets, drones, projects, MF01–MF03, maintenance, PDF reports, settings
   │                            (owns the EF Core migrations)
   ├── AIInspectionService .... media (MinIO), AI analysis queue, Modal GPU over HTTPS, defect review
   └── NotificationService .... notifications, SignalR /hubs/notifications, Brevo email, Hangfire jobs

Infrastructure: PostgreSQL + PostGIS · RabbitMQ (inter-service events) · Redis · MinIO (S3) · Modal (GPU YOLO)
Drone telemetry: UAV → MQTT (EMQX) → frontend over WSS directly; it does not pass through the backend and is not stored.
```

| Service | Folder | Notes |
|---|---|---|
| API Gateway | `UavPms.ApiGateway` | Single public entry point, `http://localhost:5194` by default |
| IdentityService | `Services/IdentityService` | |
| OperationsService | `Services/OperationsService` | Applies DB migrations when `RUN_MIGRATIONS=true` |
| AIInspectionService | `Services/AIInspectionService` | Images and videos are processed as background jobs; video uses ffmpeg in the image |
| NotificationService | `Services/NotificationService` | Hangfire dashboard at `/hangfire` |
| Shared | `Shared/UavPms.Shared.Contracts` | Shared DTOs, enums, constants, events |

Each service follows Clean Architecture: `API` → `Application` (CQRS / MediatR) → `Domain` → `Infrastructure` (EF Core).
Every response is wrapped in `ApiResponse` (`camelCase`); lists are paginated with `page` / `pageSize`.

**Tech stack:** .NET 9, ASP.NET Core, Ocelot, MediatR, FluentValidation, EF Core + Npgsql/NetTopologySuite,
PostgreSQL 17 + PostGIS, RabbitMQ, Redis, MinIO, Hangfire, SignalR, QuestPDF, Serilog, xUnit + Testcontainers,
Docker Compose, GitHub Actions.

---

## 3. Running Locally

### 3.1. Prerequisites

- Docker Desktop (or Docker Engine + Compose v2)
- .NET SDK 9 (only to build or run tests outside Docker)
- `psql` (PostgreSQL client) to run the seed script
- Node.js 20+ to run the frontend
- A free [Brevo](https://www.brevo.com) account to send OTP emails (sign-in always requires an OTP; there is no bypass)

### 3.2. Create the Docker network and a PostGIS database

The backend compose file does not start PostgreSQL (on the server it runs separately), so locally start a PostGIS
container on the `uavpms-infra` network:

```bash
docker network create uavpms-infra
docker run -d --name uavpms-db --network uavpms-infra \
  -e POSTGRES_USER=uavpms -e POSTGRES_PASSWORD=uavpms_local -e POSTGRES_DB=uavpms \
  -p 127.0.0.1:5432:5432 postgis/postgis:17-3.5
```

### 3.3. Create `.env` in the repository root

This file is never committed. A local template (replace the secrets):

```env
ASPNETCORE_ENVIRONMENT=Development
RUN_MIGRATIONS=true

DB_CONNECTION=Host=uavpms-db;Port=5432;Database=uavpms;Username=uavpms;Password=uavpms_local
HANGFIRE_DB_CONNECTION=Host=uavpms-db;Port=5432;Database=uavpms;Username=uavpms;Password=uavpms_local

JWT_SECRET=<random string, at least 32 characters>
JWT_ISSUER=UavPms
JWT_AUDIENCE=UavPmsClient
JWT_EXPIRY_MINUTES=60

REDIS_PASSWORD=<redis password>
RABBITMQ_USER=uavpms
RABBITMQ_PASSWORD=<rabbitmq password>
INTERNAL_SERVICES_SHARED_KEY=<random string>
AIService_ServiceKey=<random string>

# OTP email (Brevo): API key + a sender address verified in Brevo
BREVO_API_KEY=<api key>
BREVO_FROM_EMAIL=<sender email>
BREVO_FROM_NAME=UavPms System

# Optional — store media in MinIO; leave empty to store files on the container disk
MINIO_ENDPOINT=
MINIO_ACCESS_KEY=
MINIO_SECRET_KEY=
MINIO_BUCKET=uav-media
MINIO_USE_SSL=false
MINIO_PUBLIC_BASE_URL=

# Optional — AI on Modal GPU; when empty, AI analysis runs fail but every other flow works
MODAL_URL=
MODAL_KEY=
MODAL_SECRET=
```

Wrap values that contain special characters in single quotes (`'...'`).

### 3.4. Build and start the backend

```bash
docker compose up -d --build
docker compose logs -f operationsservice   # wait until the migrations have been applied
```

On first start OperationsService creates the whole schema (migrations) and seeds the roles, defect categories and
default `SystemSettings`. Once the schema exists you can set `RUN_MIGRATIONS=false` again.

Check: <http://localhost:5194/health> returns `200`. Each service exposes Swagger when `ASPNETCORE_ENVIRONMENT=Development`.

### 3.5. Seed a sample region and your admin account

```bash
psql "postgresql://uavpms:uavpms_local@localhost:5432/uavpms" \
  -v admin_email=you@gmail.com -v admin_password='Passw0rd@123' \
  -f scripts/seed_local_dev.sql
```

The script creates the Ho Chi Minh City region with 2 wards, a `SystemAdmin` account with your email (so you receive
the OTP), and assigns the HCMC region scope to every active user. It is safe to run more than once. The password needs
8+ characters with upper case, lower case, a digit and a special character.

Then sign in with that email, enter the OTP from your inbox, and create data through the UI in the normal order:
line → towers → drones → users with roles (and regions) → project → MF01 → MF02 → ...

### 3.6. Run the frontend

```bash
git clone https://github.com/Eau-Claire/UavPms_FE.git
cd UavPms_FE
npm ci
npm start        # http://localhost:5173
```

The frontend dev build calls the production API by default. To use your local backend, set `apiBaseUrl` in
`src/environments/environment.development.ts` to `http://localhost:5194/api/v1`. The gateway already allows CORS from
`http://localhost:5173`.

---

## 4. Testing

```bash
dotnet restore UavPms.sln
dotnet build UavPms.sln -c Release --no-restore
dotnet test UavPms.sln -c Release --no-build          # everything (integration tests need Docker for Testcontainers)
```

Run one project or one class while iterating:

```bash
dotnet test Services/OperationsService/UavPms.OperationsService.Tests/UavPms.OperationsService.Tests.csproj
dotnet test Services/OperationsService/UavPms.OperationsService.IntegrationTests/UavPms.OperationsService.IntegrationTests.csproj \
  --filter "FullyQualifiedName~Be204MaintenanceV3Gate5Tests"
```

- Unit tests: xUnit + EF InMemory, one `*.Tests` project per service.
- Gate 5 / integration tests: `WebApplicationFactory<Program>` in-process with real PostgreSQL + PostGIS via
  Testcontainers and real JWTs; no running server needed.
- API tests through the gateway (need the stack running): `tests/playwright-api`, `api-test`.

Full catalog: [`tests/TEST_CATALOG.md`](tests/TEST_CATALOG.md).

---

## 5. Deployment (CI/CD)

| Workflow | Trigger | What it does |
|---|---|---|
| `ci.yml` (Backend CI) | Push / PR | Restore, Release build, tests with Postgres/Redis/RabbitMQ in CI, Docker build check |
| `deploy.yml` | After green CI on `main` (approval on the `production` environment) | SSH to the VPS, verify migrations are applied, `docker compose up`, health checks |
| `ef-core-migrations.yml` | Manual | Rehearses migrations on a copy of the DB and produces a checksummed script |
| `ef-core-migrations-apply.yml` | Manual, after a rehearsal | Backs up the production DB, applies the migrations, verifies |

Migrations live only in OperationsService and reach production only through the two workflows above (no manual SQL).

---

## 6. Documentation

| Topic | File |
|---|---|
| Overall business specification | [`docs/MASTER_SYSTEM_SPEC.md`](docs/MASTER_SYSTEM_SPEC.md) |
| Endpoint list | [`docs/contracts/api-index.md`](docs/contracts/api-index.md), [`docs/contracts/openapi.json`](docs/contracts/openapi.json) |
| Permissions by role / region | [`docs/contracts/rbac-matrix.md`](docs/contracts/rbac-matrix.md) |
| SignalR & MQTT | [`docs/contracts/realtime-events.md`](docs/contracts/realtime-events.md) |
| Backend ↔ frontend changes | [`docs/contracts/HANDOFF.md`](docs/contracts/HANDOFF.md) |
| Database design | [`docs/database-design/README.md`](docs/database-design/README.md) |
| Code conventions, service architecture | [`docs/conventions.md`](docs/conventions.md), [`docs/service-architecture.md`](docs/service-architecture.md) |
| Requirements per batch (spec, acceptance) | [`specs/`](specs/), traceability in [`specs/RTM.md`](specs/RTM.md) |
| Diagrams (use case, sequence, class, activity) | [`docs/diagrams/`](docs/diagrams/) |

---

## 7. Troubleshooting

- **`docker compose up` complains about a missing variable:** check `.env` has every variable from section 3.3, especially `REDIS_PASSWORD`, `RABBITMQ_USER`, `RABBITMQ_PASSWORD`, `JWT_SECRET`, `DB_CONNECTION`.
- **Services cannot reach the database:** the `uavpms-db` container must be on the `uavpms-infra` network and `DB_CONNECTION` must use `Host=uavpms-db`.
- **No OTP email arrives:** check `BREVO_API_KEY`, that the sender address is verified in Brevo, and the `identityservice` logs.
- **Signed in but no data is visible:** the user has no region scope yet; a SystemAdmin assigns regions in user management.
- **CORS error in the browser:** add the frontend origin to `Cors:AllowedOrigins` in `UavPms.ApiGateway/appsettings.json`.
- **AI analysis fails:** `MODAL_URL`, `MODAL_KEY` and `MODAL_SECRET` are not set in `.env` (the `Modal__Url` / `Modal__Key` / `Modal__Secret` names also work).
- **Large images are rejected:** the upload limit is 50 MB at most (`Media:MaxUploadSizeMb` in system settings, capped at 50 by the gateway).
