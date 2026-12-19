# Container image from `dotnet publish` (Day 5, piece 28)

No Dockerfile. The .NET SDK builds the image itself.

```powershell
dotnet publish QuotesApi --os linux --arch x64 /t:PublishContainer
docker run -p 8080:8080 <environment variables, see below> quotes-api:0.1.0
curl http://localhost:8080/health
```

(In Git Bash write `MSYS_NO_PATHCONV=1 dotnet publish ...`: Bash rewrites `/t:...` as a file path.)

## Settings in `QuotesApi.csproj`

| Property | Value | Why |
|---|---|---|
| `Version` | `0.1.0` | one number: the image tag and what `GET /health` reports |
| `ContainerRepository` | `quotes-api` | image name. The assignment says `ContainerImageName`; SDK 10 marks that obsolete (warning CONTAINER003) and renamed it |
| `ContainerImageTag` | `$(Version)` | tag follows the version, so they cannot drift apart |
| `ContainerBaseImage` | `mcr.microsoft.com/dotnet/aspnet:10.0-alpine-extra` | **not** the `10.0-alpine` of the assignment, see the next section |

## What went wrong with the suggested base image (found by running it)

With `aspnet:10.0-alpine` the image builds and starts, then **exits at startup**:

```text
System.NotSupportedException: Globalization Invariant Mode is not supported.
   at Microsoft.EntityFrameworkCore.Storage.RelationalConnection.OpenInternalAsync(...)
   at ...ApplyMigrationsAsync(...)
```

Plain Alpine has no ICU (the Unicode/culture library), so .NET runs in "globalization invariant"
mode there (`DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true` is set in the image). The SQL Server
driver (`Microsoft.Data.SqlClient`) does not support that mode. The `-extra` Alpine variant
includes ICU and tzdata. Result, same machine, same command: `10.0-alpine` crashes, `10.0-alpine-extra` runs.
Nothing in `dotnet publish` warns about this; only running the image shows it.

The image is **274 MB** as shown by `docker images` (uncompressed size on disk; the registry copy is smaller).
I did not build a Debian-based image to compare, so this doc does not claim a size saving.

## Run evidence (real output)

Container started against a throwaway SQL Server container, with environment variables only
(no secrets in the image):

```text
GET  /health                  -> 200 {"status":"Healthy","service":"QuotesApi","version":"0.1.0"}
GET  /api/quotes?page=1&size=5 -> 200 {"page":1,"size":5,"totalCount":0,"items":[]}   (migrations ran, DB reachable)
POST /api/quotes, no token    -> 401                                                    (authentication is on)
docker exec ... id            -> uid=1654(app)                                          (not root)
OS                            -> Alpine Linux
```

How I know it is the real app and not a placeholder: the response names `QuotesApi` and its
version, the database-backed endpoint answers after the EF Core migrations ran inside the
container, protected endpoints reject a missing token, and the log lines are the app's own Serilog
format with a TraceId.

Environment variables used (this is the Day 4 configuration order: environment variables win over
`appsettings.json`, and the `__` in a name means a `:` level):

| Variable | Meaning |
|---|---|
| `ConnectionStrings__Quotes` | SQL Server connection string (a secret) |
| `Jwt__SigningKey` | base64 of 32+ random bytes (a secret) |
| `Entra__TenantId`, `Entra__ClientId`, `Entra__AppIdUri` | Entra app registration |
| `KeyVault__Uri` | optional: load the secrets above from Key Vault instead |

`Jwt:Issuer` / `Jwt:Audience` come from the `appsettings.json` baked into the image.

## `GET /health`

Test first (`HealthEndpointTests`): it returned 404 before the endpoint existed, then passed.
It answers without a token, names the app and version, and does not print connection strings or
keys. It does **not** query the database on purpose (liveness vs readiness below). The second
test ("does not reveal secrets") passed even before the endpoint existed, because a 404 body is
empty, so only the first test proves the endpoint; the second guards later changes.

## Backend concept: image, container, and the probes

- *Image:* a read-only stack of layers (OS files, the .NET runtime, your published app). *Container:*
  a running process started from an image, isolated by the kernel (namespaces, cgroups). Same
  image runs the same everywhere; that is the point. Python comparison: a `Dockerfile` with
  `FROM python:3.12-slim` + `pip install` + `CMD`; here the SDK does that from the csproj.
- *Layers:* the SDK puts the app on top of the base image in separate layers, so a code-only
  change re-uploads only the small top layers.
- *Port 8080 and non-root:* since .NET 8 the images listen on 8080 (a non-root user cannot bind port 80)
  and run as user `app` (uid 1654). Run as non-root so a bug in the app cannot become root in the container.
- *Secrets stay out of the image:* anyone who can pull an image can read everything in it, so settings
  arrive at run time (environment variables, or Key Vault with a managed identity).
- *Liveness vs readiness:* liveness = "restart me if this fails" (is the process stuck?); readiness =
  "send me traffic only if this passes" (can I serve, e.g. is the DB reachable?). A liveness probe that
  checks the database restarts healthy containers whenever the database blips. `/health` here is a
  liveness check.
- *Azure Container Apps (what this is for):* point ingress at target port 8080 and add a liveness probe
  on `/health`; give the app a managed identity and set `KeyVault__Uri`. **Not done in this piece:** the
  image was only built and run locally; it was not pushed to a registry or deployed.

## Interview question

**"Why do containers matter, and what do you put in the image vs in the environment?"**
The image holds the code and its runtime, identical in every environment; the environment holds what
differs (connection strings, keys, URLs) and what is secret. Same artifact from the laptop through test
to production, only the settings change.

## If this happens to you (playbook)

1. Image builds but the container exits at once: `docker logs <container>` first; read the first exception.
2. "Works on my machine, fails in the container": compare the runtime (OS, ICU, user, port, env vars).
   Here: Alpine without ICU + SQL Server driver.
3. Run it as the platform would: only environment variables, no mounted files, non-root.
4. Check the port: the app must listen on the port you map (`-p 8080:8080`) and ingress will target.
5. Keep probes cheap and honest: liveness checks the process, readiness checks dependencies.

## Limits and not done

- Not pushed to a registry (Azure Container Registry) and not deployed to Azure Container Apps.
- `x64` image only; an ARM machine needs `--arch arm64`.
- Restore still prints warning NU1903 (known vulnerability in `System.Security.Cryptography.Pkcs` 9.0.4, pulled in by
  a dependency); not upgraded here (an earlier open item that needs approval).
- Mutation checks were not run on the health endpoint (the code is ten lines and two tests pin its output).
