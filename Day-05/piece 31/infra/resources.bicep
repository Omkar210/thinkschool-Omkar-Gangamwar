// Everything inside the resource group.
param location string
param environmentName string
param tags object

@secure()
param sqlAdminPassword string
@secure()
param jwtSigningKey string
param entraTenantId string
param entraClientId string
param entraAppIdUri string
param apiImageName string

@secure()
@description('Application Insights connection string. Empty = no telemetry is sent to Azure Monitor.')
param appInsightsConnectionString string = ''

// A subscription may be limited to ONE Container Apps environment per region (this one is: the
// environment from piece 29 already uses Central India). When these two are set, the app is
// deployed into that existing environment and no new environment or log workspace is created.
param existingEnvironmentName string = ''
param existingEnvironmentResourceGroup string = ''

// Short, stable, globally-unique suffix for names that must be unique across Azure.
var suffix = toLower(uniqueString(subscription().id, environmentName))
var sqlAdminLogin = 'quotesadmin'
var databaseName = 'quotes'

// The first provision runs before any image exists, so a placeholder that listens on 8080 runs.
// After "azd deploy" the real image name is passed back in (see main.parameters.json) and the
// health probe is switched on; the placeholder has no /health, so it must not be probed.
var placeholderImage = 'mcr.microsoft.com/dotnet/samples:aspnetapp'
var hasRealImage = !empty(apiImageName)
var useExistingEnvironment = !empty(existingEnvironmentName)
var hasAppInsights = !empty(appInsightsConnectionString)
var newEnvironmentName = 'cae-${suffix}'

// --- Logs: one workspace, capped at 0.1 GB/day so a noisy app cannot create a surprise bill ---
resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = if (!useExistingEnvironment) {
  name: 'log-${suffix}'
  location: location
  tags: tags
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
    workspaceCapping: { dailyQuotaGb: json('0.1') }
  }
}

// --- Container registry: where azd pushes the image. No admin user: pulls use a managed identity ---
resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: 'cr${suffix}'
  location: location
  tags: tags
  sku: { name: 'Basic' }
  properties: { adminUserEnabled: false }
}

// --- The app's identity, allowed only to PULL images from this registry (least privilege) ---
resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-${suffix}'
  location: location
  tags: tags
}

var acrPullRoleId = '7f951dda-4ed3-4680-a7ca-43fe172d538d' // built-in role "AcrPull"
resource acrPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, identity.id, acrPullRoleId)
  scope: registry
  properties: {
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', acrPullRoleId)
  }
}

// --- Container Apps environment (the shared boundary from piece 29): created only if not reusing one ---
resource newEnvironment 'Microsoft.App/managedEnvironments@2024-03-01' = if (!useExistingEnvironment) {
  name: newEnvironmentName
  location: location
  tags: tags
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logs!.properties.customerId
        sharedKey: logs!.listKeys().primarySharedKey
      }
    }
    workloadProfiles: [
      { name: 'Consumption', workloadProfileType: 'Consumption' }
    ]
  }
}

resource existingEnvironment 'Microsoft.App/managedEnvironments@2024-03-01' existing = if (useExistingEnvironment) {
  name: existingEnvironmentName
  scope: resourceGroup(existingEnvironmentResourceGroup)
}

// --- Database: Azure SQL, serverless, using the free offer (auto-pauses when the free amount is used) ---
resource sqlServer 'Microsoft.Sql/servers@2023-08-01-preview' = {
  name: 'sql-${suffix}'
  location: location
  tags: tags
  properties: {
    administratorLogin: sqlAdminLogin
    administratorLoginPassword: sqlAdminPassword
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Enabled'
  }
}

// 0.0.0.0 - 0.0.0.0 is Azure's special rule meaning "other Azure services may connect" (needed
// so the container app can reach the server). It is NOT "the whole internet".
resource allowAzureServices 'Microsoft.Sql/servers/firewallRules@2023-08-01-preview' = {
  parent: sqlServer
  name: 'AllowAzureServices'
  properties: { startIpAddress: '0.0.0.0', endIpAddress: '0.0.0.0' }
}

resource database 'Microsoft.Sql/servers/databases@2023-08-01-preview' = {
  parent: sqlServer
  name: databaseName
  location: location
  tags: tags
  sku: { name: 'GP_S_Gen5', tier: 'GeneralPurpose', family: 'Gen5', capacity: 1 }
  properties: {
    autoPauseDelay: 60
    minCapacity: json('0.5')
    useFreeLimit: true
    freeLimitExhaustionBehavior: 'AutoPause'
    maxSizeBytes: 34359738368
  }
}

// Connection timeout 60 s: a paused serverless database needs up to about a minute to resume.
var sqlConnectionString = 'Server=tcp:${sqlServer.properties.fullyQualifiedDomainName},1433;Database=${databaseName};User ID=${sqlAdminLogin};Password=${sqlAdminPassword};Encrypt=True;TrustServerCertificate=False;Connection Timeout=60'

// --- The API ---
resource api 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'ca-api-${suffix}'
  location: location
  // azd finds the Azure resource for service "api" (azure.yaml) by this tag.
  tags: union(tags, { 'azd-service-name': 'api' })
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${identity.id}': {} }
  }
  properties: {
    managedEnvironmentId: useExistingEnvironment ? existingEnvironment.id : newEnvironment.id
    configuration: {
      ingress: {
        external: true
        targetPort: 8080 // the port the container listens on (piece 28)
        transport: 'auto'
        allowInsecure: false
      }
      registries: [
        { server: registry.properties.loginServer, identity: identity.id }
      ]
      // Secrets live in Container Apps; env vars below refer to them by name (secretRef).
      secrets: concat([
        { name: 'sql-connection', value: sqlConnectionString }
        { name: 'jwt-signing-key', value: jwtSigningKey }
      ], hasAppInsights ? [
        { name: 'appinsights-connection', value: appInsightsConnectionString }
      ] : [])
    }
    template: {
      containers: [
        {
          name: 'api'
          image: hasRealImage ? apiImageName : placeholderImage
          resources: { cpu: json('0.5'), memory: '1Gi' }
          // APPLICATIONINSIGHTS_CONNECTION_STRING is the name the app reads (TelemetryServiceExtensions):
          // with it set, traces and logs go to Application Insights through OpenTelemetry.
          env: concat([
            { name: 'ConnectionStrings__Quotes', secretRef: 'sql-connection' }
            { name: 'Jwt__SigningKey', secretRef: 'jwt-signing-key' }
            { name: 'Entra__TenantId', value: entraTenantId }
            { name: 'Entra__ClientId', value: entraClientId }
            { name: 'Entra__AppIdUri', value: entraAppIdUri }
          ], hasAppInsights ? [
            { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', secretRef: 'appinsights-connection' }
          ] : [])
          probes: hasRealImage ? [
            {
              type: 'Liveness'
              httpGet: { path: '/health', port: 8080 }
              initialDelaySeconds: 20
              periodSeconds: 30
            }
          ] : []
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: 3
        rules: [
          { name: 'http-concurrency', http: { metadata: { concurrentRequests: '20' } } }
        ]
      }
    }
  }
  dependsOn: [ acrPull ] // the identity must be allowed to pull BEFORE the app tries to
}

output registryEndpoint string = registry.properties.loginServer
output environmentName string = useExistingEnvironment ? existingEnvironmentName : newEnvironmentName
output apiUri string = 'https://${api.properties.configuration.ingress.fqdn}'
