# Azure Container Apps fundamentals (Day 5, piece 29)

This piece has **no application code**: it is Azure setup plus notes. The app image comes from
piece 28 (`Day-05/piece 28`); it was *not* deployed here (see "Not done").

## What was created (real, in my subscription, region centralindia)

| Resource | Name | Notes |
|---|---|---|
| Resource group | `thinkschool-rg` | the folder that holds everything below; delete the group = delete all |
| Container Apps environment | `thinkschool-env` | Consumption plan (no dedicated machines) |
| Log Analytics workspace | `workspace-thinkschoolrgwpqa` | created automatically with the environment; I capped it at 0.1 GB/day and set its 3 Container Apps tables to 4-day retention (the workspace minimum is 30 days) |
| Container app | `quotes-sample` | Microsoft's public quickstart image, **not** my API |

Commands (as in the assignment, plus what I needed on this machine):

```powershell
az extension add --name containerapp          # the az containerapp commands live in an extension
az provider register -n Microsoft.App         # subscription-level, once; took about 80 seconds

az group create -n thinkschool-rg -l centralindia
az containerapp env create -n thinkschool-env -g thinkschool-rg -l centralindia
#   -> state Succeeded, default domain lemontree-649fd017.centralindia.azurecontainerapps.io

az containerapp create -n quotes-sample -g thinkschool-rg --environment thinkschool-env `
  --image mcr.microsoft.com/k8se/quickstart:latest `
  --ingress external --target-port 80 `
  --cpu 0.25 --memory 0.5Gi --min-replicas 0 --max-replicas 3 `
  --scale-rule-name http-concurrency --scale-rule-type http --scale-rule-http-concurrency 10 `
  --revisions-mode multiple --revision-suffix v1
```

(The extension that installed is a preview build, `containerapp 1.3.0b6`.)

## The flags that matter

| Flag | Meaning |
|---|---|
| `--ingress external` | a public HTTPS URL on the environment's domain (`internal` = reachable only inside the environment's network; no flag = no HTTP entry at all) |
| `--target-port 80` | the port **the container listens on**. Must match the app: mine (piece 28) listens on **8080**, the quickstart image on 80. A wrong port gives a running container that never answers |
| `--min-replicas 0` / `--max-replicas 3` | scale between 0 and 3 copies |
| `--scale-rule-type http`, `--scale-rule-http-concurrency 10` | add a replica when there are more than 10 concurrent requests per replica |
| `--revisions-mode multiple` | several revisions can be live at once (default `single`: a new revision replaces the old one) |
| `--revision-suffix v1` | readable revision name, `quotes-sample--v1`, instead of a random one |
| `--cpu`, `--memory` | per replica; the Consumption plan only allows fixed pairs (0.25 cpu / 0.5Gi is the smallest) |

## Evidence from the real run

Scale rule read back from Azure: `minReplicas 0, maxReplicas 3, http concurrentRequests 10, cooldownPeriod 300, pollingInterval 30`.

```text
first request  (app was at 0 replicas):  200 in 24.4 s     <- cold start: Azure had to start a container
second request (warm):                   200 in 0.06 s
```

Revisions (a configuration change creates a new immutable revision; I added an environment variable `APP_VERSION=v2`):

```text
az containerapp ingress traffic set --revision-weight quotes-sample--v1=80 quotes-sample--v2=20

quotes-sample--v1   active   traffic 80
quotes-sample--v2   active   traffic 20
```

Five requests all returned 200. I did not measure the split itself (both revisions run the same
image, so a response does not say which revision answered); only the configuration is shown.

## Shutdown state (nothing deleted)

After the checks I **deactivated both revisions**: `az containerapp revision deactivate ...`.
Result: 0 replicas, no cost for compute, and the public URL answers 404 from the environment's
ingress. The app, environment, resource group and workspace still exist.
To turn it back on: `az containerapp revision activate -n quotes-sample -g thinkschool-rg --revision quotes-sample--v1`.
To remove everything (not run): `az group delete -n thinkschool-rg`.

## Backend concepts

- **Container Apps environment:** the boundary around a set of apps: shared virtual network, shared
  logging destination, a default domain. Apps in one environment can call each other by name.
  Think of it as the cluster you never see (it is Kubernetes + KEDA + Envoy underneath, managed by Azure).
- **App and revision:** the app is the named thing; a **revision** is an immutable snapshot of its
  template (image, env vars, cpu/memory, scale rules). A change to the template makes a new revision; the old
  one stays until you deactivate it. That gives blue-green (switch 100% over) or canary (80/20) without
  redeploying anything, and a one-command rollback (point traffic back).
- **Scale to zero:** with `min-replicas 0` an idle app costs nothing, and the price is the **cold start**
  (24 s here: pull the image, start the container, start the app). Set `min-replicas 1` for latency-sensitive
  APIs.
- **Scale rules:** based on KEDA. HTTP concurrency, TCP, CPU/memory, or event sources (a queue length).
  Python comparison: like running a FastAPI container under an autoscaler on Cloud Run or Knative.
- **Container Apps vs App Service:** App Service runs your code (or one container) on a VM plan you
  pay for by the hour, with deployment slots; simple, always on. Container Apps is billed by actual
  use, scales to zero, runs several containers/microservices, and revisions replace slots. Pick App Service
  for a simple always-on web app; Container Apps for event-driven or many small services.

## Interview question

**"What is a revision, and how would you roll out a risky change?"**
A revision is an immutable snapshot of the app's template. Deploy the new version as a second revision
with 0-10% traffic, watch errors and latency in the logs, raise the weight step by step, and keep the old
revision active so rollback is just moving traffic back. The old revision is only deactivated once the new one is trusted.

## If this happens to you (playbook)

1. Public URL gives 404/timeout right after deploy: check `--target-port` equals the port the app listens on,
   then the revision's state (`az containerapp revision list`) and the console logs.
2. First request is slow: that is the cold start from zero replicas; decide if `min-replicas 1` is worth the cost.
3. App keeps restarting: read the console logs (the same first-exception rule as `docker logs`); common causes
   are missing environment variables (piece 28: connection string, signing key) and failing probes.
4. A change did not seem to apply: only template changes create a revision; ingress and traffic settings do not.
5. Surprise bill: set a daily cap on the log workspace, scale to zero, and deactivate what you are not using.

## Not done

- **My API image was not deployed.** It needs a registry the environment can pull from (Azure Container
  Registry, an extra paid resource) and a managed identity with pull rights; plus its settings (SQL Server
  connection string, signing key, target port 8080, probe on `/health`) and a database. That is a separate step.
- The 80/20 split was configured but not measured (see above).
- The environment has no custom domain, no virtual network and no authentication on ingress: the quickstart
  URL was public while it ran.
