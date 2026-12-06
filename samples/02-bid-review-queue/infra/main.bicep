// Lab 002 on the lab platform (infra/main.bicep): the App Service app that only the listed Microsoft Entra users can
// open, and its inference role. The platform owns the Foundry resource, both model deployments, the App Service plan
// and the sign-in identity; this template neither creates nor changes them.

targetScope = 'resourceGroup'

param location string = resourceGroup().location

@description('Web app name; it becomes <name>.azurewebsites.net.')
param webAppName string

param foundryAccountName string

@description('Microsoft-Decision-1 deployment the app calls.')
param decisionDeploymentName string

@description('Chat model deployment that answers second opinions for lines Microsoft-Decision-1 is unsure about.')
param secondModelDeploymentName string

@description('Model name shown on the page and used for the cost estimate.')
param secondModelName string

param planId string

param alwaysOn bool

param signInIdentityId string

param signInIdentityClientId string

@description('Client ID of the single-tenant Microsoft Entra app registration used for sign-in.')
param authClientId string

@description('Object IDs of the users allowed to open the app.')
@minLength(1)
param allowedPrincipalIds array

// Foundry User (formerly Azure AI User): data actions Microsoft.CognitiveServices/*.
var foundryUserRoleId = '53ca6127-db72-4b80-b1b0-d745d6d5456d'

resource foundry 'Microsoft.CognitiveServices/accounts@2025-06-01' existing = {
  name: foundryAccountName
}

// The web app and its sign-in, shared by every lab (infra/lab-site.bicep).
module site '../../../infra/lab-site.bicep' = {
  name: '${webAppName}-site'
  params: {
    location: location
    webAppName: webAppName
    lab: '02'
    planId: planId
    alwaysOn: alwaysOn
    appCommandLine: './BidReviewQueue'
    blazorServer: true
    labSettings: [
      // The platform sets the Foundry resource's custom subdomain to its name.
      { name: 'FOUNDRY_RESOURCE_ENDPOINT', value: 'https://${foundryAccountName}.services.ai.azure.com' }
      { name: 'FOUNDRY_DECISION_DEPLOYMENT', value: decisionDeploymentName }
      { name: 'FOUNDRY_ESCALATION_DEPLOYMENT', value: secondModelDeploymentName }
      { name: 'FOUNDRY_ESCALATION_MODEL', value: secondModelName }
      { name: 'FOUNDRY_CREDENTIAL', value: 'managed-identity' }
    ]
    signInIdentityId: signInIdentityId
    signInIdentityClientId: signInIdentityClientId
    authClientId: authClientId
    allowedPrincipalIds: allowedPrincipalIds
  }
}

// The app's system-assigned identity may call both deployments with Microsoft Entra ID; no key is stored.
resource appCanDecide 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(foundry.id, resourceId('Microsoft.Web/sites', webAppName), foundryUserRoleId)
  scope: foundry
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', foundryUserRoleId)
    principalId: site.outputs.principalId
    principalType: 'ServicePrincipal'
  }
}

output webAppName string = site.outputs.name
output hostName string = site.outputs.hostName
