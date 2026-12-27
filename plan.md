# Step 1a: Project Setup Plan

## Overview
Set up the foundational structure for the Real Estate Map-Search Platform, including:
- Solution structure (Clean Architecture modular monolith)
- Next.js frontend application
- Docker compose with SQL Server, Elasticsearch, and Kibana
- Basic CI pipeline

## 1. Solution Structure (Backend)

### Create .sln file
```powershell
# Root directory solution file
dotnet new sln --output .
```

### Module projects (Clean Architecture)
Each module follows Clean Architecture with:
- `Domain/` - Entities, enums, base interfaces
- `Application/` - Application services, DTOs, validation (FluentValidation)
- `Infrastructure/` - EF Core persistence, external services
- `Api/` - ASP.NET Core minimal/API controllers

**Module structure per folder:**
```
Modules/Identity/
  Identity.Domain/
  Identity.Application/
  Identity.Infrastructure/
  Identity.Api/

Modules/Listings/
  Listings.Domain/
  Listings.Application/
  Listings.Infrastructure/
  Listings.Api/
... (same for Search, Messaging, Bookings, Admin)
```

### Why this structure?
- **Modular monolith**: Each module is independently buildable but deployed together
- **Clean Architecture**: Separation of concerns, testable business logic
- **FluentValidation**: Server-side validation as per PRD security basics
- **EF Core**: ORM for SQL Server with spatial support

## 2. Frontend (Next.js)

### Create Next.js app
```powershell
cd frontend
dotnet new nextjs --typescript --tailwind --eslint --src-dir --import-alias "@/*"
```

### Configuration
- **Tailwind CSS**: Already configured per stack table
- **ArcGIS Maps SDK**: Will be added in Phase 1b, but project structure ready
- **RTL support**: `dir="rtl"` on `<html>` for Arabic first
- **ESLint**: For code quality (per PRD: "Validate all inputs on the server" - also applies client-side)

### Key pages for Step 1a
- `/` - Homepage with search interface
- `/auth/login` - Email authentication
- `/auth/register` - User registration
- `/listings/create` - Broker listing creation (pending approval)
- `/admin/queue` - Admin review dashboard

## 3. Docker Compose (Step 1a)

### Services needed:
- **SQL Server**: Source of truth for data
- **Elasticsearch**: Search index (published listings behind alias)
- **Kibana**: Elasticsearch UI for testing/debugging

```yaml
version: '3.8'

services:
  sqlserver:
    image: mcr.microsoft.com/mssql/server:2022-latest
    environment:
      ACCEPT_EULA: "Y"
      SA_PASSWORD: "ChangeMe_Sql123"
    ports:
      - "1433:1433"
    volumes:
      - sql_data:/var/opt/mssql
    healthcheck:
      test: ["CMD", "bash", "-c", "/opt/mssql/bin/sqlservr --status"]
      interval: 10s
      timeout: 5s
      retries: 5

  elasticsearch:
    image: docker.elastic.co/elasticsearch/elasticsearch:8.10.0
    environment:
      - discovery.type=single-node
      - ELASTICSEARCH_PASSWORD=ChangeMe_Elastic123
    ports:
      - "9200:9200"
    volumes:
      - es_data:/usr/share/elasticsearch/data
    healthcheck:
      test: ["CMD", "curl", "-f", "http://localhost:9200/_cluster/health"]
      interval: 10s
      timeout: 5s
      retries: 5

  kibana:
    image: docker.elastic.co/kibana/kibana:8.10.0
    environment:
      - ELASTICSEARCH_HOSTS=http://localhost:9200
    ports:
      - "5601:5601"
    depends_on:
      elasticsearch:
        condition: service_healthy

volumes:
  sql_data:
  es_data:
```

### Why these choices?
- **SQL Server 2022**: Per PRD - "SQL Server is the source of truth"
- **Elasticsearch 8.10**: Per stack table - "Elasticsearch, Kibana"
- **Kibana**: For debugging search queries and viewing the index
- **Same network**: All services on `realstate_default` network
- **Health checks**: Ensure services are ready before app starts

## 4. Entity Framework Core SQL Server Setup

### Docker volume for SQL data persistence
- Volume name: `realstate_sql`
- SQL Server sa password stored in environment variable (not hardcoded)
- Initial schema created via EF Core migrations

### Initial migration setup
```powershell
# In each module's Infrastructure project
dotnet ef migrations add InitialCreate
dotnet ef database update
```

## 5. CI Pipeline (GitHub Actions)

### Minimal workflow for Step 1a
```yaml
name: CI

on:
  push:
    branches: [ main ]
  pull_request:
    branches: [ main ]

jobs:
  build:
    runs-on: windows-latest
    strategy:
      matrix:
        project: [Backend, Frontend]

    steps:
      - uses: actions/checkout@v4

      - name: Install .NET
        uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '10.0'

      - name: Install Node.js
        uses: actions/setup-node@v4
        with:
          node-version: '20'

      - name: Restore dependencies
        if: matrix.project == 'Backend'
        run: dotnet restore

      - name: Build
        if: matrix.project == 'Backend'
        run: dotnet build --configuration Release

      - name: Frontend build
        if: matrix.project == 'Frontend'
        run: npm run build

      - name: Lint
        if: matrix.project == 'Frontend'
        run: npm run lint
```

### Why GitHub Actions?
- Per PRD: "DevOps: Docker Compose, GitHub Actions"
- Integrated with git repository
- Free for public/private repos
- Windows runners for .NET, Linux for Node

## 6. Initial Data Seeding

### SQL Server initial data
- Cities: Riyadh (launch city)
- Districts: Starting districts in Riyadh
- Places: Schools, mosques, metro stations (synthetic data for development)

### Elasticsearch index template
- Mapping for `listings` index with all fields from PRD Section 8
- Alias `listings` pointing to the index
- Arabic analyzer for `description` field

## 7. Authentication (Email - Step 1a)

### ASP.NET Core Identity setup
- **Users table**: Email, password hash, profile data
- **Authentication flow**:
  1. POST `/auth/register` - Create account with email/password
  2. POST `/auth/login` - Return refresh token in HttpOnly Secure cookie
  3. POST `/auth/refresh` - Refresh access token using refresh token
- **Security per PRD**:
  - Tokens in HttpOnly Secure cookies
  - CSRF protection
  - No tokens in localStorage
  - Temporary lockout after failed attempts

## 8. Listing Create & Review Workflow

### Draft -> PendingReview -> Published | Rejected

### Steps for Step 1a:
1. Broker creates listing via `/listings` POST
2. Listing saved as `Draft` status
3. Admin reviews via `/listings/{id}/review` POST
4. Admin can approve (Published) or reject (with reason)
5. Rejected listings return to draft with feedback

### Validation (per PRD):
- Price > 0
- Area > 0
- Location inside supported city (Riyadh)
- District auto-detected from coordinates

## 9. Search Filters (Basic)

### Phase 1a filter endpoints:
- `purpose` (sale/rent)
- `propertyType` (apartment/villa/commercial)
- `price` (range)
- `area` (range)
- `bedrooms` (integer)
- `district` (keyword)

### Implementation:
- POST `/search` with filter parameters
- SQL Server query with WHERE clauses
- Basic pagination (skip/take)
- Facet counts for UI

## 10. Outbox Pattern

### Why Outbox?
Per PRD Section 6:
- "Every change, including removal, goes through the Outbox"
- "A listing version number (ES external version) stops older events overwriting newer data"
- "Elasticsearch down: messages stay in the Outbox"

### Implementation:
- OutboxMessages table in SQL Server
- Background worker processes outbox
- Idempotent processing with version tracking
- Reindex command rebuilds index from SQL

## 11. Database Schema (Initial)

### Key tables (per PRD Section 8):
- **Users**: Id, Email, Name, Role
- **Offices**: Id, Name, Address, CityId
- **Cities**: Id, Name, Country
- **Districts**: Id, Name, CityId, Boundary (GEOJSON)
- **Places**: Id, Name, Type (school/mosque/metro), Location (geography)
- **Listings**: Id, Title, Description, Price, Area, Bedrooms, Purpose, PropertyType, CityId, DistrictId, Status, PublishedAt, Version
- **ListingImages**: Id, ListingId, Url, Order
- **OutboxMessages**: Id, Type, Payload, CreatedAt, ProcessedAt, Version

## 12. Risks & Mitigations

| Risk | Mitigation |
|---|---|
| SQL Server spatial data types | Use EF Core spatial functions; test with .STBuffer() |
| Elasticsearch mapping mismatch | Use index templates; reindex command available |
| Docker compose on Windows | Use WSL2 backend; verify volumes mount correctly |
| RTL layout bugs | Test with `dir="rtl"` from start; ArcGIS SDK supports RTL |
| Authentication security | Follow PRD: HttpOnly Secure cookies, CSRF, no localStorage |

## 13. Next Steps (After 1a Approval)

Once Step 1a is approved and implemented, Phase 1b will include:
- Google login integration
- Map drawing and area search
- Proximity search (near schools/mosques/metro)
- Photo upload with presigned URLs
- Marker clustering on map

---
**Plan ready for review. Awaiting approval to proceed with implementation.**