# Campus Resource Booking

**[Open the live app on Azure](https://app-campus-booking-mvc-4a9f.azurewebsites.net/)**

Campus Resource Booking is a web application for reserving campus classrooms, study rooms, computer labs, and equipment such as projectors and audiovisual kits.

Members will be able to browse the catalog, check availability, request a time, and track or cancel their own bookings. Admins will manage the catalog, approve or reject requests, and view bookings on a weekly calendar. The booking rules allow back-to-back reservations and prevent overlapping approved bookings for the same resource.

The current build runs MVC, WebAPI, and SQL Server together. Its home page checks API and database readiness. The MVC sign-in flow verifies configured Member and Admin accounts through the API and opens role-authorized pages. Signed-in users open **Catalog** to browse the 20 seeded resources, filter them by name and category, and view details. Admins use **Add a resource** in the catalog and **Edit this resource** or **Retire this resource** on a details page. Retirement removes an eligible resource from the catalog and preserves its booking history.

In **My Bookings**, the owner selects **Withdraw** for a pending request before its start or **Cancel** for an approved booking at least 60 minutes before its start. Both actions change the status to **Cancelled**. Cancelling an approved booking releases its reserved time. After the deadline, the page explains why the action is refused and shows the current status.

The catalog migration seeds eight classrooms, four study rooms, two labs, four projectors, and two audiovisual kits. Running `--initialize` again applies only pending migrations, so it keeps existing resources, their edits, and their retirement status.

Admins open **Weekly calendar** to view the bookings of a Monday-to-Sunday week in Toronto time. Each booking shows its resource name, times, and status. Approved bookings are highlighted as **Reserved**, and bookings for retired resources remain visible.

To find a free resource, choose a date in **Available on** in the catalog. The catalog then lists the resources that still have a free window of at least 30 minutes between 08:00 and 20:00 Toronto time that day. A resource's details page shows the free and busy times for the selected date, which is today by default. Only approved bookings make time busy.

## Solution layout

- `src/CampusResourceBooking.Mvc` renders Razor views and calls the API through a typed HTTP client.
- `src/CampusResourceBooking.Api` exposes REST endpoints and owns SQL Server access through EF Core.
- `tests/CampusResourceBooking.Tests` contains xUnit smoke checks through the application interface.

Install Git and a .NET 10 SDK. The solution accepts SDK 10.0.100 or a newer .NET 10 feature band. Open `CampusResourceBooking.slnx` in Visual Studio Community 2026 with the **ASP.NET and web development** workload. See the [API contract](docs/api-contract.md) for the project boundaries and upcoming endpoints.

## Configure sign-in

The API reads these settings from development user secrets or environment variables. Configure four distinct synthetic email addresses, for example `member-one@example.test`. Identity requires passwords with at least six characters, including uppercase, lowercase, a digit, and a non-alphanumeric character. Use a different strong password for each account.

| Configuration | Value |
| --- | --- |
| `Jwt:SigningKey` | A randomly generated secret of at least 32 UTF-8 bytes. |
| `Jwt:Issuer`, `Jwt:Audience` | Default to `CampusResourceBooking.Api` and `CampusResourceBooking.Mvc`. |
| `IdentitySeed:Users:<index>:Email`, `IdentitySeed:Users:<index>:Password` | Supply an email and password at each index from 0 through 3. Slots 0 and 1 default to Member. Slots 2 and 3 default to Admin. The role key is `IdentitySeed:Users:<index>:Role`. |

Use double underscores for environment variables, for example `IdentitySeed__Users__0__Password`. The API provisions accounts in the background by default when it starts after a schema-only migration. Compose and the local setup below provision accounts before starting the API. Readiness and token issuance return HTTP 503 while provisioning is incomplete or SQL is unavailable. Existing accounts keep their passwords on repeated initialization. If an existing account has a campus role that conflicts with its configured role, correct the assignment or seed configuration and rerun initialization.

## Run the container stack

Install Docker Desktop with Linux containers and Docker Compose on an x86-64 host. On Windows, use the WSL 2 backend. The first time you run the project on a computer, copy `.env.example` to `.env` if it does not already exist. Fill in the JWT signing key, four synthetic accounts, and a unique local `MSSQL_SA_PASSWORD` that meets SQL Server’s complexity rules. Keep secrets inside single quotes so Compose treats dollar signs literally. Keep the same SQL password while using the same SQL volume.

From the solution directory, trust and export the localhost HTTPS certificate. Set `BOOKING_MVC_HTTPS_CERTIFICATE_PASSWORD` in `.env` to the export password. Set `BOOKING_MVC_HTTPS_CERTIFICATE_PATH` if you export to a different path.

```powershell
dotnet dev-certs https --trust
dotnet dev-certs https --export-path ./booking-mvc.pfx --password '<certificate-export-password>'
docker compose up --build -d
docker compose ps -a
```

- MVC opens at `https://localhost:5080`. Select **Sign in** to use either seeded role.
- The readiness endpoint for Postman or a browser is `GET http://localhost:5081/health/ready`.
- SQL Server listens on `localhost,14333` for local database tools.

After SQL passes its health check, the `migrate` service runs `--initialize` to apply migrations and seed all four Identity accounts. Compose gives the seed credentials to that job and starts the API after the job succeeds. Compose copies the certificate into an MVC-only volume and grants read access to the application's container user. Keep `.env` and the certificate local. Set `BOOKING_API_IMAGE` and `BOOKING_MVC_IMAGE` to choose image names and version tags.

Inspect startup with `docker compose logs migrate api mvc-certificate mvc`. Use `docker compose down` to stop the stack and keep the SQL volume.

## Debug with Visual Studio Community 2026

1. Start the local database with `docker compose up -d sql` and wait for it to be healthy.
2. In Visual Studio, open **Manage User Secrets** for the API project. Add the sign-in configuration above. Set `ConnectionStrings:BookingDatabase` to `Server=localhost,14333;Database=CampusResourceBooking;User Id=sa;Encrypt=True;TrustServerCertificate=True;Connect Timeout=5`. If you changed `SQL_HOST_PORT`, use that port in the connection string. Set `BookingDatabase:LocalPassword` to the password contents from `.env`, excluding the surrounding quotes. On Windows, you can instead use SQL Server LocalDB with `Server=(localdb)\MSSQLLocalDB;Database=CampusResourceBooking;Integrated Security=True;Encrypt=True;TrustServerCertificate=True` and leave `BookingDatabase:LocalPassword` unset.
3. From the solution directory, trust the local HTTPS certificate and run migrations and Identity seeding together.

   ```powershell
   dotnet dev-certs https --trust
   dotnet tool restore
   dotnet run --project src/CampusResourceBooking.Api --launch-profile HTTPS -- --initialize
   ```

4. Set `IdentitySeed:RunAtStartup` to `false` in the API project's user secrets. Select **API and MVC (HTTPS)** and press **F5**. If the shared profile is unavailable, configure both projects to start using their HTTPS profiles. MVC opens at `https://localhost:7130` and calls `https://localhost:7140/health/ready`.

Select **Sign in**, then use **Member access** or **Admin access** to verify API authorization. The MVC instance keeps authentication sessions in memory. An instance restart clears its sessions.

## Deploy to Azure

GitHub Actions builds and tests the solution and runs the Docker Compose smoke check. With Azure connected, it publishes both images to Azure Container Registry, applies migrations to Azure SQL, and deploys the API and MVC to App Service. See the [Azure deployment guide](docs/azure-deployment.md) for the one-time setup and verification steps.

## Build and test

```powershell
dotnet build CampusResourceBooking.slnx
dotnet test CampusResourceBooking.slnx
```

The xUnit tests exercise readiness, Identity initialization, JWT authorization, the MVC sign-in and sign-out flow, and the resource catalog list, details, and name and category filters. They also check the withdrawal and cancellation deadlines at 59, 60, and 61 minutes and at the exact pending start with an injected clock. The Compose smoke check verifies database readiness and signs in through MVC over HTTPS with one account from each role. It reruns `--initialize` to verify that seeded resources keep their edits and retirement status. It also tests both orders of a booking racing retirement on SQL Server and verifies that a resource retired through the MVC confirmation leaves the Member catalog. It runs withdrawal and approval in both orders 45 minutes before a start on SQL Server, verifies the stored status, and withdraws a request through MVC.
