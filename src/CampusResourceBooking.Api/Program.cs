using Azure.Monitor.OpenTelemetry.AspNetCore;
using OpenTelemetry.Resources;
using System.Security.Claims;
using System.Text;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Services;
using CampusResourceBooking.Api.Validation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

var databaseCommand = args is ["--migrate"] or ["--initialize"] ? args[0] : null;
var builder = WebApplication.CreateBuilder(databaseCommand is null ? args : []);

if (databaseCommand is null &&
    builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"] is { Length: > 0 } insights)
{
    builder.Services.AddOpenTelemetry()
        .ConfigureResource(resource => resource.AddService("campus-booking-api"))
        .UseAzureMonitor(options =>
        {
            options.ConnectionString = insights;
            options.EnableLiveMetrics = false;
        });
}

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

builder.Services.AddControllers(options =>
    options.ModelMetadataDetailsProviders.Add(new SystemTextJsonValidationMetadataProvider()))
    .ConfigureApiBehaviorOptions(options =>
    {
        var createResponse = options.InvalidModelStateResponseFactory;
        options.InvalidModelStateResponseFactory = context =>
            JsonValidationErrors.UseFieldNames(context, createResponse(context));
    });
builder.Services.AddDbContext<BookingDbContext>(options => options.UseSqlServer(connectionString));
builder.Services.AddHealthChecks().AddCheck<DatabaseReadinessCheck>("booking-database");
builder.Services.AddIdentityCore<IdentityUser>(options => options.User.RequireUniqueEmail = true)
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<BookingDbContext>()
    .AddSignInManager();
builder.Services.Configure<IdentitySeedOptions>(builder.Configuration.GetSection(IdentitySeedOptions.SectionName));
builder.Services.AddScoped<IdentityInitializer>();
builder.Services.AddScoped<BookingService>();
builder.Services.AddScoped<BookingReviewService>();
builder.Services.AddScoped<ResourceAvailabilityService>();
builder.Services.AddScoped<BookingCalendarService>();
builder.Services.AddScoped<ResourceWriteService>();
builder.Services.AddSingleton<IdentityInitializationService>();
builder.Services.AddHostedService(services => services.GetRequiredService<IdentityInitializationService>());

builder.Services.AddOptions<JwtOptions>().BindConfiguration(JwtOptions.SectionName)
    .Validate(options => !string.IsNullOrWhiteSpace(options.Issuer) &&
        !string.IsNullOrWhiteSpace(options.Audience) && !string.IsNullOrWhiteSpace(options.SigningKey) &&
        Encoding.UTF8.GetByteCount(options.SigningKey) >= 32,
        "Configure Jwt:Issuer, Jwt:Audience, and Jwt:SigningKey (at least 32 UTF-8 bytes).");
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((bearer, jwt) =>
    {
        bearer.MapInboundClaims = false;
        bearer.IncludeErrorDetails = false;
        bearer.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = JwtTokenService.SigningKey(jwt.Value),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidateIssuer = true,
            ValidIssuer = jwt.Value.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Value.Audience,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero,
            RoleClaimType = ClaimTypes.Role
        };

        // Keep the 401 and 403 statuses, but answer with Problem Details like the other API errors.
        bearer.Events = new JwtBearerEvents
        {
            OnChallenge = context =>
            {
                context.HandleResponse();
                context.Response.Headers.WWWAuthenticate = JwtBearerDefaults.AuthenticationScheme;
                return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized,
                    title: "Sign in to access this resource.").ExecuteAsync(context.HttpContext);
            },
            OnForbidden = context => TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden,
                title: "Your account is not allowed to perform this action.").ExecuteAsync(context.HttpContext)
        };
    });
builder.Services.AddAuthorization();

var app = builder.Build();
if (databaseCommand is not null)
{
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException("Configure ConnectionStrings:BookingDatabase before running migrations.");
    }

    await using var scope = app.Services.CreateAsyncScope();
    var database = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
    await database.Database.MigrateAsync();
    if (databaseCommand == "--initialize")
    {
        await scope.ServiceProvider.GetRequiredService<IdentityInitializer>().InitializeAsync();
    }

    return;
}

_ = app.Services.GetRequiredService<IOptions<JwtOptions>>().Value;

app.UseExceptionHandler(handler => handler.Run(context =>
    TypedResults.Problem(statusCode: StatusCodes.Status500InternalServerError).ExecuteAsync(context)));
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();
