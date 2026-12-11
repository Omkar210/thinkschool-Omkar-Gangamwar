// Entry point of the infrastructure. It runs at SUBSCRIPTION scope so it can create the resource
// group, then hands everything else to resources.bicep (which runs inside that group).
targetScope = 'subscription'

@minLength(1)
@maxLength(32)
@description('Name of the azd environment (e.g. "dev"). Used to name the resource group.')
param environmentName string

@minLength(1)
@description('Azure region for everything.')
param location string

@secure()
@description('Password of the SQL Server admin login. Generated locally, never committed.')
param sqlAdminPassword string

@secure()
@description('base64 of 32+ random bytes: the key that signs the API\'s own JWTs. Never committed.')
param jwtSigningKey string

@description('Entra app registration values. Placeholders are fine until Entra sign-in is really used.')
param entraTenantId string
param entraClientId string
param entraAppIdUri string

@description('Image to run. Empty on the very first provision (a placeholder runs until azd deploy pushes the real image).')
param apiImageName string = ''

@secure()
@description('Application Insights connection string (empty = no telemetry to Azure Monitor).')
param appInsightsConnectionString string = ''

@description('Reuse this existing Container Apps environment (empty = create a new one).')
param existingEnvironmentName string = ''
param existingEnvironmentResourceGroup string = ''

var tags = { 'azd-env-name': environmentName }

resource rg 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: 'rg-${environmentName}'
  location: location
  tags: tags
}

module resources 'resources.bicep' = {
  name: 'resources'
  scope: rg
  params: {
    location: location
    environmentName: environmentName
    tags: tags
    sqlAdminPassword: sqlAdminPassword
    jwtSigningKey: jwtSigningKey
    entraTenantId: entraTenantId
    entraClientId: entraClientId
    entraAppIdUri: entraAppIdUri
    apiImageName: apiImageName
    appInsightsConnectionString: appInsightsConnectionString
    existingEnvironmentName: existingEnvironmentName
    existingEnvironmentResourceGroup: existingEnvironmentResourceGroup
  }
}

// Outputs become azd environment values. azd needs the registry endpoint to push the image.
output AZURE_LOCATION string = location
output AZURE_CONTAINER_REGISTRY_ENDPOINT string = resources.outputs.registryEndpoint
output AZURE_CONTAINER_ENVIRONMENT_NAME string = resources.outputs.environmentName
output API_URI string = resources.outputs.apiUri
