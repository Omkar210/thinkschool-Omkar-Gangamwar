# Driving the Day 3 auth code to 80%+ coverage (Day-04/piece 22)

The goal is not the number: every uncovered line or branch in the auth code gets either a
**test that would catch a real regression**, or it gets **deleted because it's dead**.

**What counts as auth code:** `Auth/*`, `Extensions/AuthServiceExtensions.cs`,
`Extensions/AuthEndpointRouteBuilderExtensions.cs`, `Contracts/AuthContracts.cs`. Measured with
the same tools as piece 21:

```powershell
dotnet test QuotesApi.slnx --collect:"XPlat Code Coverage" --settings coverage.runsettings
dotnet reportgenerator "-reports:**/TestResults/*/coverage.cobertura.xml" "-targetdir:coverage-auth" "-reporttypes:TextSummary" "-filefilters:+**/Auth/*;+**/Extensions/Auth*;+**/Contracts/AuthContracts.cs"
```

## Before and after

| | Before | After |
|---|---|---|
| Auth line coverage | 96.4% (384 / 398) | **100%** (402 / 402) |
| Auth branch coverage | 92.7% (77 / 83) | **100%** (77 / 77) |
| Whole API, lines | 97.4% | 98.6% |
| Whole API, branches | 93.9% | 97.4% |
| Tests | 259 | **268** (164 unit + 104 integration) |

The auth code was already above 80% because Day 3 was built test-first. The work was in the 14
lines and 6 branches that were left.

## Every gap, and what was done

| Gap | Analysis | Decision |
|---|---|---|
| `AuthService.RefreshAsync`: `if (user is null) return null;` | Refresh loaded the token, then the user, in **two queries**. A user's tokens are deleted with the user (cascade FK), so a token without a user exists only if the user is deleted in the instant between the two queries. No endpoint deletes users. **Unreachable, and impossible to test honestly.** | **Deleted by fixing the design:** one query joins token and user, so it returns both or neither. That's also one database round trip fewer. The "hard to test" branch came from the two-query coupling. |
| `AuthService.RefreshAsync`: `catch (DbUpdateConcurrencyException)` | The same refresh token arriving **twice at once** (two tabs, a retry). Both read it as active; without protection both rotate it, and **one token becomes two valid sessions.** | **Tested:** `RefreshConcurrencyTests` (below). |
| `ResourceOwnerAuthorizationHandler`: `callerId ?? "(no user id)"`, `OwnerId ?? "(no owner)"` | Only changes the placeholder text in a log line; the logging framework already writes null as `(null)`. A test could only assert log text. | **Deleted** (simpler code; the log says `(null)` instead). |
| `POST /api/auth/logout` with no `refresh_token` → 400 | A real API contract no test checked. | **Tested:** `RefreshTokenTests.Logout_WithoutRefreshToken_…` (missing and blank) checks the 400 ProblemDetails naming `refresh_token`. |
| `SeedDevelopmentUserAsync` (whole body) | Creates a login from `DevUser:*` settings at startup. Real risks: it **runs in Production**, it creates a **password-less account**, or the **second start crashes** on the unique email index. | **Tested:** `DevUserSeedingTests` (6 cases). |

### The concurrency test

`PauseFirstMatchingCommandInterceptor` freezes the first SQL command containing
`UPDATE [RefreshTokens]`. That makes the race happen in exactly the same order every time:

1. Log in → refresh token R1.
2. Request **A** refreshes R1. It reads R1 (active) and is frozen just before writing.
3. Request **B** refreshes R1. It reads R1 (still active, because A hasn't written), rotates it,
   and commits → **200**.
4. A is released. Its `UPDATE … WHERE RevokedAtUtc IS NULL` matches no row, so EF throws
   `DbUpdateConcurrencyException`, and `RefreshAsync` returns **401**. The log says "was used by a
   concurrent request".
5. A's write was rolled back: there are exactly **2** refresh tokens (login + B's).
6. **A race is not theft:** B's new token still refreshes (200), so the family wasn't revoked.

## Proof the tests catch real regressions (mutation checks)

Each change was made to the production code, run against the new tests, then reverted (file
hashes checked).

| Deliberate bug | Caught by |
|---|---|
| `RevokedAtUtc` is no longer a concurrency token | `RefreshConcurrencyTests`: both requests succeed, so one token gives two sessions |
| The `DbUpdateConcurrencyException` catch is removed | `RefreshConcurrencyTests`: request A gets a 500 |
| Seeding no longer checks for Development | `Production_WithDevUserSettings_CreatesNoAccount` |
| Seeding no longer checks whether the user exists | `SecondStartOnTheSameDatabase_DoesNotCrashOrDuplicateTheUser` |
| Seeding accepts an empty password | `Development_WithIncompleteDevUserSettings_CreatesNoAccount(password: "")` |
| Logout no longer requires a token | both `Logout_WithoutRefreshToken_…` cases |

## CI now enforces it

`.github/workflows/ci.yml`:
- `PROJECT_DIR` moves to `Day-04/piece 22`.
- A **second gate** filters the same merged coverage to the auth files and **fails the job if the
  auth code is below 80%** (`MIN_AUTH_LINE_COVERAGE`).
- Both summaries appear on the run page.
- The overall 70% gate stays. A well-tested remainder of the API can no longer hide untested auth
  changes inside the overall number.

## What's still uncovered in the whole API (not auth)

The 15 remaining uncovered lines (1138 of 1153 covered) are all outside the auth code:
- **8 in `CollectionRepository`:** `DeleteAsync`, which no endpoint uses, and the
  untracked-entity branch of `UpdateAsync`
- **2 in `CollectionItem`:** EF's private constructor
- **3 + 1** single lines in the collection and quote endpoints
- **1** in `ExceptionHandlingMiddleware`

Deciding between deleting the unused repository method and adding a "delete collection"
endpoint belongs in its own change.
