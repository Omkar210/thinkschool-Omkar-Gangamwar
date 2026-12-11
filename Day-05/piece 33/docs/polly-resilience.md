# Polly resilience on the Entra call (Day 5, piece 32)

The assignment: "If your API calls any other API, wrap the call in Polly. Retries with exponential
backoff, circuit breaker, timeout. Log every retry; never silently swallow failures."

## Which calls does this API make?

I searched the project (`HttpClient`, `AddHttpClient`, `IHttpClientFactory`, `Backchannel`,
`Authority`) before writing anything. There is **one** outbound HTTP call:

| Call | Who makes it | Wrapped now? |
|---|---|---|
| Download Entra's metadata and signing keys (`https://login.microsoftonline.com/{tenant}/v2.0/.well-known/openid-configuration`, then the `jwks_uri` it names) | The JwtBearer handler of the `Entra` scheme, on the first request carrying an Entra token, and again when it refreshes | **Yes** |
| Key Vault secrets at startup | Azure SDK | No. The Azure SDK has its own retry policy; I did not change or test it |
| Azure Monitor / OTLP telemetry export | The exporters | No. Same reason |
| SQL Server | EF Core / SqlClient (not HTTP) | No. See "Next steps" |

The Entra call matters because it sits on the **login path**: until the keys are downloaded, no Entra
token can be checked, and every request carrying one waits for it.

## What I built

`QuotesApi/Resilience/EntraMetadataHttpClient.cs` registers a named `HttpClient` (`entra-metadata`) with
`AddResilienceHandler` (package `Microsoft.Extensions.Http.Resilience`, which sits on Polly). A call goes through,
outermost first:

```
total timeout (10 s) -> retry (3, exponential + jitter) -> circuit breaker (50% / 30 s) -> attempt timeout (3 s) -> network
```

`AuthServiceExtensions` gives the bearer handler that client with one line:
`bearer.Backchannel = httpClientFactory.CreateClient("entra-metadata")`. Without it the handler builds its own
plain `HttpClient` and none of this runs (I saw that: see the first test run below).

| Setting (`Resilience:EntraMetadata:...`) | Default | Why |
|---|---|---|
| `RetryCount` | 3 | Assignment. 1 try + 3 retries = 4 requests |
| `RetryBaseDelay` | 500 ms | Waits roughly 0.5 s, 1 s, 2 s, with random jitter |
| `CircuitBreakerFailureRatio` | 0.5 | Assignment: opens at a 50% failure rate |
| `CircuitBreakerSamplingDuration` | 30 s | Assignment: measured over 30 seconds |
| `CircuitBreakerMinimumThroughput` | 4 | Polly's own default is 100, which this rarely-called endpoint would never reach. 4 = one fully failed call |
| `CircuitBreakerBreakDuration` | 30 s | My choice (the assignment doesn't say): how long calls fail instantly |
| `AttemptTimeout` | 3 s | **My addition.** Without it a server that accepts the connection and never answers uses the whole 10 s on one try, and nothing is retried |
| `TotalTimeout` | 10 s | Assignment |

All have defaults, so the section is normally absent. Values are checked at startup (`ValidateOnStart`):
a bad one stops the app instead of failing on the first Entra request. Polly itself needs `RetryCount` of at least 1.

**What is retried:** connection errors, timeouts, 408, 429 and every 5xx. **Not retried:** 400, 401, 403, 404
(a 404 will be a 404 again). I pinned both lists with tests; I had first written them in a comment from memory.

**Logging:** every retry logs a warning: `Entra metadata request failed (HTTP 503); retry 1 of 3 in 556 ms`.
Timeouts and the circuit opening, half-opening and closing are logged too. Polly's own telemetry also logs
each event, so a retry appears twice (mine has the attempt number and delay). The log names the status or
exception type, never the response body.

## Evidence

**Tests** (xUnit, the real `HttpClient` and the real pipeline; only the network at the bottom is scripted):

- 31 unit tests: retry until success; give up after 3 retries and return the failure; each status above;
  connection errors; a hanging server (attempt timeout, then retry); the total timeout cutting retries short;
  circuit opens and then fails fast without calling Entra; circuit closes again after the break; 50% opens it, 75% does
  not; old failures forgotten after the sampling window; defaults match the assignment; 8 invalid settings rejected.
- 2 integration tests, with the real app and the real Entra bearer handler (fake Entra underneath):
  Entra fails once and the request still succeeds (2 metadata requests); Entra is down and the token is rejected,
  4 requests for the first call, **0 more** for the second (the circuit is open).
- Full suite: **234 unit + 129 integration pass**; merged line coverage 99.1%; both new classes 100%.

**Red first.** I wrote the tests before the code. The integration tests failed before the wiring existed:
the bearer handler went to the real login.microsoftonline.com (31 seconds) and returned 401.

**Mutation checks** (break one thing in the real code, rerun the 22 resilience tests that existed then, restore):

| Mutation | Result |
|---|---|
| one retry too few | caught (6 tests) |
| circuit breaker removed | caught (3) |
| total timeout removed | caught |
| attempt timeout removed | caught (2) |
| retries not logged | caught (3) |
| failure ratio hard-coded 1.0 | caught |
| sampling window, minimum throughput, break duration hard-coded | each caught |
| retry everything, even 404 | caught (5) |
| circuit-open / timeout not logged | each caught |
| retry delay ignored | caught |
| **constant instead of exponential back-off** | **survived** |
| **jitter off** | **survived** |

The two survivors are real gaps. Polly's jitter makes each wait random: in a real run the first wait was 556 ms and the
second only 181 ms. No timing check can tell "exponential" from "constant" reliably, so those two are settings I
verified by reading, not by test.

**A real run with the default settings** (throwaway test, deleted afterwards): Entra's public metadata endpoint answered
200 in 256 ms. A dead address (`127.0.0.1:1`) got retries after 556 ms and 181 ms, then the circuit opened ("calls fail
immediately for 30 s"), and the next call failed in 0 ms. The first call took 8.5 s in total (connection attempts to a closed
port are slow on Windows), under the 10 s cap.

## Finding: when Entra is down, a valid user gets a 401

The integration test showed what the client sees while the keys can't be downloaded: **401 with
`WWW-Authenticate: Bearer error="invalid_token", error_description="The signature key was not found"`**. I had guessed 500.
The JwtBearer handler absorbs the download failure (the logs show the `BrokenCircuitException`) and carries on with no keys.

- The token is **not accepted**, which is the safe outcome.
- But the user is told their token is invalid when the real cause is Entra being unreachable. A single-page app may react by
  forcing a new login, which also won't work. A `503` with `Retry-After` would be more honest.
- I did **not** change this: it is the framework's behaviour, outside the assignment, and a fix needs its own decision. The
  integration test pins today's behaviour and says so; whoever fixes it updates the test.

## Concepts

- **Retry + exponential backoff + jitter:** retrying immediately hammers a struggling service. Doubling the wait gives it
  time; jitter (random variation) stops many clients that failed together from all retrying at the same instant.
- **Retry only what can succeed:** 5xx, timeouts and connection errors are transient. A 404 or 401 is the answer; retrying it
  only adds load.
- **Circuit breaker:** after enough failures, stop calling for a while and fail instantly. States: closed (normal), open
  (fail fast), half-open (one trial call). It protects the dependency from a retry storm and protects *us* from every request
  waiting 10 s on a dead service.
- **Two timeouts:** per attempt (so a hung server is retried) and total (so the whole call, retries included, has a ceiling).
- **Python comparison:** retries are `tenacity` or `urllib3.Retry`; the breaker is `pybreaker`. In .NET one pipeline holds all
  of them, configured once on the named `HttpClient`.
- **Idempotency:** retrying is only safe for calls that can be repeated. A GET for metadata is. Retrying a POST that
  creates something could create it twice.

## Interview question

**"Your service calls a payment provider that sometimes returns 503. How do you make that robust?"**
Retry with exponential backoff and jitter, only for transient failures (5xx, timeouts, connection errors) and a small count;
a per-try timeout and an overall deadline; a circuit breaker so a long outage fails fast instead of piling up
requests; log every retry and surface the final failure instead of hiding it. And ask first whether the call is
idempotent: for a payment you need an idempotency key, or a retry might charge twice.

## Playbook: if this misbehaves

1. Users get 401 on valid Entra tokens: look for `Entra metadata request failed`, `circuit opened` and `BrokenCircuitException`
   in the logs. Those mean Entra is unreachable, not that the tokens are bad.
2. The circuit stays open: it reopens for 30 s each time a trial call fails. Check whether the app can reach
   `login.microsoftonline.com` (firewall, DNS, proxy).
3. Too many or too few retries: change `Resilience:EntraMetadata:...` (environment variable
   `Resilience__EntraMetadata__RetryCount`), not the code.
4. App won't start with an options error: a setting is outside its allowed range (the message names it).
5. Adding another outbound call: copy the pattern, a named client plus its own pipeline and settings; don't share this one.

## Limits and honest gaps

- **Not deployed to Azure.** The deployed app uses placeholder Entra values, so it cannot exercise this path, and I
  did not redeploy.
- Exponential vs constant back-off and jitter are not proven by tests (above).
- When the circuit opens in the middle of a call, the log can say "retry 3 of 3 in 1638 ms" and the wait is then wasted on a call
  that fails at once with `BrokenCircuitException`. Harmless, a little misleading.
- The bearer handler keeps this client for the life of the app, so the factory cannot recycle its connections. I set the
  primary handler's `PooledConnectionLifetime` to 2 minutes so DNS changes are noticed. I did not test it.
- The 401-when-Entra-is-down behaviour is left as is (above).
- The package line was first resolved to 11.1.0 (for .NET 11); I pinned **10.11.1** to match this .NET 10 project.
  It brought Polly 8.4.2 and a few `Microsoft.Extensions.*` packages, with no new vulnerability warnings. The 3 existing warnings
  (`System.Security.Cryptography.Pkcs`, `Microsoft.Bcl.Cryptography`) are the same as before and still need a decision.

## Next steps (not done)

- Return 503 + `Retry-After` when Entra's keys can't be fetched (needs a decision).
- SQL: EF Core's `EnableRetryOnFailure` for transient database errors (the serverless Azure SQL database pauses and
  resumes). It is not HTTP, so it is outside this assignment.
