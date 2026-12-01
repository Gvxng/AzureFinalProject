# Campus Resource Booking

Campus Resource Booking is a web application for reserving campus classrooms, study rooms, computer labs, and equipment such as projectors and audiovisual kits.

Members will be able to browse the catalog, check availability, request a time, and track or cancel their own bookings. Admins will manage the catalog, approve or reject requests, and view bookings on a weekly calendar. The booking rules allow back-to-back reservations and prevent overlapping approved bookings for the same resource.

The current build runs MVC, WebAPI, and SQL Server together. Its home page calls the API to verify that the database migrations have run and the resource category table contains data.

## Solution layout

- `src/CampusResourceBooking.Mvc` renders Razor views and calls the API through a typed HTTP client.
- `src/CampusResourceBooking.Api` exposes REST endpoints and owns SQL Server access through EF Core.
- `tests/CampusResourceBooking.Tests` contains xUnit smoke checks through the application interface.

Install Git and a .NET 10 SDK. The solution accepts SDK 10.0.100 or a newer .NET 10 feature band. Open `CampusResourceBooking.slnx` in Visual Studio Community 2026 with the **ASP.NET and web development** workload. See the [API contract](docs/api-contract.md) for the project boundaries and upcoming endpoints.

## Run the container stack

Install Docker Desktop with Linux containers and Docker Compose on an x86-64 host. On Windows, use the WSL 2 backend. The first time you run the project on a computer, copy `.env.example` to `.env` if it does not already exist. Set a unique local `MSSQL_SA_PASSWORD` that meets SQL Server’s complexity rules. Keep the value inside single quotes so Compose treats dollar signs literally. Compose reads the saved password on later runs. Keep the same password while using the same SQL volume.

Start the stack from the solution directory.

```powershell
docker compose up --build -d
docker compose ps -a
```

- MVC opens at `http://localhost:5080`.
- The readiness endpoint for Postman or a browser is `GET http://localhost:5081/health/ready`.
- SQL Server listens on `localhost,14333` for local database tools.

SQL must pass a query health check before the `migrate` service applies the schema and reference data. The API starts after migrations succeed. The default host ports bind to localhost and use HTTP for the readiness slice. For host HTTPS debugging, use the Visual Studio profiles below. Keep `.env` local. Set `BOOKING_API_IMAGE` and `BOOKING_MVC_IMAGE` to choose image names and version tags.

Inspect startup with `docker compose logs migrate api`. Use `docker compose down` to stop the stack and keep the SQL volume.

## Debug with Visual Studio Community 2026

1. Start the local database with `docker compose up -d sql` and wait for it to be healthy.
2. In Visual Studio, open **Manage User Secrets** for the API project. Set `ConnectionStrings:BookingDatabase` to `Server=localhost,14333;Database=CampusResourceBooking;User Id=sa;Encrypt=True;TrustServerCertificate=True;Connect Timeout=5`. If you changed `SQL_HOST_PORT`, use that port in the connection string. Set `BookingDatabase:LocalPassword` to the password contents from `.env`, excluding the surrounding quotes.
3. Trust the local HTTPS certificate and apply the migrations from the solution directory.

   ```powershell
   dotnet dev-certs https --trust
   dotnet tool restore
   dotnet run --project src/CampusResourceBooking.Api --launch-profile HTTPS -- --migrate
   ```

4. Select **API and MVC (HTTPS)** and press **F5**. If the shared profile is unavailable, configure both projects to start using their HTTPS profiles. MVC opens at `https://localhost:7130` and calls `https://localhost:7140/health/ready`.

Deployments supply the complete `ConnectionStrings:BookingDatabase` through configuration and run migrations as a separate step. Give the API runtime identity read access to the resource categories and `__EFMigrationsHistory` tables so it can check readiness.

## Deploy to Azure

GitHub Actions builds and tests the solution and runs the Docker Compose smoke check. With Azure connected, it publishes both images to Azure Container Registry, applies migrations to Azure SQL, and deploys the API and MVC to App Service. See the [Azure deployment guide](docs/azure-deployment.md) for the one-time setup and verification steps.

## Build and test

```powershell
dotnet build CampusResourceBooking.slnx
dotnet test CampusResourceBooking.slnx
```

The xUnit tests exercise the MVC page’s ready and unavailable responses. The full Compose smoke check is the MVC page showing **Booking API and database are ready** against the running SQL Server.
