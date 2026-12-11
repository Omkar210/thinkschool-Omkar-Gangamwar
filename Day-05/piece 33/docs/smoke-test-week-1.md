# Smoke test of the deployed API, end of week 1 (Day 5, piece 33)

Goal: hit every endpoint on the deployed Azure URL, confirm it works end to end, and note what feels fragile.
This piece changes no application code: it is the smoke test and its findings.

## What was deployed

The Azure Container App (`ca-api-zefkplxjinpfo`, revision `0000002`) running the image from piece 30
(`/health` reports version `0.1.0`), with the Application Insights connection string added in piece 31.
**Not deployed:** the Polly resilience from piece 32. I did not redeploy (a deploy needs your go-ahead), so this
smoke test covers what is live, not what is on `main`.

## How it was done

The app was shut down (0 replicas, revisions deactivated) to save money, so:

1. Reactivated revision `0000002`.
2. The database had **no users**: the dev user is seeded only in Development and there is no sign-up endpoint. With the
   owner's approval I added a temporary SQL firewall rule for this machine, inserted one throwaway user (random
   password, bcrypt hash, kept only in a scratch file), and ran the test.
3. A script called every endpoint with success and failure cases (29 checks, below).
4. Cleanup: deleted the test collection, quote, refresh tokens and user (all tables counted 0 again), removed the firewall
   rule (only the original `AllowAzureServices` remains), deactivated the revision (the URL answers 404), deleted the scratch
   credentials.

## Result: 13 of 13 endpoints work; 26 of 29 checks matched my expectation

| # | Check | Expected | Got | ms |
|---|---|---|---|---|
| 1 | `GET /health` | 200 | 200 | 134 |
| 2 | `GET /api/quotes?page=1&size=5`, anonymous | 200 | 200 | 852 |
| 3 | `GET /api/quotes/999999` | 404 | 404 | 204 |
| 4 | `POST /api/auth/login`, wrong password | 401 | 401 | 1401 |
| 5 | `POST /api/auth/login`, missing fields | 400 | 400 | 68 |
| 6 | `POST /api/auth/login`, correct | 200 | 200 | 1824 |
| 7 | `POST /api/quotes`, no token | 401 | 401 | 47 |
| 8 | `POST /api/quotes`, empty author | 400 | 400 | 102 |
| 9 | `POST /api/quotes`, valid | 201 | 201 | 90 |
| 10 | `GET /api/quotes/{id}` | 200 | 200 | 61 |
| 11 | `GET /api/quotes` after create (totalCount 1) | 200 | 200 | 55 |
| 12 | `POST /api/collections`, no token | 401 | 401 | 34 |
| 13 | `POST /api/collections`, empty name | 400 | 400 | 44 |
| 14 | `POST /api/collections`, valid | 201 | 201 | 89 |
| 15 | `GET /api/collections/{id}`, with token | 200 | 200 | 267 |
| 16 | `GET /api/collections/{id}`, **no token** | 401 | **200** | 38 |
| 17 | `POST /api/collections/{id}/items`, unknown quote | 404 | 404 | 70 |
| 18 | `POST /api/collections/{id}/items`, valid | 201 | **200** | 91 |
| 19 | `POST /api/collections/{id}/items`, duplicate | 409 | **400** | 58 |
| 20 | `GET /api/collections/{id}/quotes` (the N+1 fix; 1 quote) | 200 | 200 | 92 |
| 21 | `DELETE /api/collections/{id}/items/{quoteId}` | 204 | 204 | 75 |
| 22 | `DELETE /api/quotes/{id}`, no token | 401 | 401 | 34 |
| 23 | `DELETE /api/quotes/{id}` | 204 | 204 | 70 |
| 24 | `DELETE /api/quotes/{id}` again | 404 | 404 | 57 |
| 25 | `POST /api/auth/refresh`, valid | 200 | 200 | 118 |
| 26 | `POST /api/auth/refresh`, reusing the **old** token | 401 | 401 | 1344 |
| 27 | `POST /api/auth/refresh`, garbage | 401 | 401 | 53 |
| 28 | `POST /api/auth/logout` | 204 | 204 | 75 |
| 29 | `POST /api/auth/refresh` after logout | 401 | 401 | 39 |

The three bold rows are **my expectations being wrong, not bugs**. Row 16 is a documented decision
(`docs/lockdown.md`: collection reads are public). Rows 18 and 19 are how the code is written (the domain returns the updated
collection with 200, and a duplicate is a domain rule error, 400). They are listed again below as inconsistencies.

Things that confirm the security design works live: no token gives 401 on every write; a refresh token used twice is refused
(rotation with reuse detection); a refresh token stops working after logout.

**Telemetry check:** half an hour later Application Insights held requests from the container app (login, quotes,
collections, health) and 44 SQL dependency calls. Counts were partial again (for example 1 of the 3 quote-by-id calls), the
burst-sampling finding from piece 31.

## What feels fragile

1. **The deployed version is not the code on `main`, and I could not tell from the app.** `/health` says `0.1.0` for every
   build since piece 28 because nobody bumps the version. A smoke test of "the deployed API" can silently test an old build.
   Fix: put the git commit in the image tag or the health response.
2. **There is no way to create a user in Azure.** I had to open the database firewall and insert a row by hand.
   Real users need a sign-up or admin path; today a fresh deployment cannot be logged into.
3. **Entra sign-in is untested in Azure.** The deployed settings are placeholders, so only our own tokens were tested.
4. **Collection reads are public** and return `ownerId`. Ids are sequential integers, so anyone can walk
   `/api/collections/1`, `/2`, ... It is a documented decision, but a deliberate one to revisit before real data.
5. **Inconsistent status codes** between similar endpoints: creating a collection gives 201, adding an item gives 200;
   a duplicate item gives 400 where 409 is the usual choice; `GET`/`DELETE` of a missing quote answers 404 without the
   problem-details body used elsewhere (noted in earlier pieces).
6. **Slow login and refresh-reuse.** Login took 1.4 to 1.8 s, including the wrong-password case, which is bcrypt on a small
   container CPU. The refused reuse of an old refresh token also took 1.3 s; I have not found out why.
7. **`DELETE /api/quotes/{id}` is a soft delete** (the row stays, marked `IsDeleted`): I found it because the table still had
   a row after the test. Fine, but the API name hides it and the table grows forever.
8. **Cold start and the paused database were not measured** this time (the app answered `/health` on the first try after
   reactivation, the first anonymous list took 852 ms).
9. **Counts in Application Insights are undercounts** under bursts (sampling), so do not use them for traffic volume.
10. **Known from before, still true:** the app connects to SQL as the admin login; the SQL firewall admits any Azure service;
    ingress is public; the container registry bills while everything else is shut down; no SQL retry is configured.

## Limits of this test

- 29 checks, one run, from one laptop. No load, no concurrency, no negative testing beyond the cases above.
- Only the success paths of our own token scheme; no Entra token, no 403 (wrong scope or other user's collection) was
  exercised on the live app (those are covered by the automated tests, not by this smoke test).
- No application code changed, so I did not rerun the 234 unit + 129 integration tests locally for this piece; CI runs them on this branch.
