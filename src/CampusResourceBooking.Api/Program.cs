using CampusResourceBooking.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

var migrate = args is ["--migrate"];
var builder = WebApplication.CreateBuilder(migrate ? [] : args);
var connectionString = builder.Configuration.GetConnectionString("BookingDatabase");
var localPassword = builder.Configuration["BookingDatabase:LocalPassword"];
var connectTimeoutSeconds = builder.Configuration.GetValue<int?>("BookingDatabase:ConnectTimeoutSeconds");
if (!string.IsNullOrWhiteSpace(connectionString) &&
    (localPassword is { Length: > 0 } || connectTimeoutSeconds.HasValue))
{
    var sqlConnection = new SqlConnectionStringBuilder(connectionString);
    if (localPassword is { Length: > 0 })
    {
        sqlConnection.Password = localPassword;
    }

    if (connectTimeoutSeconds is int seconds)
    {
        sqlConnection.ConnectTimeout = seconds;
    }

    connectionString = sqlConnection.ConnectionString;
}

builder.Services.AddControllers();
builder.Services.AddDbContext<BookingDbContext>(options => options.UseSqlServer(connectionString));
builder.Services.AddHealthChecks().AddCheck<DatabaseReadinessCheck>("booking-database");

var app = builder.Build();
if (migrate)
{
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException("Configure ConnectionStrings:BookingDatabase before running migrations.");
    }

    await using var scope = app.Services.CreateAsyncScope();
    var database = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
    await database.Database.MigrateAsync();
    return;
}

app.MapControllers();
app.Run();
