// Lab 003 on the lab platform (infra/main.bicep): a Foundry project for the agent, and the App Service app that only
// the listed Microsoft Entra users can open. The platform owns the Foundry resource, the model deployments, the App
// Service plan and the sign-in identity; this template neither creates nor changes them.
//
// The project holds the rfi-drafter agent, its uploaded documents and vector store. Publish-RfiAgent.ps1 creates them
// after this deployment; the app pins one agent version and calls it with its system-assigned managed identity, which
// gets Foundry User on this project only.

targetScope = 'resourceGroup'

param location string = resourceGroup().location

@description('Web app name; it becomes <name>.azurewebsites.net.')
param webAppName string

@description('Foundry project that holds the agent, its files and its vector store.')
param projectName string

@description('The platform\'s Foundry resource.')
param foundryAccountName string

@description('Prompt agent the app calls.')
param agentName string = 'rfi-drafter'

@description('Agent version the app pins. Publish-RfiAgent.ps1 publishes the repository\'s definitions 1 and 2 as Foundry versions 1 and 2.')
param agentVersion string = '2'

param planId string

param alwaysOn bool

param signInIdentityId string

param signInIdentityClientId string

@description('Client ID of the single-tenant Microsoft Entra app registration used for sign-in.')
param authClientId string

@description('Object IDs of the users allowed to open the app.')
@minLength(1)
param allowedPrincipalIds array

var tags = {
  project: 'foundry-field-notes'
  lab: '03'
}

resource foundry 'Microsoft.CognitiveServices/accounts@2025-06-01' existing = {
  name: foundryAccountName
}

// Projects isolate agents, files and vector stores, so Lab 003's documents stay apart from other labs.
resource project 'Microsoft.CognitiveServices/accounts/projects@2025-06-01' = {
  parent: foundry
  name: projectName
  location: location
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    displayName: 'Lab 003 Bid Clarification Desk'
    description: 'Lab 003: a versioned prompt agent with file search drafts requests for information.'
  }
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
    lab: '03'
    planId: planId
    alwaysOn: alwaysOn
    appCommandLine: './BidClarificationDesk'
    blazorServer: true
    labSettings: [
      { name: 'FOUNDRY_PROJECT_ENDPOINT', value: projectEndpoint }
      { name: 'FOUNDRY_RFI_AGENT', value: agentName }
      { name: 'FOUNDRY_RFI_AGENT_VERSION', value: agentVersion }
      { name: 'FOUNDRY_CREDENTIAL', value: 'managed-identity' }
    ]
    signInIdentityId: signInIdentityId
    signInIdentityClientId: signInIdentityClientId
    authClientId: authClientId
    allowedPrincipalIds: allowedPrincipalIds
  }
  dependsOn: [project]
}

// Foundry User on this project only. The app pins a version through the project's Responses API (agent_reference with
// a version), which needs the project's data actions. Foundry Agent Consumer covers only agent endpoints: with it,
// that call returned HTTP 403 on 2026-10-28. Scoped to this project, so the app reaches no other project.
var foundryUserRoleId = '53ca6127-db72-4b80-b1b0-d745d6d5456d'
resource foundryUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(project.id, resourceId('Microsoft.Web/sites', webAppName), foundryUserRoleId)
  scope: project
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', foundryUserRoleId)
    principalId: site.outputs.principalId
    principalType: 'ServicePrincipal'
  }
}

output webAppName string = site.outputs.name
output hostName string = site.outputs.hostName
output projectEndpoint string = projectEndpoint
