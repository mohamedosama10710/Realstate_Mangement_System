# PRD: Map-Based Real Estate Search Platform

## 1. Overview
Sale and rent property search for Saudi Arabia, launching in Riyadh.
Differentiator: search on the map and by proximity to schools, mosques, and metro.
Goals: a deployable product, a portfolio project with measured performance and
solid security, built by a developer who is learning parts of the stack.

**Multi-city from day one:** Riyadh is launch data only. Never hardcode a city.

## 2. Roles
| Role | Can | Scope |
|---|---|---|
| Visitor | Search, view listings | Public, read-only |
| Seeker | Save searches, book viewings, chat | Own data |
| Broker | Create and edit listings, reply to seekers | Own listings and chats |
| OfficeManager | Manage office brokers and listings | Own office |
| Admin | Review listings, verify offices, handle reports | All, audit logged |

## 3. Scope by phase
- **Phase 1 (MVP):** accounts, listing create and review, filter and map search,
  SQL to Elasticsearch sync, tests, CI, deployment.
- **Phase 2:** chat, viewing requests, saved searches and alerts, caching, analytics.
- **Phase 3:** natural-language search, listing assistant, agent, test-mode subscriptions.
- **Out of scope:** mobile app, real payments, rental contracts, real government
  integrations, scraping other platforms.

Phase 1 ships in two steps:
- **1a:** email auth, listing create and review, filter search, Outbox sync, CI, first deployment.
- **1b:** photos, Google login, map and area drawing, proximity search.

Build only the current step. Current step: **1a**.

## 4. User stories
| ID | Story | Acceptance criteria | Phase |
|---|---|---|---|
| US-01 | Register and sign in (email or Google) | Refresh token rotation; temporary lockout after failed attempts | 1 |
| US-02 | Broker adds a listing with photos and location | Price and area > 0; location inside a supported city; district auto-detected | 1 |
| US-03 | Admin approves or rejects a listing | Rejection requires a reason; decision is audit logged | 1 |
| US-04 | Filter by purpose, type, price, area, bedrooms, district | Facet counts, stable sorting, cursor pagination | 1 |
| US-05 | Draw an area on the map | Only listings inside it; marker clustering | 1 |
| US-06 | Search near a school, mosque, or metro | User picks distance; each result shows distance | 1 |
| US-07 | Chat with the broker about a listing | Persisted; visible to participants only; recovers after reconnect | 2 |
| US-08 | Request a viewing | A slot cannot be booked twice | 2 |
| US-09 | Save a search and get alerts | One alert per matching listing | 2 |
| US-10 | Broker sees listing performance | Views and requests per listing | 2 |
| US-11 | Search in plain Arabic | Extracted filters shown and editable; normal search works if AI fails | 3 |
| US-12 | Generate a listing description | Draft the broker reviews before saving | 3 |
| US-13 | Office subscribes to a plan | Activated only after server-side payment verification | 3 |
| US-14 | Broker features a listing | Uses a plan credit; expires automatically | 3 |

## 5. Workflows and rules
- Listing: `Draft -> PendingReview -> Published | Rejected (with reason)`.
- `Published -> Sold | Rented | Expired | Archived`; these leave the search index.
- Rentals have a price period (yearly or monthly); search compares like with like.
- Each listing stores an ad license number and expiry (synthetic in this project);
  expired listings are removed automatically.
- Only published listings are searchable.
- Changing price, location, or photos of a published listing returns it to review.
- Publishing writes the listing and an Outbox message in one transaction;
  a background service indexes it with retries and idempotency.
- Every change, including removal, goes through the Outbox. A listing version number
  (ES external version) stops older events overwriting newer data.
- A reindex command rebuilds the index from SQL and switches the alias.
- Elasticsearch down: messages stay in the Outbox. Redis down: query Elasticsearch.
- AI down: filter and map search keep working.

## 6. Architecture and stack
Modular Monolith with Clean Architecture. SQL Server is the source of truth.
Modules: Identity, Listings, Search, Messaging, Bookings, Admin.

| Area | Technology | Phase |
|---|---|---|
| Frontend | Next.js, TypeScript, Tailwind, ArcGIS Maps SDK | 1 |
| Backend | ASP.NET Core (.NET 10), EF Core, FluentValidation | 1 |
| Auth | ASP.NET Core Identity, JWT, Google login | 1 |
| Data | SQL Server (spatial), Elasticsearch, Kibana | 1 |
| Files | SeaweedFS locally; Cloudflare R2 or Azure Blob in production | 1 |
| Testing | xUnit, Testcontainers, Playwright, k6 | 1-2 |
| DevOps | Docker Compose, GitHub Actions | 1 |
| Cache, events, realtime | Redis, MongoDB, SignalR | 2 |
| Observability | Serilog, OpenTelemetry | 2 |
| Messaging, AI | RabbitMQ (only if needed), Microsoft Agent Framework | 3 |

## 7. Data
**SQL Server:** Users, Offices, Cities, Districts (CityId, boundary), Places,
Listings (CityId), ListingImages, ViewingRequests, SavedSearches, Conversations,
Messages, OutboxMessages, AuditLogs.

**Elasticsearch** (published listings only, behind an alias):
`title`, `description` (Arabic analyzer + English subfield); `purpose`,
`propertyType`, `cityId`, `districtId` (keyword); `price`, `area` (scaled_float);
`bedrooms` (integer); `location` (geo_point); `publishedAt` (date);
`rentPeriod` (keyword); `nearestSchoolM`, `nearestMosqueM`, `nearestMetroM` (integer).
Nearest distances are straight-line, computed at indexing time from `Places`
(reindex when Places change). Searching near one chosen place uses `geo_distance`.
Drawn areas and district boundaries use `geo_shape` queries on `location`.
GeoJSON order is longitude, latitude.

**MongoDB (phase 2+):** ListingViews, SearchEvents, AiLogs.

## 8. API
Base path `/api/v1`. Errors use Problem Details. Cursor pagination via `search_after`
with a unique tie-breaker sort field.
Next.js and the API share one site; the browser never stores tokens in localStorage.

| Endpoint | Purpose | Phase |
|---|---|---|
| POST `/auth/register`, `/auth/login`, `/auth/refresh` | Authentication | 1 |
| POST `/listings`; PUT `/listings/{id}` | Create, update | 1 |
| POST `/listings/{id}/submit`, `/listings/{id}/review` | Submit, approve or reject | 1 |
| POST `/uploads/presign` | Upload URL | 1 |
| POST `/search` | Filters, area, proximity | 1 |
| POST `/search/map` | Bounding box and zoom; `geotile_grid` clusters or points | 1 |
| GET `/listings/{id}` | Details | 1 |
| POST `/conversations`, `/viewings` | Chat, viewing request | 2 |

## 9. Screens (Arabic RTL first)
Search with map and list (tabs on mobile), listing details, add listing wizard,
admin review queue, office dashboard, chat (phase 2).

## 10. Security
- Server-side authorization and ownership checks on every resource (IDOR).
- Tokens in HttpOnly Secure cookies with CSRF protection; short access tokens.
- Validate all input on the server.
- Rate limit login, search, chat, and broker phone reveal.
- Uploads via presigned URL to a temporary location; verify real file type and
  size, re-encode images, strip EXIF before publishing.
- Office documents in private storage with short-lived links.
- No secrets in code or Git. Audit log all admin actions.
- Collect minimal personal data; review Saudi data protection law before real launch.

## 11. Performance targets (verify with k6)
| Metric | Target |
|---|---|
| Test data | 500k listings (synthetic) |
| Load | 100 search requests/second |
| Search p95 | < 300 ms |
| Map search p95 | < 500 ms |
| Edit visible in search | < 10 s |
| Chat delivery (phase 2) | < 1 s |

## 12. AI (phase 3)
- The model never touches the database. It returns structured filters that code
  validates and executes.
- Tools: SearchProperties, CompareProperties, BookViewing (user's own
  permissions, explicit confirmation).
- Moderation assistant only flags; the admin decides.
- Treat listing text as untrusted input (prompt injection). Limit requests and tokens.
- Evaluate on 100 Arabic queries (MSA, Saudi, Egyptian).

## 13. Business model and payments (phase 3, test mode only)
| Plan | Monthly (SAR, placeholder) | Active listings | Brokers | Featured credits |
|---|---|---|---|---|
| Free | 0 | 3 | 1 | 0 |
| Basic | 199 | 30 | 3 | 3 |
| Pro | 499 | 150 | 15 | 20 |

- Gateway: **Moyasar** (sandbox keys only), behind `IPaymentProvider`.
- Card data goes to Moyasar directly; store only tokens and payment IDs.
- Verify every payment server-side (amount, currency, status).
- Webhooks: verify authenticity, handle duplicates and out-of-order delivery.
- Renewals: background job charges the saved token; retry, then downgrade to Free.
- Enforce plan limits in a transaction so concurrent requests cannot exceed them.
- On downgrade, keep existing listings but block new ones until under the limit.
- Featured listings are labeled and boosted without overriding search filters.
- Data: Plans, Subscriptions, Payments, WebhookEvents.
- Endpoints: GET `/plans`, POST `/subscriptions`, POST `/webhooks/moyasar`,
  POST `/listings/{id}/feature`.

## 14. Definition of done
- Health checks, structured error logs, and a tested database backup restore.
- Acceptance criteria met; unit and integration tests pass in CI.
- Permissions and validation tested, including another user's resources.
- Developer can explain the design decisions.
- Phase 1 is done when US-01 to US-06 work on a deployed environment.
- Performance results record the hardware and data size used.

## 15. Data and open questions
- Use synthetic listings; OpenStreetMap places with attribution.
- Open: product name, hosting, monthly budget.
- Early check: coverage of district boundaries and places data; map SDK free limits.
- Real launch needs legal review: REGA advertising rules (license per ad, platform
  verification duties, possible in-Kingdom hosting), brokerage license, data protection.
- Assumption: visitors can search without signing in.