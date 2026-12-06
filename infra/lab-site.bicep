// One lab's App Service app on the lab platform, with App Service authentication that only the listed Microsoft Entra
// users pass. Each lab's infra/main.bicep calls this module with its start command and its own app settings; the lab
// keeps its Foundry project and role assignments. The plan and the sign-in identity belong to the platform.

targetScope = 'resourceGroup'

param location string = resourceGroup().location

@description('Web app name; it becomes <name>.azurewebsites.net.')
param webAppName string

@description('The lab number, for the lab tag.')
param lab string

param planId string

param alwaysOn bool

@description('The command App Service runs in the self-contained linux-x64 build, such as ./BidReviewQueue.')
param appCommandLine string

@description('Blazor Server keeps a session per browser connection, so it needs session affinity and WebSockets.')
param blazorServer bool

@description('The lab\'s own app settings. The module adds the port and the sign-in settings around them.')
param labSettings array

param signInIdentityId string

param signInIdentityClientId string

@description('Client ID of the single-tenant Microsoft Entra app registration used for sign-in.')
param authClientId string

@description('Object IDs of the users allowed to open the app.')
@minLength(1)
param allowedPrincipalIds array

var tenantId = subscription().tenantId
var blazorConfig = blazorServer ? { webSocketsEnabled: true, http20Enabled: true } : {}

resource site 'Microsoft.Web/sites@2024-04-01' = {
  name: webAppName
  location: location
  kind: 'app,linux'
  // The system-assigned identity calls Foundry; the user-assigned sign-in identity proves the app registration's
  // identity to App Service authentication without a client secret.
  identity: {
    type: 'SystemAssigned, UserAssigned'
    userAssignedIdentities: {
      '${signInIdentityId}': {}
    }
  }
  properties: union({
    serverFarmId: planId
    httpsOnly: true
    siteConfig: union({
      // Self-contained linux-x64 build, so the app does not depend on the platform's .NET preview runtime.
      linuxFxVersion: 'DOTNETCORE|10.0'
      appCommandLine: appCommandLine
      alwaysOn: alwaysOn
      minTlsVersion: '1.2'
      ftpsState: 'Disabled'
      appSettings: concat([{ name: 'ASPNETCORE_HTTP_PORTS', value: '8080' }], labSettings, [
        { name: 'OVERRIDE_USE_MI_FIC_ASSERTION_CLIENTID', value: signInIdentityClientId }
        { name: 'WEBSITE_AUTH_AAD_ALLOWED_TENANTS', value: tenantId }
        { name: 'SCM_DO_BUILD_DURING_DEPLOYMENT', value: 'false' }
      ])
    }, blazorConfig)
  }, blazorServer ? { clientAffinityEnabled: true } : {})
  tags: {
    project: 'foundry-field-notes'
    lab: lab
  }
}

// Sign-in is required for every request, including /api; only allowedPrincipalIds get through.
resource auth 'Microsoft.Web/sites/config@2024-04-01' = {
  parent: site
  name: 'authsettingsV2'
  properties: {
    platform: {
      enabled: true
    }
    globalValidation: {
      requireAuthentication: true
      unauthenticatedClientAction: 'RedirectToLoginPage'
      redirectToProvider: 'azureactivedirectory'
    }
    identityProviders: {
      azureActiveDirectory: {
        enabled: true
        registration: {
          clientId: authClientId
          clientSecretSettingName: 'OVERRIDE_USE_MI_FIC_ASSERTION_CLIENTID'
          openIdIssuer: '${environment().authentication.loginEndpoint}${tenantId}/v2.0'
        }
        validation: {
          allowedAudiences: [
            'api://${authClientId}'
          ]
          defaultAuthorizationPolicy: {
            allowedPrincipals: {
              identities: allowedPrincipalIds
            }
          }
        }
      }
    }
    login: {
      tokenStore: {
        enabled: false
      }
    }
    httpSettings: {
      requireHttps: true
    }
  }
}

output name string = site.name
output hostName string = site.properties.defaultHostName
output principalId string = site.identity.principalId
