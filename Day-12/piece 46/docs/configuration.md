# Configuration (Day-04 piece 26)

## Where a setting comes from (lowest to highest priority)

1. `appsettings.json` : defaults, committed, **never secrets**
2. `appsettings.{Environment}.json` : e.g. `appsettings.Development.json`
3. Environment variables : `Jwt__SigningKey` means the key `Jwt:SigningKey` (`__` stands for `:`)

Python comparison: three dicts merged with `update()`, so the last one wins. In Development the
host also adds **user-secrets** (below), which sit between the environment file and environment
variables. A Key Vault added in `Program.cs` (piece 25) is added after those, so it wins over them.

`ConfigurationPrecedenceTests` proves the order with the real host builder: only
`appsettings.json`, then the environment file over it, then an environment variable over both,
and another environment's file being ignored. (These are characterization tests of framework
behaviour, so they passed the first time they ran; there is no red phase for them.)

## Secrets

| Where | How |
|---|---|
| Local development | `dotnet user-secrets set "Jwt:SigningKey" "<base64 of 32+ random bytes>" --project QuotesApi` (stored outside the repo, in your user profile; the project has a `UserSecretsId`) |
| Elsewhere | an environment variable (`Jwt__SigningKey`), or Key Vault (see `app-insights.md`) |
| Never | `appsettings.json` or any file in the repository |

The same applies to `DevUser:Email` / `DevUser:Password` and the Entra IDs.

## The options classes

| Class | Section | Read through | Why |
|---|---|---|---|
| `JwtOptions` | `Jwt` | `IOptions` (validators, bearer setup) and `IOptionsMonitor` (`TokenService`) | token lifetimes may change live; key, issuer and audience may not |
| `EntraOptions` | `Entra` | `IOptions` | wired once at startup |
| `QuotesOptions` | `Quotes` | `IOptionsSnapshot` (GET `/api/quotes`) | `MaxPageSize` can change without a restart |
| `DevUserOptions` | `DevUser` | `IOptions` (startup seeding) | optional, read once |

Each is bound with `AddOptions<T>().BindConfiguration("Section")` and, where a wrong value would
be a bug, checked at startup with `ValidateOnStart()` and an `IValidateOptions<T>` class.

### IOptions vs IOptionsSnapshot vs IOptionsMonitor

| | Lifetime | Sees a changed setting? |
|---|---|---|
| `IOptions<T>` | singleton | No: the value from the first read, for the life of the app |
| `IOptionsSnapshot<T>` | scoped (per request) | Yes, on the **next request** |
| `IOptionsMonitor<T>` | singleton | Yes: `CurrentValue` is always current, and `OnChange` notifies |

`IOptionsSnapshot` cannot be injected into a singleton (a scoped service in a singleton), which
is why `TokenService`, a singleton, uses `IOptionsMonitor`.

### What is deliberately not live: the signing key

`TokenService` copies issuer, audience and signing key when it is created. The code that checks
incoming tokens is wired once at startup with those same values, so if the key changed live, every
new token would be signed with a key the checker does not know and all logins would produce
unusable tokens. A test pins this (`SigningKeyChangedWhileRunning_IsIgnored...`). The `OnChange`
handler logs the old and new lifetimes, never the options object (it holds the key), and says a
restart is needed for the rest.

### What still reads configuration directly

`KeyVault:Uri`, `ApplicationInsights:ConnectionString`, `OTEL_EXPORTER_OTLP_ENDPOINT` and the
`Quotes` connection string are read with `configuration["..."]`. They decide **which services get
registered** (Key Vault, Azure Monitor, the OTLP exporter) while the container is still being built,
before the options system exists, so typed options cannot serve them. That is a limit of the
pattern, not an oversight.

A bad value on a **reloaded** setting is not caught at startup. (Checked with a throwaway experiment: a real `appsettings.json` edited to `MaxPageSize: 0` while the host ran did not crash the process; the next per-request read threw `OptionsValidationException`.) `IOptionsSnapshot` runs the
validator again when it rebuilds the options, so a bad `Quotes:MaxPageSize` makes the requests that
read it fail with the validator's message (a 500), until the value is fixed.

## C# 14 features used

- **`field` keyword** (`DevUserOptions.Email`): inside a property accessor, `field` is the hidden
  backing variable, so the setter can trim the value without declaring a separate private field.
- **Extension block** (`ConfigurationExtensions`): `extension(IConfiguration configuration) { ... }`
  adds `HasValue(key)` and `FirstValue(keys)` to `IConfiguration`, replacing repeated
  `string.IsNullOrWhiteSpace(configuration[...])` checks.
  (`FirstValue` also skips an *empty* first setting and uses the next one, where the old
  `a ?? b` kept the empty string.)
- Not used: null-conditional assignment (`a?.b = c`), because nothing in this code needed it, and
  I did not want to add code just to show a feature.

## Try it: change a setting while the app runs

The integration tests do this with an in-memory source (`ReloadableConfiguration`); the tests
change `Quotes:MaxPageSize` and `Jwt:AccessTokenMinutes` and the next request already uses them.

## Mutation checks (each change made, tests run, change reverted)

| # | Change | Result |
|---|---|---|
| M1 | endpoint ignores `QuotesOptions` (fixed 100) | 2 reload tests fail |
| M2 | `IOptionsSnapshot` replaced by `IOptions` | live-reload test fails |
| M3 | signing key follows live changes | key test fails |
| M4 | `OnChange` never subscribed | log test fails |
| M5 | access lifetime frozen at 15 | unit and integration test fail |
| M6 | validator upper bound off by one | boundary test fails |
| M7 | dev-user email not trimmed | 3 cases fail |
| M8 | `DevUserOptions` not registered | 2 seeding tests fail |
| M9 | `HasValue` accepts blank text | blank case fails |
| M10 | error message shows a fixed 100 | message test fails |

(A first M5 attempt referenced a field that did not exist, so it did not compile and proved
nothing; it was redone with a valid change.)
