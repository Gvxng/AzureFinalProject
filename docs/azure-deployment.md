# Automatic Azure deployment

GitHub Actions builds and tests every pull request to `main` and every push to `main`. The verification job also runs both Docker images against a fresh SQL Server container and checks MVC and API readiness. After Azure is connected, a passing `main` run publishes the MVC and API images to Azure Container Registry (ACR), runs EF Core migrations against Azure SQL, and deploys the two images to Linux App Service. The workflow checks the API before deploying MVC and checks the MVC home page afterward.

The course slides *DotNet with Docker* (pp. 12 and 18–19) show how to publish an image to a registry so a server can pull it. This workflow automates that step for both application images. Docker Compose runs the stack on a development machine. App Service runs the two web containers in Azure, and Azure SQL holds the data.

## One-time Azure setup

1. Use the project’s ACR, Azure SQL database, and two Linux App Service apps configured for custom containers. Put both apps in the same resource group and configure port `8080` on each app. In a sidecar-enabled app, set the main container’s target port. For a classic custom-container app, set `WEBSITES_PORT=8080`. Set both apps to HTTPS Only. [App Service custom containers](https://learn.microsoft.com/en-us/azure/app-service/configure-custom-container?pivots=container-linux).
2. Configure each App Service app to pull from ACR with its managed identity. Grant `AcrPull` for a registry using registry RBAC or `Container Registry Repository Reader` for a registry using ABAC repository permissions. [ACR roles](https://learn.microsoft.com/en-us/azure/container-registry/container-registry-rbac-built-in-roles-overview).
3. Set `ConnectionStrings__BookingDatabase`, `Jwt__SigningKey`, and the four `IdentitySeed__Users__<index>__Password` API app settings to Key Vault references. Set the four `IdentitySeed__Users__<index>__Email` settings to distinct synthetic accounts as described in [Configure sign-in](../README.md#configure-sign-in). Grant the app identity access to these secrets. Give the runtime database principal read access to `ResourceCategories` and `__EFMigrationsHistory` for readiness and read and write access to the Identity tables for provisioning and credential verification. After the booking migration, the runtime principal also needs SELECT on Resources and SELECT and INSERT on Bookings for request submission and history. Admin approval and rejection also require `UPDATE (Status)` on `dbo.Bookings` for that same runtime principal. Verify both decisions with the runtime account after deployment. Set `BookingApi__BaseUrl` on the MVC app to the API app’s HTTPS URL. Ensure the API app can reach Azure SQL and the MVC app can reach the API. [App Service Key Vault references](https://learn.microsoft.com/en-us/azure/app-service/app-service-key-vault-references).

   Set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` on the MVC app behind the App Service TLS proxy so ASP.NET Core recognizes HTTPS when it generates sign-in redirects and antiforgery cookies. [ASP.NET Core proxy configuration](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0#forward-the-scheme-for-linux-and-non-iis-reverse-proxies)
4. Create a Microsoft Entra deployment identity with a federated credential for the `main` branch. Set issuer `https://token.actions.githubusercontent.com`, audience `api://AzureADTokenExchange`, and the exact subject `repo:Gvxng@204773783/AzureFinalProject@1479864226:ref:refs/heads/main`. GitHub includes the owner and repository IDs because this repository was created after July 15, 2026. Give the identity `Website Contributor` scoped to each web app. Give it `Reader` scoped to ACR to read the registry configuration, plus `AcrPush` with registry RBAC or `Container Registry Repository Writer` with ABAC to publish images. [GitHub OIDC subject format](https://docs.github.com/en/actions/reference/security/oidc#immutable-subject-claims) · [ACR roles](https://learn.microsoft.com/en-us/azure/container-registry/container-registry-rbac-built-in-roles-overview).
5. Give the deployment runner network access to ACR, both App Service health endpoints, and Azure SQL. For Azure SQL behind a private endpoint or an IP allowlist, use a trusted Linux runner on an approved network. Ensure the runner has access to the Linux Docker daemon and has Azure CLI, GitHub CLI, `curl`, and `jq` installed. [Azure SQL network access](https://learn.microsoft.com/en-us/azure/azure-sql/database/network-access-controls-overview).

## GitHub repository settings

Open **Settings → Secrets and variables → Actions**. Add these repository variables with the names of the actual Azure resources and the IDs of the deployment identity.

| Variable | Value |
| --- | --- |
| `AZURE_CLIENT_ID` | Client ID of the federated deployment identity |
| `AZURE_TENANT_ID` | Microsoft Entra tenant ID |
| `AZURE_SUBSCRIPTION_ID` | Azure subscription ID |
| `AZURE_RESOURCE_GROUP` | Resource group containing both App Service apps |
| `AZURE_ACR_NAME` | ACR resource name |
| `AZURE_ACR_RESOURCE_GROUP` | Set this if ACR is in a different resource group from the web apps. |
| `AZURE_API_APP_NAME` | API App Service name |
| `AZURE_MVC_APP_NAME` | MVC App Service name |
| `AZURE_DEPLOY_RUNNER` | Optional label for a trusted Linux deployment runner. The default is `ubuntu-latest`. |

Add the **repository secret** `AZURE_SQL_MIGRATION_CONNECTION_STRING` with an encrypted Azure SQL connection string for a dedicated migration account that can apply the EF Core schema and reference-data changes. The API uses its own runtime credentials. The `.env` file and its local SQL Server password belong to Docker Compose.

Once these settings are in place, open **Actions → Build, test, and deploy to Azure → Run workflow** and select `main` for the first release. Later pushes to `main` trigger deployment automatically. GitHub skips the deploy job while the required repository variables are missing.

## Verify and recover a release

Check the GitHub Actions run for the two published image tags, successful migration, and both HTTPS checks. Open `/health/ready` on the API and the MVC home page to confirm the app is reachable. Each image tag includes the commit SHA, workflow run ID, and attempt so you can match it to the deployment.

If a deployment fails after publishing or updating one app, check the failed step and the App Service container logs. If both previously deployed images support the current database schema, you can select those ACR tags in each App Service app’s Deployment Center. A schema change needs its own recovery plan because rolling back images leaves the applied migrations in place.
