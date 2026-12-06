// Foundry Field Notes lab platform: one resource group with the shared platform (infra/platform.bicep) and the labs
// you select (each sample's infra/main.bicep). Deploy-Labs.ps1 creates the sign-in app registration and runs this file
// at subscription scope, so Azure what-if can preview a platform that does not exist yet.
//
// Names follow the Cloud Adoption Framework abbreviations (rg, aif, proj, asp, app, id). Model deployments are named
// after their model, not a lab, because several labs call them.

targetScope = 'subscription'

@description('Resource group for the platform and every lab.')
param resourceGroupName string = 'rg-foundry-field-notes-labs'

@description('Region for every resource. Both models must be offered there for the chosen deployment types.')
param location string = 'eastus2'

@description('Labs to host. Each lab gets its own web app; Labs 001, 003 and 004 also get a Foundry project, and Lab 004 a storage account.')
@allowed(['01', '02', '03', '04'])
@minLength(1)
param labs array = ['01', '02', '03', '04']

@description('Keeps globally unique names (Foundry subdomain, web apps) unique. Derived from the subscription and resource group.')
param suffix string = take(uniqueString(subscription().id, resourceGroupName), 6)

@description('Foundry resource. Pass an existing name to reuse it.')
param foundryAccountName string = 'aif-ffn-labs-${suffix}'

@allowed(['DataZoneStandard', 'GlobalStandard'])
param decisionSku string = 'DataZoneStandard'

@description('Microsoft-Decision-1 requests per minute.')
@minValue(1)
param decisionCapacity int = 50

@description('Chat model for Lab 001\'s agent, Lab 002\'s second opinions, Lab 003\'s prompt agent and Lab 004\'s hosted agent. It must support the Responses API with structured outputs.')
param chatModelName string = 'gpt-6-luna'

param chatModelVersion string = '2026-09-22'

@allowed(['DataZoneStandard', 'GlobalStandard'])
param chatSku string = 'DataZoneStandard'

@description('Chat model capacity in thousands of tokens per minute.')
@minValue(1)
param chatCapacity int = 50

@description('F1 is free with daily CPU limits; B1 is billed hourly. Hosting two labs on F1 exceeded its quota in our tests.')
@allowed(['F1', 'B1'])
param appServiceSku string = 'F1'

@description('Client ID of the single-tenant Microsoft Entra app registration used for sign-in.')
param authClientId string

@description('Object IDs of the users allowed to open the apps.')
@minLength(1)
param allowedPrincipalIds array

@description('Optional user object ID that gets Foundry User on the resource, for local live runs and evaluation, and the roles to publish Lab 004\'s hosted agent.')
param developerPrincipalId string = ''

var sharedTags = {
  project: 'foundry-field-notes'
  scope: 'shared'
}
var decisionDeploymentName = 'decision-1'
var chatDeploymentName = chatModelName

resource labsGroup 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: resourceGroupName
  location: location
  tags: sharedTags
}

module platform 'platform.bicep' = {
  name: 'platform'
  scope: labsGroup
  params: {
    location: location
    foundryAccountName: foundryAccountName
    decisionDeploymentName: decisionDeploymentName
    deployDecisionModel: contains(labs, '02')
    decisionSku: decisionSku
    decisionCapacity: decisionCapacity
    chatDeploymentName: chatDeploymentName
    chatModelName: chatModelName
    chatModelVersion: chatModelVersion
    chatSku: chatSku
    chatCapacity: chatCapacity
    planName: 'asp-ffn-labs'
    appServiceSku: appServiceSku
    signInIdentityName: 'id-ffn-labs-signin'
    developerPrincipalId: developerPrincipalId
    tags: sharedTags
  }
}

module lab01 '../samples/01-support-signal/infra/main.bicep' = if (contains(labs, '01')) {
  name: 'lab01-support-signal'
  scope: labsGroup
  params: {
    location: location
    webAppName: 'app-ffn-lab01-support-signal-${suffix}'
    projectName: 'proj-lab01-support-signal'
    foundryAccountName: platform.outputs.foundryAccountName
    modelDeploymentName: platform.outputs.chatDeploymentName
    planId: platform.outputs.planId
    alwaysOn: appServiceSku != 'F1'
    signInIdentityId: platform.outputs.signInIdentityId
    signInIdentityClientId: platform.outputs.signInIdentityClientId
    authClientId: authClientId
    allowedPrincipalIds: allowedPrincipalIds
  }
}

module lab02 '../samples/02-bid-review-queue/infra/main.bicep' = if (contains(labs, '02')) {
  name: 'lab02-bid-review'
  scope: labsGroup
  params: {
    location: location
    webAppName: 'app-ffn-lab02-bid-review-${suffix}'
    foundryAccountName: platform.outputs.foundryAccountName
    decisionDeploymentName: platform.outputs.decisionDeploymentName
    secondModelDeploymentName: platform.outputs.chatDeploymentName
    secondModelName: chatModelName
    planId: platform.outputs.planId
    alwaysOn: appServiceSku != 'F1'
    signInIdentityId: platform.outputs.signInIdentityId
    signInIdentityClientId: platform.outputs.signInIdentityClientId
    authClientId: authClientId
    allowedPrincipalIds: allowedPrincipalIds
  }
}

// Lab 003's agent uses the chat deployment, which samples/03-bid-clarification-desk/scripts/Publish-RfiAgent.ps1 names
// in each agent version; the template creates the project and the app's role, not the agent.
module lab03 '../samples/03-bid-clarification-desk/infra/main.bicep' = if (contains(labs, '03')) {
  name: 'lab03-bid-clarification'
  scope: labsGroup
  params: {
    location: location
    webAppName: 'app-ffn-lab03-bid-clarification-${suffix}'
    projectName: 'proj-lab03-bid-clarification'
    foundryAccountName: platform.outputs.foundryAccountName
    planId: platform.outputs.planId
    alwaysOn: appServiceSku != 'F1'
    signInIdentityId: platform.outputs.signInIdentityId
    signInIdentityClientId: platform.outputs.signInIdentityClientId
    authClientId: authClientId
    allowedPrincipalIds: allowedPrincipalIds
  }
}

// Lab 004's hosted agent is deployed from source code by samples/04-invoice-review-agent/scripts/Publish-InvoiceAgent.ps1,
// which also names the chat deployment; the template creates the project, the records' storage account and the roles.
module lab04 '../samples/04-invoice-review-agent/infra/main.bicep' = if (contains(labs, '04')) {
  name: 'lab04-invoice-review'
  scope: labsGroup
  params: {
    location: location
    webAppName: 'app-ffn-lab04-invoice-review-${suffix}'
    projectName: 'proj-lab04-invoice-review'
    foundryAccountName: platform.outputs.foundryAccountName
    storageAccountName: 'stffnlab04${suffix}'
    planId: platform.outputs.planId
    alwaysOn: appServiceSku != 'F1'
    signInIdentityId: platform.outputs.signInIdentityId
    signInIdentityClientId: platform.outputs.signInIdentityClientId
    authClientId: authClientId
    allowedPrincipalIds: allowedPrincipalIds
    developerPrincipalId: developerPrincipalId
  }
}

output resourceGroupName string = labsGroup.name
output foundryAccountName string = platform.outputs.foundryAccountName
output signInIdentityPrincipalId string = platform.outputs.signInIdentityPrincipalId
// Each module exists exactly when its lab is selected, so the guarded accesses below are never null.
output webApps array = concat(
  contains(labs, '01') ? [{ lab: '01', name: lab01!.outputs.webAppName, hostName: lab01!.outputs.hostName }] : [],
  contains(labs, '02') ? [{ lab: '02', name: lab02!.outputs.webAppName, hostName: lab02!.outputs.hostName }] : [],
  contains(labs, '03') ? [{ lab: '03', name: lab03!.outputs.webAppName, hostName: lab03!.outputs.hostName }] : [],
  contains(labs, '04') ? [{ lab: '04', name: lab04!.outputs.webAppName, hostName: lab04!.outputs.hostName }] : []
)
// Where Publish-RfiAgent.ps1 creates Lab 003's agent; empty when Lab 003 is not selected.
output lab03ProjectEndpoint string = contains(labs, '03') ? lab03!.outputs.projectEndpoint : ''
// Where Publish-InvoiceAgent.ps1 deploys Lab 004's agent and uploads its records; empty when Lab 004 is not selected.
output lab04ProjectEndpoint string = contains(labs, '04') ? lab04!.outputs.projectEndpoint : ''
output lab04RecordsContainerUrl string = contains(labs, '04') ? lab04!.outputs.recordsContainerUrl : ''
