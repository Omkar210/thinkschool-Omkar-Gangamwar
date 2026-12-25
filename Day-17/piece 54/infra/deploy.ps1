#Requires -Version 5.1
# Deploys piece 54 into the existing Week-1 resource group. Safe to run again.
# No password or key is typed, stored in this file, or printed.
# Run from anywhere:  powershell -File "Day-17/piece 54/infra/deploy.ps1"
$ErrorActionPreference = 'Stop'

$rg = 'rg-dev'
$apiApp = 'ca-api-zefkplxjinpfo'
$apiIdentity = 'id-zefkplxjinpfo'
$registry = 'crzefkplxjinpfo'
$sqlServer = 'sql-zefkplxjinpfo'
$database = 'quotes'
$environmentId = az containerapp show -g $rg -n $apiApp --query properties.managedEnvironmentId -o tsv
$vaultName = 'kv-quotes-825b15'
$proxyApp = 'ca-proxy-quotes'
$proxyIdentity = 'id-proxy-quotes'
$githubIdentity = 'id-github-quotes'
$siteName = 'swa-quotes-zefkplxjinpfo'
$siteLocation = 'eastasia'   # Static Web Apps is not offered in Central India
$repository = 'Omkar210/thinkschool-Omkar-Gangamwar'
$root = Split-Path $PSScriptRoot -Parent

# az writes errors to the error stream but does not throw, so every call is checked.
function Invoke-Az {
    $result = & az @args
    if ($LASTEXITCODE -ne 0) { throw "az $($args[0]) $($args[1]) $($args[2]) failed" }
    return $result
}

$tenantId = Invoke-Az account show --query tenantId -o tsv
$subscriptionId = Invoke-Az account show --query id -o tsv
$location = Invoke-Az group show -n $rg --query location -o tsv

Write-Host '1. App registration for the API (no client secret)'
$clientId = Invoke-Az ad app list --display-name quotes-api --query "[0].appId" -o tsv
if (-not $clientId) {
    $clientId = Invoke-Az ad app create --display-name quotes-api --query appId -o tsv
}
$objectId = Invoke-Az ad app show --id $clientId --query id -o tsv
Invoke-Az ad app update --id $clientId --identifier-uris "api://$clientId" | Out-Null
$body = Join-Path $env:TEMP 'quotes-app.json'
'{"api":{"requestedAccessTokenVersion":2}}' | Set-Content $body -Encoding ascii
Invoke-Az rest --method PATCH --url "https://graph.microsoft.com/v1.0/applications/$objectId" --headers 'Content-Type=application/json' --body "@$body" | Out-Null
if (-not (Invoke-Az ad sp list --filter "appId eq '$clientId'" --query "[0].id" -o tsv)) {
    Invoke-Az ad sp create --id $clientId | Out-Null
}

Write-Host '2. Database: API identity becomes a database user (Entra, no password)'
$me = Invoke-Az ad signed-in-user show --query "{id:id,name:userPrincipalName}" -o json | ConvertFrom-Json
Invoke-Az sql server ad-admin create -g $rg -s $sqlServer --display-name $me.name --object-id $me.id | Out-Null
$myIp = (Invoke-RestMethod 'https://api.ipify.org')
Invoke-Az sql server firewall-rule create -g $rg -s $sqlServer -n deploy-temp --start-ip-address $myIp --end-ip-address $myIp | Out-Null
try {
    $token = Invoke-Az account get-access-token --resource 'https://database.windows.net/' --query accessToken -o tsv
    $connection = New-Object System.Data.SqlClient.SqlConnection("Server=tcp:$sqlServer.database.windows.net,1433;Database=$database;Encrypt=True;Connection Timeout=90")
    $connection.AccessToken = $token
    for ($attempt = 1; ; $attempt++) {
        # A paused serverless database needs up to a minute or two to wake.
        try { $connection.Open(); break } catch { if ($attempt -ge 5) { throw }; Start-Sleep 30 }
    }
    $command = $connection.CreateCommand()
    $command.CommandText = @"
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'$apiIdentity')
    CREATE USER [$apiIdentity] FROM EXTERNAL PROVIDER;
ALTER ROLE db_datareader ADD MEMBER [$apiIdentity];
ALTER ROLE db_datawriter ADD MEMBER [$apiIdentity];
ALTER ROLE db_ddladmin ADD MEMBER [$apiIdentity];  -- the API applies EF migrations at startup
"@
    $command.ExecuteNonQuery() | Out-Null
    $connection.Close()
}
finally {
    Invoke-Az sql server firewall-rule delete -g $rg -s $sqlServer -n deploy-temp | Out-Null
}

Write-Host '3. Build and push the two images'
# Docker is not needed: the .NET SDK pushes the image itself, using a registry token that
# lasts a few hours and is kept only in this process.
$env:DOTNET_CONTAINER_REGISTRY_UNAME = '00000000-0000-0000-0000-000000000000'
$env:DOTNET_CONTAINER_REGISTRY_PWORD = Invoke-Az acr login -n $registry --expose-token --query accessToken -o tsv
$tag = 'day17-' + (Get-Date -Format 'yyyyMMddHHmm')
$loginServer = "$registry.azurecr.io"
foreach ($project in "$root/api/QuotesApi/QuotesApi.csproj", "$root/proxy/QuotesProxy/QuotesProxy.csproj") {
    dotnet publish $project -c Release --os linux-musl --arch x64 /t:PublishContainer -p:ContainerRegistry=$loginServer -p:ContainerImageTag=$tag
    if ($LASTEXITCODE -ne 0) { throw "publish failed: $project" }
}
Remove-Item Env:DOTNET_CONTAINER_REGISTRY_UNAME, Env:DOTNET_CONTAINER_REGISTRY_PWORD

Write-Host '4. API: signing key moves to Key Vault, database login moves to Managed Identity'
$identity = Invoke-Az identity show -g $rg -n $apiIdentity -o json | ConvertFrom-Json
$vaultId = Invoke-Az keyvault show -n $vaultName --query id -o tsv
Invoke-Az role assignment create --assignee-object-id $identity.principalId --assignee-principal-type ServicePrincipal --role 'Key Vault Secrets User' --scope $vaultId | Out-Null
$secretNames = Invoke-Az containerapp secret list -g $rg -n $apiApp --query "[].name" -o tsv
$keyReference = "keyvaultref:https://$vaultName.vault.azure.net/secrets/quotes-jwt-signing-key,identityref:$($identity.id)"
if (-not (Invoke-Az keyvault secret list --vault-name $vaultName --query "[?name=='quotes-jwt-signing-key'].name" -o tsv)) {
    # A new key, written to a temporary file so it never appears on a command line or screen.
    $keyFile = Join-Path $env:TEMP ([guid]::NewGuid())
    $bytes = New-Object byte[] 48
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    [IO.File]::WriteAllText($keyFile, [Convert]::ToBase64String($bytes))
    try { Invoke-Az keyvault secret set --vault-name $vaultName -n quotes-jwt-signing-key --file $keyFile -o none }
    finally { Remove-Item $keyFile -Force }
}
Invoke-Az containerapp secret set -g $rg -n $apiApp --secrets "jwt-signing-key=$keyReference" -o none
$sql = "Server=tcp:$sqlServer.database.windows.net,1433;Database=$database;Authentication=Active Directory Managed Identity;User Id=$($identity.clientId);Encrypt=True;Connection Timeout=60"
Invoke-Az containerapp update -g $rg -n $apiApp --image "$loginServer/quotes-api:$tag" --set-env-vars "ConnectionStrings__Quotes=$sql" "Entra__TenantId=$tenantId" "Entra__ClientId=$clientId" "Entra__AppIdUri=api://$clientId" -o none
if ($secretNames -contains 'sql-connection') {
    Invoke-Az containerapp secret remove -g $rg -n $apiApp --secret-names sql-connection -o none
}
# From here on the old SQL password does not work at all: only Entra identities can sign in.
Invoke-Az sql server ad-only-auth enable -g $rg -n $sqlServer -o none
$apiFqdn = Invoke-Az containerapp show -g $rg -n $apiApp --query properties.configuration.ingress.fqdn -o tsv

Write-Host '5. Proxy with its own Managed Identity'
Invoke-Az identity create -g $rg -n $proxyIdentity -l $location -o none
$proxy = Invoke-Az identity show -g $rg -n $proxyIdentity -o json | ConvertFrom-Json
$registryId = Invoke-Az acr show -n $registry --query id -o tsv
Invoke-Az role assignment create --assignee-object-id $proxy.principalId --assignee-principal-type ServicePrincipal --role AcrPull --scope $registryId | Out-Null
$proxyEnv = "Api__BaseUrl=https://$apiFqdn", "Api__Scope=api://$clientId/.default", "AZURE_CLIENT_ID=$($proxy.clientId)"
if (Invoke-Az containerapp list -g $rg --query "[?name=='$proxyApp'].name" -o tsv) {
    Invoke-Az containerapp update -g $rg -n $proxyApp --image "$loginServer/quotes-proxy:$tag" --set-env-vars @proxyEnv -o none
}
else {
    Start-Sleep 60   # a new role assignment takes a while to apply
    Invoke-Az containerapp create -g $rg -n $proxyApp --environment $environmentId --image "$loginServer/quotes-proxy:$tag" --user-assigned $proxy.id --registry-server $loginServer --registry-identity $proxy.id --ingress external --target-port 8080 --min-replicas 0 --max-replicas 2 --env-vars @proxyEnv -o none
}

Write-Host '6. Static Web App (Standard) with the proxy as linked backend'
Invoke-Az provider register -n Microsoft.Web --wait   # once per subscription
Invoke-Az staticwebapp create -g $rg -n $siteName -l $siteLocation --sku Standard -o none
$proxyId = Invoke-Az containerapp show -g $rg -n $proxyApp --query id -o tsv
if (-not (Invoke-Az staticwebapp backends show -g $rg -n $siteName --query "[0].backendResourceId" -o tsv)) {
    Invoke-Az staticwebapp backends link -g $rg -n $siteName --backend-resource-id $proxyId --backend-region $location -o none
}
$siteId = Invoke-Az staticwebapp show -g $rg -n $siteName --query id -o tsv

Write-Host '7. Identity for GitHub Actions (federated, no secret)'
Invoke-Az identity create -g $rg -n $githubIdentity -l $location -o none
$github = Invoke-Az identity show -g $rg -n $githubIdentity -o json | ConvertFrom-Json
# GitHub puts the numeric owner and repository ids in the token's subject. The name-only
# form is rejected with AADSTS700213.
$subject = gh api "repos/$repository" --jq '"repo:\(.owner.login)@\(.owner.id)/\(.name)@\(.id):ref:refs/heads/main"'
Invoke-Az identity federated-credential create -g $rg --identity-name $githubIdentity -n main-branch --issuer 'https://token.actions.githubusercontent.com' --subject $subject --audiences 'api://AzureADTokenExchange' -o none
Invoke-Az role assignment create --assignee-object-id $github.principalId --assignee-principal-type ServicePrincipal --role Contributor --scope $siteId | Out-Null
gh variable set AZURE_CLIENT_ID --repo $repository --body $github.clientId
gh variable set AZURE_TENANT_ID --repo $repository --body $tenantId
gh variable set AZURE_SUBSCRIPTION_ID --repo $repository --body $subscriptionId
gh variable set SWA_NAME --repo $repository --body $siteName

Write-Host '8. Build and publish the site'
Push-Location "$root/quotes-web"
try {
    npm ci --no-audit --no-fund
    npx ng build
    if ($LASTEXITCODE -ne 0) { throw 'ng build failed' }
    # Fetched at run time and kept in this process only.
    $env:SWA_CLI_DEPLOYMENT_TOKEN = Invoke-Az staticwebapp secrets list -g $rg -n $siteName --query properties.apiKey -o tsv
    npx --yes @azure/static-web-apps-cli@2 deploy dist/quotes-web/browser --env production
    if ($LASTEXITCODE -ne 0) { throw 'swa deploy failed' }
}
finally {
    Remove-Item Env:SWA_CLI_DEPLOYMENT_TOKEN -ErrorAction SilentlyContinue
    Pop-Location
}

$hostName = Invoke-Az staticwebapp show -g $rg -n $siteName --query defaultHostname -o tsv
Write-Host "Done: https://$hostName"
