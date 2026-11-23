# M0-01 modular monolith and health evidence

This note records source-backed evidence for Jira M0-01 / BZSTD-10. It does not mark the Jira issue Done, freeze API v2.4, or accept M0.

Authoritative planning line: BuildZync 9 Milestones Final v1.0, task M0-01, "Create ASP.NET Core modular-monolith solution, solution/projects, feature module registration and health endpoint." Shared Backend Architecture v1.0 and Shared API v2.4 remain design references. Database/ER v3.2 proposes 98 tables; this backend maps 97 and leaves `company_ai_doc_chunks` blocked.

## What the checkout contains

- `BuildZync.sln` contains `BuildZync.Api`, `BuildZync.Application`, `BuildZync.Contracts`, `BuildZync.Domain`, and `BuildZync.Infrastructure`. Projects target `net10.0`. `global.json` pins SDK `10.0.401`.
- Dependency direction is enforced by `M0FoundationTests.Dependency_direction_has_one_dbcontext`: Domain does not reference Application, Infrastructure, Api, Contracts, or EF Core. Application does not reference Infrastructure or Api. Infrastructure does not reference Api. Contracts do not reference Domain or EF Core. There is one `BuildZyncDbContext`.
- `Program.cs` calls `AddBuildZyncApplication`, `AddBuildZyncPersistence`, and `AddDev2ActiveAndAdminSkeletons`. A second application registration throws. A second persistence registration throws.
- `Program_registers_one_health_route_and_does_not_migrate_at_startup` inspects `Program.cs` and `BuildZync.sln`. It checks one `MapBuildZyncHealth(` call, no call to `MapBuildZyncHealthEndpoints`, and no `Database.Migrate` text. That source check does not prove migrations were applied to a database.
- `Development_and_production_hosts_keep_one_health_route_and_dev2_skeletons` boots the in-memory host. Development returns healthy `GET /health`, unavailable `GET /health/db`, and OpenAPI. Production returns healthy `GET /health` and does not expose `/health/db` or OpenAPI. The host uses `127.0.0.1:9` and does not open PostgreSQL.
- Dev2 Active and Admin skeleton route groups remain mapped. `/modules` returns design metadata. Other skeleton routes return HTTP 501. They do not use `RequireAuthorization`. That is not a production authorization boundary.
- Committed `appsettings.json` and `appsettings.Development.json` do not contain connection strings. Tests use `127.0.0.1:9` only.

## What this evidence does not accept

- PostgreSQL was not contacted for this M0-01 check.
- Active and Admin routes are not approved production APIs.
- B13 / pgvector and M0-17 remain open.
- Overall M0 is not accepted.
