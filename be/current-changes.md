# Current Git Changes

**Snapshot:** 2026-12-19  
**Scope:** Summary of tracked modifications and untracked additions currently in the worktree. Bug IDs identify the intended fixes represented by the diff; this is not a commit, deployment, or claim that database-backed acceptance checks have passed.

## Overview

The current worktree contains backend changes mapped to 48 reported issues across Audit, Fleet, Notifications, Reviews, Search, Support, and Users, along with shared host and domain infrastructure. The issue inventories are in [`bug-report/`](./bug-report/), and the implementation sequencing and remaining verification are in [`fix-plan.md`](./fix-plan.md).

## Cross-cutting infrastructure

- **Host:** Configures forwarded-header handling, development CORS origins for credentialed SignalR requests, and Wolverine event routing/processing.
- **Authentication infrastructure:** Aligns Redis token-revocation timestamp handling with user-token validation.
- **Availability:** Adds a batch query for vehicle availability over a requested time range, used by search.
- **Shared geography:** Hardens `GeoPoint` bounding-box calculations for geographic edge cases.

## Audit

Changes for `AUD-01`–`AUD-06`:

- Masks sensitive string values without corrupting numeric JSON values, and serializes plain strings as valid JSON.
- Resolves audit IP addresses from the forwarded-header middleware's validated connection address and validates audit field lengths.
- Adds validation and pagination to audit queries, maps domain entries to `AuditLogEntryDto`, and returns structured not-found responses.
- Adds audit execution wrappers to sensitive User, Booking, Handover, Support, and Fleet operations.
- Removes the unused `IAuditedAction`/`AuditedAction` contract and recorder overload.

## Fleet

Changes for `FLT-01`–`FLT-07`:

- Repairs vehicle state transitions and public detail access so unpublished/private vehicles are not exposed.
- Restores optimistic concurrency handling and prevents edits to vehicles in states requiring review; synchronizes primary-image information with Search and improves image-storage failure handling.
- Invalidates vehicle summary cache after owner actions; adds the pending-approval queue and draft deletion endpoint.
- Adds normalized brand/model uniqueness, internal foreign keys, client-generated ID configuration, and unique-constraint conflict handling.
- Validates plate length and moderation reasons, checks owner role/status on vehicle creation, batches catalog reads when refreshing Search documents, and corrects model-update errors.
- Adds audit coverage for owner vehicle operations.
- Expands `GET /fleet/vehicles/pending` with server-side search across plate, make, model, and address, plus `sortBy` (`plate`, `vehicle`, or `address`) and `sortDirection` (`asc` or `desc`) while preserving pagination. Pending summaries now include every uploaded image URL in `imageUrls` for the admin review gallery; the endpoint remains restricted to admins.

## Notifications

Changes for `NTF-01`–`NTF-07`:

- Adds a paginated, caller-scoped in-app inbox with unread count and mark-read operations.
- Dispatches in-app notifications independently of external delivery failures and includes the missing booking-cancellation recipient.
- Adds consumers for `TicketOpened`, `BookingCompleted`, and `HandoverConfirmed`.
- Preserves useful delivery errors, handles SMS timeouts, limits stored error text, adds notification subjects, and makes unconfigured SMTP/Push behavior explicit.
- Adds persistence for read state and subject; updates [`notifications.http`](./src/Modules/Notifications/notifications.http).
- Configures development CORS origins for credentialed SignalR negotiation.

## Reviews

Changes for `REV-01`–`REV-06`:

- Makes booking-completion handling discoverable and corrects rating aggregation by tracking the integer rating sum.
- Validates review and moderation text lengths; maps duplicate-review and concurrency failures to conflict responses.
- Corrects authorization status and adds the review-by-ID endpoint used by the create response's `Location`.
- Records the published state accurately in restore audits.
- Temporarily accepts the moderation reason in either the JSON body or legacy query string; mismatched values are rejected. The updated [`reviews.http`](./src/Modules/Reviews/reviews.http) shows both forms.

## Search

Changes for `SRC-01`–`SRC-05`:

- Adds primary-image data to search projections and resolves image URLs; supports date-range availability filtering through the batch Availability API.
- Moves filtering, counting, paging, and geographic distance work into PostgreSQL/PostGIS, with supporting spatial, trigram, and partial indexes.
- Validates and normalizes transmission filters and cache keys.
- Improves event ordering/idempotency and event routing, and removes the process-local projection lock in favor of database upsert behavior.
- Excludes documents without locations, removes redundant handler registration and duplicate project references, and handles geographic boundary cases.

## Support

Changes for `SUP-01`–`SUP-07`:

- Validates ticket operations before deposit side effects and allows cases without an active deposit to proceed without freeze/settle calls.
- Restores ticket concurrency handling; adds an admin queue and lists tickets for both reporter and counterparty.
- Adds input length and attachment ownership checks, a private evidence-upload endpoint, and auditing for ticket creation.
- Adds `TicketOpened` notification handling, corrects the review-state audit value, and avoids auto-loading message histories in paged lists.

## Users

Changes for `USR-01`–`USR-10`:

- Validates user-owned KYC storage keys, supports private document uploads and resubmission, and persists document/license numbers.
- Adds email/phone/password validation; hardens ban, refresh-token, logout, and OAuth flows, including token reuse checks and safer redirect/provider validation.
- Avoids unnecessary auto-includes during token validation and returns appropriate authorization errors.
- Pushes user and pending-verification filtering/pagination into SQL; allows authorized admin profile access.
- Configures generated IDs, token foreign keys and indexes, and conflict handling/transactional registration behavior.
- Removes the unused banned-user cleanup service. Owner Onboarding endpoints are explicitly deferred in the plan.
- Updates the pending-verification response path in [`user.http`](./src/Modules/Users/user.http).

## Bookings, Handover, and shared event contracts

- Adds audit wrappers for booking approval/rejection/cancellation and handover creation, updates, and confirmation.
- Extends the `VehiclePublished` event contract with primary-image data and adds the Handover contract reference required by notification handling.

## EF Core migrations

One migration was generated for each changed persistence context:

- [Fleet](./src/Modules/Fleet/CarRental.Modules.Fleet/Data/Migrations/20261219071942_BugReportFixes.cs): normalized-name columns/indexes, internal foreign keys, and preflight checks for duplicate names/orphan references.
- [Notifications](./src/Modules/Notifications/CarRental.Modules.Notifications/Data/Migrations/20261219070553_BugReportFixes.cs): read state, read timestamp, subject, and inbox index.
- [Reviews](./src/Modules/Reviews/CarRental.Modules.Reviews/Data/Migrations/20261219070600_BugReportFixes.cs): rating sum with a backfill from published reviews.
- [Search](./src/Modules/Search/CarRental.Modules.Search/Data/Migrations/20261219071854_BugReportFixes.cs): geography and primary-image columns, spatial/trigram/partial indexes, and `pg_trgm` extension setup.
- [Support](./src/Modules/Support/CarRental.Modules.Support/Data/Migrations/20261219070614_BugReportFixes.cs): counterparty column and index.
- [Users](./src/Modules/Users/CarRental.Modules.Users/Data/Migrations/20261219070621_BugReportFixes.cs): identity document number, refresh-token index, token foreign keys, and orphan-reference preflight.

The Fleet and Support empty test migrations remain in history. The new migrations have not been applied to a database.

## Tests, examples, and other worktree files

- Updates module-test expectations for vehicle editability, notification delivery errors, review authorization, and removal of the unused audit action type.
- Adds or refreshes module `.http` examples for Notifications, Reviews, Support, and Users.
- Adds seven bug-report documents and this implementation plan.
- `admin-portal/package-lock.json` contains lockfile metadata normalization (peer markers and optional platform metadata); package versions are unchanged.

## Verification status

- Release solution build: passed with zero warnings and errors.
- BuildingBlocks tests: **97 passed**.
- Architecture tests: **11 passed**.
- Module tests: **362 passed**.
- All six EF model snapshots report no pending model changes; idempotent migration SQL was generated and reviewed.
- Migrations were not applied. Integration tests remain unverified in this run; an earlier attempt was blocked by Docker connectivity.

## Changes merged after this snapshot

The snapshot above is dated 2026-12-19. These later changes are also present in `origin/main` and are not part of the original 2026-12-19 verification counts:

- **2026-12-21 — Offline notifications (`5c61a61`):** track active SignalR connections per user; only mark an in-app delivery as sent when a live connection accepts it. Offline notifications remain persisted and can be loaded from the inbox when the user returns. Notification delivery/module tests were updated.
- **2026-12-21 — Development seed data (`321a963`, merged by `a76e599`):** repair development seed data and add seeder tests.
- **2026-12-21 — Azure PostgreSQL (`6412a92`):** allow-list the `pg_trgm` extension used by Search indexes in infrastructure configuration and database initialization.

The latest `origin/main` commit is the infrastructure change `6412a92`; this note does not claim that migrations or deployment have run in the target environment.
