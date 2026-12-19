# Deploy with `azd up` (Day 5, piece 30)

`azd` (Azure Developer CLI) runs the whole path: create the Azure resources from Bicep, build the
image, push it to a registry, update the container app, print the URL.

## What I did, in order

```powershell
winget install -e --id Microsoft.Azd          # azd 1.40.2 (the assignment says brew; this is Windows)
az bicep install                              # the Bicep compiler
az provider register -n Microsoft.ContainerRegistry   # also Microsoft.Sql, Microsoft.ManagedIdentity (once)

azd config set auth.useAzCliAuth true         # reuse my "az login" instead of a second login
azd env new dev --subscription <id> --location centralindia
azd env set SQL_ADMIN_PASSWORD <generated>    # kept only in .azure/dev/.env, which is git-ignored
azd env set JWT_SIGNING_KEY    <generated>
azd provision --preview                       # what-if: shows what would be created, creates nothing
azd up                                        # provision + build + push + deploy
```

**Different from the assignment:** `azd init` is an interactive wizard. I did not run it; I wrote the
files it would produce by hand: `azure.yaml`, `infra/main.bicep` (plus `infra/resources.bicep`) and
`infra/main.parameters.json`. Writing them myself meant I had to decide what the app needs
(a database, secrets, a registry, an identity), which the wizard's default template would not know.

## Files

| File | Job |
|---|---|
| `azure.yaml` | one service `api`, project `./QuotesApi`, host `containerapp`, language `dotnet`. No Dockerfile: azd builds the image with `dotnet publish /t:PublishContainer` from piece 28 (alpine-extra base image, port 8080) |
| `infra/main.bicep` | subscription scope: creates the resource group `rg-dev`, calls `resources.bicep` inside it |
| `infra/resources.bicep` | log workspace (cap 0.1 GB/day), container registry (Basic, no admin user), managed identity with the `AcrPull` role only, SQL server + serverless database on the free offer, the container app (external ingress, port 8080, scale 0 to 3, secrets) |
| `infra/main.parameters.json` | maps azd environment values (`${SQL_ADMIN_PASSWORD}` ...) to the Bicep parameters. Secrets are never in the repo |

The container app carries the tag `azd-service-name: api`: that tag is how azd knows which Azure
resource service `api` in `azure.yaml` deploys to.

## Two things the real run showed

**1. The subscription allows one Container Apps environment per region.** The preview failed with
`MaxNumberOfRegionalEnvironmentsInSubExceeded: ... cannot have more than 1 Container App Environments in Central India`,
because `thinkschool-env` from piece 29 exists. I did not delete it (it is yours to keep). The Bicep has two optional parameters
(`existingEnvironmentName`, `existingEnvironmentResourceGroup`); when set, the app joins that environment and no new
environment or log workspace is created. The preview then listed only: resource group, container app,
container registry, SQL server (the identity, role assignment, database and firewall rule are created too; the preview does not list every child).

**2. A placeholder image cannot have a health probe.** Azure needs an image to create the container app, but
`azd` pushes the real one only after provisioning. So the first provision runs a placeholder
(`mcr.microsoft.com/dotnet/samples:aspnetapp`, chosen because it also listens on 8080) with default TCP probes. When azd has the real image name
(`SERVICE_API_IMAGE_NAME`) and provisions again, the Bicep switches to that image and adds a liveness probe on
`/health`. I ran `azd provision` a second time and read the probe back:
`{"type":"Liveness","path":"/health","port":8080}`.

## Evidence (real output)

```text
azd up  ->  SUCCESS: Your application was provisioned and deployed to Azure in 3 minutes 35 seconds.
              Provisioning: 2 minutes 48 seconds     Deploying: 46 seconds
  Done: Resource group rg-dev / Container Registry / Azure SQL Server (1m13s) / Container App
  Endpoint: https://ca-api-<hash>.lemontree-649fd017.centralindia.azurecontainerapps.io/
```

The same checks as locally (piece 28), against the live URL:

```text
GET  /health                    -> 200 {"status":"Healthy","service":"QuotesApi","version":"0.1.0"}
GET  /api/quotes?page=1&size=5  -> 200 {"page":1,"size":5,"totalCount":0,"items":[]}   (migration ran on Azure SQL)
POST /api/quotes, no token      -> 401
```

The container log shows `Applying migration '20261209130012_InitialSqlServer'` and `Now listening on: http://[::]:8080`,
and the database reports `useFreeLimit: true, freeLimitExhaustionBehavior: AutoPause, sku GP_S_Gen5_1`.

Right after `azd up` the first curls returned **404**: the new revision was still "Activating" and the
environment's ingress had nothing to send to. A minute later the same URL answered 200. If you see 404 right after a deploy, check the
revision's state before suspecting the code. (Warm `/health` calls took 0.3 to 1.0 s from my laptop; I did not analyse why.)

## Shutdown state (nothing deleted)

I **deactivated all three revisions** (`az containerapp revision deactivate`): 0 replicas, the URL answers 404.
Still existing and still costing something small: the container registry (Basic, about 0.17 USD/day, no stop switch).
The serverless database pauses itself after 60 minutes idle and is on the free offer. To turn the app back on:
`az containerapp revision activate -n <app> -g rg-dev --revision <revision>`.
To remove all of it: `azd down` (not run).

## Backend concepts

- **Infrastructure as Code:** the infrastructure is a file in git, so it is reviewed, repeatable and diffable;
  a click in the portal is none of those. **Bicep** is Azure's own language for it (it compiles to ARM JSON).
  Python comparison: Terraform or Pulumi do the same job; Bicep is Azure-only but has no state file to manage.
- **`what-if` / `--preview`:** shows the planned changes before applying them. It caught the environment limit
  without creating anything.
- **azd lifecycle:** `provision` (infra from Bicep), `deploy` (build + push + update the app), `up` (both), `down` (delete).
- **Managed identity + `AcrPull`:** the app pulls its image with its own identity, which can only read this
  registry; no registry password exists anywhere.
- **Secrets:** generated on my machine, stored in azd's git-ignored `.azure/` folder, passed to Azure as secure
  parameters, stored as Container Apps secrets and read by the app through `secretRef` environment variables.
  The Bicep marks them `@secure()` so they are not shown in deployment logs.

## Interview question

**"Why Bicep/azd instead of clicking in the portal, and what does the first deploy of a new service look like?"**
Repeatable, reviewable and testable (`what-if`). The first deploy has a chicken-and-egg problem: the app needs an
image, the image needs a registry, the registry is created by the same infrastructure. The fix is a placeholder image
for the first provision, then deploy the real image, then provision again with the real image name.

## If this happens to you (playbook)

1. Always run `azd provision --preview` first.
2. `ERROR` at provision: read the nested "Error Details" at the bottom (here it was a quota), not the top suggestion.
3. 404/timeout right after deploy: check the revision's state and `az containerapp logs show --type console` first.
4. Container exits at start: same first-exception rule as `docker logs` (piece 28: ICU; here: connection string, migrations).
5. Secrets: never in the repo or on the command line of a shared screen; check `git status --ignored` shows `.azure/` ignored.

## Limits and honest gaps

- **The app connects to SQL as the server admin (`quotesadmin`).** That is far more power than the app needs. A real
  setup uses a managed identity and a database user with only the rights it needs. Not done.
- The SQL firewall rule `AllowAzureServices` (0.0.0.0) lets any Azure service in, not only my app. A private endpoint
  would fix that; not done.
- The secrets sit in Container Apps secrets, not Key Vault references (Key Vault would add a vault and rotation).
- The Entra values are placeholders (valid GUIDs, not a real app registration); Entra sign-in does not work in Azure.
- The ingress is public with no extra authentication; only the API's own token checks protect the write endpoints.
- No CI/CD pipeline: I ran azd by hand. No custom domain.
- Not measured: how long a cold start takes for this app against a paused database (the first request after a pause
  must also wait for the database to resume; `Connection Timeout=60` is set for that).
- The registry still bills while the app is shut down.
