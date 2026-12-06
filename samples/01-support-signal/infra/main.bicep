// Lab 001 on the lab platform (infra/main.bicep): a Foundry project, the web app with restricted Microsoft Entra
// sign-in, and its inference role. The platform owns the Foundry resource, the model deployment, the App Service plan
// and the sign-in identity; this template neither creates nor changes them.
targetScope = 'resourceGroup'
param location string = resourceGroup().location
param webAppName string
param projectName string
param foundryAccountName string
param modelDeploymentName string
param planId string
param alwaysOn bool
param signInIdentityId string
param signInIdentityClientId string
param authClientId string
@minLength(1)
param allowedPrincipalIds array
var tags = { project: 'foundry-field-notes', lab: '01' }

resource foundry 'Microsoft.CognitiveServices/accounts@2025-06-01' existing = { name: foundryAccountName }
resource project 'Microsoft.CognitiveServices/accounts/projects@2025-06-01' = {
  parent: foundry
  name: projectName
  location: location
  identity: { type: 'SystemAssigned' }
  properties: { displayName: 'Lab 001 Support Signal', description: 'Lab 001: reviewable support triage with Microsoft Agent Framework.' }
  tags: tags
}
// The platform sets the Foundry resource's custom subdomain to its name.
var projectEndpoint = 'https://${foundryAccountName}.services.ai.azure.com/api/projects/${projectName}'

// The web app and its sign-in, shared by every lab (infra/lab-site.bicep).
module site '../../../infra/lab-site.bicep' = {
  name: '${webAppName}-site'
  params: {
    location: location
    webAppName: webAppName
    lab: '01'
    planId: planId
    alwaysOn: alwaysOn
    appCommandLine: './SupportSignal'
    blazorServer: false
    labSettings: [
      { name: 'FOUNDRY_PROJECT_ENDPOINT', value: projectEndpoint }
      { name: 'FOUNDRY_MODEL', value: modelDeploymentName }
      { name: 'FOUNDRY_CREDENTIAL', value: 'managed-identity' }
      { name: 'SUPPORT_SIGNAL_LIVE_ONLY', value: 'true' }
    ]
    signInIdentityId: signInIdentityId
    signInIdentityClientId: signInIdentityClientId
    authClientId: authClientId
    allowedPrincipalIds: allowedPrincipalIds
  }
  dependsOn: [project]
}
var role = '53ca6127-db72-4b80-b1b0-d745d6d5456d'
resource inferenceRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(foundry.id, resourceId('Microsoft.Web/sites', webAppName), role)
  scope: foundry
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', role)
    principalId: site.outputs.principalId
    principalType: 'ServicePrincipal'
  }
}
output webAppName string = site.outputs.name
output hostName string = site.outputs.hostName
output projectEndpoint string = projectEndpoint
