# Automatic Azure deployment

GitHub Actions builds and tests every pull request to `main` and every push to `main`. The verification job also runs both Docker images against a fresh SQL Server container and checks MVC and API readiness. After Azure is connected, a passing `main` run publishes the same MVC and API images tested with Compose to Azure Container Registry (ACR), runs EF Core migrations against Azure SQL, and deploys the two images to Linux App Service. The workflow checks the API before deploying MVC and checks the MVC home page afterward.

The course slides *DotNet with Docker* (pp. 12 and 18–19) show how to publish an image to a registry so a server can pull it. This workflow automates that step for both application images. Docker Compose runs the stack on a development machine. App Service runs the two web containers in Azure, and Azure SQL holds the data.

## One-time Azure setup

1. Use the project’s ACR, Azure SQL database, and two Linux App Service apps configured for custom containers. Put both apps in the same resource group and configure port `8080` on each app. In a sidecar-enabled app, set the main container’s target port. For a classic custom-container app, set `WEBSITES_PORT=8080`. Set both apps to HTTPS Only. [App Service custom containers](https://learn.microsoft.com/en-us/azure/app-service/configure-custom-container?pivots=container-linux).
2. Configure each App Service app to pull from ACR with its managed identity. Grant `AcrPull` for a registry using registry RBAC or `Container Registry Repository Reader` for a registry using ABAC repository permissions. [ACR roles](https://learn.microsoft.com/en-us/azure/container-registry/container-registry-rbac-built-in-roles-overview).
3. Set `ConnectionStrings__BookingDatabase`, `Jwt__SigningKey`, and the four `IdentitySeed__Users__<index>__Password` API app settings to Key Vault references. Set the four `IdentitySeed__Users__<index>__Email` settings to distinct synthetic accounts as described in [Configure sign-in](../README.md#configure-sign-in). Grant the app identity access to these secrets. Give the runtime database principal read access to `ResourceCategories` and `__EFMigrationsHistory` for readiness and read and write access to the Identity tables for provisioning and credential verification. Give the runtime principal SELECT and INSERT on `dbo.Resources` and UPDATE on its `Name`, `CategoryId`, `Description`, and `IsRetired` columns for Admin catalog writes. Give it SELECT and INSERT on `dbo.Bookings` for requests and history. Admin approval and rejection also require `UPDATE (Status)` on `dbo.Bookings` for that same runtime principal. Verify resource creation, editing, retirement, and both booking decisions with the runtime account after deployment. Set `BookingApi__BaseUrl` on the MVC app to the API app’s HTTPS URL. Ensure the API app can reach Azure SQL and the MVC app can reach the API. [App Service Key Vault references](https://learn.microsoft.com/en-us/azure/app-service/app-service-key-vault-references).

   Set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` on the MVC app behind the App Service TLS proxy so ASP.NET Core recognizes HTTPS when it generates sign-in redirects and antiforgery cookies. [ASP.NET Core proxy configuration](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0#forward-the-scheme-for-linux-and-non-iis-reverse-proxies)
4. Create a Microsoft Entra deployment identity with a federated credential for the `main` branch. Set issuer `https://token.actions.githubusercontent.com`, audience `api://AzureADTokenExchange`, and the exact subject `repo:Gvxng@204773783/AzureFinalProject@1479864226:ref:refs/heads/main`. GitHub includes the owner and repository IDs because this repository was created after July 15, 2026. Give the identity `Website Contributor` scoped to each web app. Give it `Reader` scoped to ACR to read the registry configuration, plus `AcrPush` with registry RBAC or `Container Registry Repository Writer` with ABAC to publish images. [GitHub OIDC subject format](https://docs.github.com/en/actions/reference/security/oidc#immutable-subject-claims) · [ACR roles](https://learn.microsoft.com/en-us/azure/container-registry/container-registry-rbac-built-in-roles-overview).
5. Permit the API App Service outbound IPs on the Azure SQL server. The deployment job adds a firewall rule for its runner's IPv4 address during migration and removes it when the step exits. Give the GitHub identity SQL server read and firewall rule read, write, and delete permissions scoped to the project SQL server. The dedicated SQL migration principal supplies the database schema permissions. [Azure SQL network access](https://learn.microsoft.com/en-us/azure/azure-sql/database/network-access-controls-overview).

6. Create workspace-based Application Insights for the project. Set `APPLICATIONINSIGHTS_CONNECTION_STRING` on both App Service apps to that resource's connection string. Use the workspace Logs view to verify successful `AppRequests` from each app. [Enable Azure Monitor OpenTelemetry](https://learn.microsoft.com/en-us/azure/azure-monitor/app/opentelemetry-enable?tabs=aspnetcore)

## Resource write grants

Apply these grants in the project database as its owner before deploying a build that creates, edits, or retires resources. Replace `campus_booking_api` if the runtime principal has a different name. The automatic deployment uses a separate principal for EF Core migrations. Verify the grant using the API runtime principal as part of the rollout.

```sql
GRANT INSERT ON OBJECT::dbo.Resources TO [campus_booking_api];
GRANT UPDATE (Name, CategoryId, Description, IsRetired) ON OBJECT::dbo.Resources TO [campus_booking_api];
```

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
| `AZURE_SQL_SERVER_NAME` | Azure SQL logical server name in the project resource group |
| `AZURE_DEPLOY_RUNNER` | Optional label for a trusted x86-64 Linux deployment runner. The default is `ubuntu-latest`. A self-hosted runner needs Docker with its daemon running, Azure CLI, GitHub CLI, curl 7.84 or newer, and HTTPS access to GitHub Actions artifact storage. |

Add the **repository secret** `AZURE_SQL_MIGRATION_CONNECTION_STRING` with an encrypted Azure SQL connection string for a dedicated migration account that can apply the EF Core schema and reference-data changes. The API uses its own runtime credentials. The `.env` file and its local SQL Server password belong to Docker Compose.

Once these settings are in place, open **Actions → Build, test, and deploy to Azure → Run workflow** and select `main` to deploy the current release. Later pushes to `main` trigger deployment automatically. GitHub skips the deploy job while the required repository variables are missing. The job transfers the tested images using a one-day workflow artifact. Rerun the full workflow if the artifact has expired.

## Issue #7 student deployment

The project uses the Azure for Students subscription with its spending limit enabled. The shared Linux App Service plan is F1. Azure SQL uses the free offer with **Auto-pause** at the monthly limit. ACR Basic and eligible usage of other Microsoft services use student credits. The Log Analytics workspace daily ingestion cap is 0.1 GB. [Student credit limits](https://learn.microsoft.com/en-us/azure/cost-management-billing/manage/spending-limit) and [Azure SQL free offer](https://learn.microsoft.com/en-us/azure/azure-sql/database/free-offer)

| Resource | Project setup |
| --- | --- |
| Resource group | `rg-campus-booking` |
| Shared Linux plan | `plan-campus-booking` in West US |
| API and MVC | `app-campus-booking-api-4a9f` and `app-campus-booking-mvc-4a9f` |
| Registry and vault | `crcampusbooking4a9f` and `kv-campus-booking-4a9f` |
| Azure SQL | `CampusResourceBooking` on `sql-campus-booking-fr-4a9f` in France Central |
| Monitoring | `insights-campus-booking` and `logs-campus-booking`. Query `AppRequests` by `AppRoleName` for the two App Service names above. |

The hosted demo accounts are `member1@example.test`, `member2@example.test`, `admin1@example.test`, and `admin2@example.test`. Their passwords are in the project vault as `booking-member1-password`, `booking-member2-password`, `booking-admin1-password`, and `booking-admin2-password`. Authorized team members can retrieve them from Key Vault for the demo.

Both ACR repositories used tag `908881a33d98f6ae4aaff1a151ab20e36c430306` for the Compose rehearsal and the initial manual App Service deployment. The API digest begins `sha256:d8fc97aecad3`. The MVC digest begins `sha256:afb3ebae1c53`.

The dedicated SQL migration account applied four migrations, including the catalog seed. Startup Identity provisioning is a separate step. The API runtime account uses Key Vault credentials to seed the four accounts under the shared SQL lock, so the migration account needs no Identity passwords. Two containers running the published API image started together against Azure SQL with the restricted runtime account. Both reached `/health/ready` without restarting and authenticated both roles. Azure SQL contained four users and two assignments for each of the Member and Admin roles. The Compose rehearsal using the published tags also passed concurrent boot, authorization, booking approval, and database outage checks. [Branch CI evidence](https://github.com/Gvxng/AzureFinalProject/actions/runs/47260087106)

Both HTTPS endpoints passed. All six API Key Vault references showed Resolved. The API reported ready and listed all 20 seeded resources through its restricted database account. The Admin approved and rejected temporary requests through that same runtime account. Member and Admin each signed in through MVC and obtained access to their protected pages. The API also issued a valid JWT for each role and enforced role authorization. Application Insights recorded successful requests for both App Service names. To reproduce that check, run the following query from the project's Log Analytics workspace Logs view.

```kusto
AppRequests
| where TimeGenerated > ago(24h)
| summarize Requests = count(), Successful = countif(Success == true) by AppRoleName
```

[API readiness](https://app-campus-booking-api-4a9f.azurewebsites.net/health/ready) and [MVC sign-in](https://app-campus-booking-mvc-4a9f.azurewebsites.net/Account/Login)

The take-home lab supplies the resource-group, SQL firewall, migration, and deployed database verification sequence. *DotNet with Docker*, pp. 12 and 18–19, supplies the image publication workflow. Code First (03_-_Data_Driven_MVC_Applications.pdf, p. 37) shows EF Core saving changes in a SQL transaction. The API extends that principle by using an explicit transaction and a transaction-owned SQL application lock across the Identity seed writes.

## Verify and recover a release

Check the GitHub Actions run for the published tags, the migration result, and both HTTPS checks. The workflow checks for HTTP 200 and an exact `X-Booking-Build` header on the API readiness endpoint and the MVC home page. MVC also reports the build it reached through `X-Booking-Api-Build` so the workflow can verify that the two new builds are working together. The build identifier is compiled into each image during the Compose build. App Service may serve the previous container during rollout, so the workflow keeps polling until the expected build answers. On a deploy-only retry, the tag reflects the retry while the build identifier still reports the attempt that built and tested the images. [App Service container rollout](https://learn.microsoft.com/en-us/azure/app-service/configure-custom-container#troubleshoot-what-to-do-if-you-dont-see-the-updated-container)

In Application Insights, verify booking requests and Admin approval and rejection after deploying a build with booking telemetry. Use the Log Analytics workspace Logs view and look for the expected operation and outcome from each app involved in the flow. The API records domain outcomes, including lock retries, and MVC records the upstream HTTP status, `UpstreamUnavailable` when no response arrives, or `ValidationFailed` for a rejected form. [Application Insights structured logs](https://learn.microsoft.com/en-us/azure/azure-monitor/app/opentelemetry-add-modify#add-log-attributes)

```kusto
AppTraces
| where TimeGenerated > ago(24h)
| where isnotempty(tostring(Properties.BookingOperation))
| project TimeGenerated, AppRoleName, SeverityLevel,
    Operation = tostring(Properties.BookingOperation),
    Outcome = tostring(Properties.BookingOutcome),
    BookingId = tostring(Properties.BookingId)
| order by TimeGenerated desc
```

For Admin resource creation, editing, and retirement, use the same workspace table and inspect `Properties.ResourceOperation`, `Properties.ResourceOutcome`, and `Properties.ResourceId`. Create and edit a test resource on the deployed app, verify it in the Member catalog, then retire it and confirm it leaves the catalog.

If a deployment fails after publishing or updating one app, check the failed step and the App Service container logs. If both previously deployed images support the current database schema, you can select those ACR tags in each App Service app’s Deployment Center. A schema change needs its own recovery plan because rolling back images leaves the applied migrations in place.

If a runner is forcibly stopped during migration, check the project Azure SQL logical server under **Networking** after the run ends. Find the rule named `github-migration-<run-id>-<attempt>` for that completed or cancelled run. Remove that specific rule if it remains. Keep the API outbound rules and any migration rule for an active run. [Azure SQL firewall rules](https://learn.microsoft.com/en-us/azure/azure-sql/database/firewall-configure)
