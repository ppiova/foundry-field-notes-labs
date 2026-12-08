// Lab 004 on the lab platform (infra/main.bicep): a Foundry project for the hosted agent, a storage account that holds
// the synthetic purchasing records, and the App Service app that only the listed Microsoft Entra users can open. The
// platform owns the Foundry resource, the model deployments, the App Service plan and the sign-in identity; this
// template neither creates nor changes them.
//
// The hosted agent itself is not an Azure Resource Manager resource. Publish-InvoiceAgent.ps1 deploys it from source
// code after this deployment, uploads the records and grants the agent's own identity read access to them. The app
// calls the agent endpoint with its system-assigned managed identity, which gets Foundry Agent Consumer on this
// project only.

targetScope = 'resourceGroup'

param location string = resourceGroup().location

@description('Web app name; it becomes <name>.azurewebsites.net.')
param webAppName string

@description('Foundry project that holds the hosted agent.')
param projectName string

@description('The platform\'s Foundry resource.')
param foundryAccountName string

@description('Storage account for the purchasing records: 3 to 24 lowercase letters and digits, globally unique.')
@minLength(3)
@maxLength(24)
param storageAccountName string

@description('Hosted agent the app calls. Publish-InvoiceAgent.ps1 creates it with this name.')
param agentName string = 'invoice-reviewer'

param planId string

param alwaysOn bool

param signInIdentityId string

param signInIdentityClientId string

@description('Client ID of the single-tenant Microsoft Entra app registration used for sign-in.')
param authClientId string

@description('Object IDs of the users allowed to open the app.')
@minLength(1)
param allowedPrincipalIds array

@description('Optional user object ID that gets Foundry Project Manager on this project, to deploy the hosted agent, and Storage Blob Data Contributor on the storage account, to upload the records.')
param developerPrincipalId string = ''

var tags = {
  project: 'foundry-field-notes'
  lab: '04'
}
var recordsContainerName = 'purchasing'

resource foundry 'Microsoft.CognitiveServices/accounts@2025-06-01' existing = {
  name: foundryAccountName
}

// Projects isolate agents and their identities, so Lab 004's hosted agent stays apart from other labs.
resource project 'Microsoft.CognitiveServices/accounts/projects@2025-06-01' = {
  parent: foundry
  name: projectName
  location: location
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    displayName: 'Lab 004 Invoice Review Agent'
    description: 'Lab 004: a hosted agent, deployed from source code, proposes pay or hold for synthetic invoices.'
  }
  tags: tags
}
// The platform sets the Foundry resource's custom subdomain to its name.
var projectEndpoint = 'https://${foundryAccountName}.services.ai.azure.com/api/projects/${projectName}'

// The agent reads the records with its own Microsoft Entra identity, so the account accepts Entra tokens only: no
// shared keys and no anonymous access. Under 1 MB of synthetic JSON and Markdown.
resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: storageAccountName
  location: location
  kind: 'StorageV2'
  sku: {
    name: 'Standard_LRS'
  }
  properties: {
    accessTier: 'Hot'
    allowBlobPublicAccess: false
    allowSharedKeyAccess: false
    defaultToOAuthAuthentication: true
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
  }
  tags: tags
}

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: storage
  name: 'default'
}

resource recordsContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: recordsContainerName
  properties: {
    publicAccess: 'None'
  }
}

// The web app and its sign-in, shared by every lab (infra/lab-site.bicep).
module site '../../../infra/lab-site.bicep' = {
  name: '${webAppName}-site'
  params: {
    location: location
    webAppName: webAppName
    lab: '04'
    planId: planId
    alwaysOn: alwaysOn
    appCommandLine: './InvoiceDesk'
    blazorServer: true
    labSettings: [
      { name: 'INVOICE_AGENT_ENDPOINT', value: '${projectEndpoint}/agents/${agentName}/endpoint/protocols/invocations' }
      { name: 'INVOICE_AGENT_CREDENTIAL', value: 'managed-identity' }
    ]
    signInIdentityId: signInIdentityId
    signInIdentityClientId: signInIdentityClientId
    authClientId: authClientId
    allowedPrincipalIds: allowedPrincipalIds
  }
  dependsOn: [project]
}

// Foundry Agent Consumer: the least-privilege role to call agent endpoints. It can't create or change agents. Scoped to
// this project, which holds only the invoice agent, because an agent-scope assignment needs the agent to exist first.
var agentConsumerRoleId = 'eed3b665-ab3a-47b6-8f48-c9382fb1dad6'
resource agentConsumer 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(project.id, resourceId('Microsoft.Web/sites', webAppName), agentConsumerRoleId)
  scope: project
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', agentConsumerRoleId)
    principalId: site.outputs.principalId
    principalType: 'ServicePrincipal'
  }
}

// Foundry Project Manager on this project only: deploying a hosted agent needs it, as the source-code deployment guide
// states. The platform's Foundry User on the resource is not enough.
var projectManagerRoleId = 'eadc314b-1a2d-4efa-be10-5d325db5065e'
resource developerProjectManager 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(developerPrincipalId)) {
  name: guid(project.id, developerPrincipalId, projectManagerRoleId)
  scope: project
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', projectManagerRoleId)
    principalId: developerPrincipalId
    principalType: 'User'
  }
}

// Storage Blob Data Contributor on the records container, so the deploying account can upload the records without a
// shared key. The agent's identity gets Storage Blob Data Reader from Publish-InvoiceAgent.ps1, after the agent exists.
var blobContributorRoleId = 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'
resource developerBlobContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(developerPrincipalId)) {
  name: guid(recordsContainer.id, developerPrincipalId, blobContributorRoleId)
  scope: recordsContainer
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobContributorRoleId)
    principalId: developerPrincipalId
    principalType: 'User'
  }
}

output webAppName string = site.outputs.name
output hostName string = site.outputs.hostName
output projectEndpoint string = projectEndpoint
output recordsContainerUrl string = '${storage.properties.primaryEndpoints.blob}${recordsContainerName}'
output storageAccountId string = storage.id
