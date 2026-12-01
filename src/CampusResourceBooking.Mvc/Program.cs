using CampusResourceBooking.Mvc.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllersWithViews();
builder.Services.AddHttpClient("BookingApi", client =>
{
    var baseUrl = builder.Configuration["BookingApi:BaseUrl"] ?? "https://localhost:7140";
    client.BaseAddress = new Uri(baseUrl, UriKind.Absolute);
    client.Timeout = TimeSpan.FromSeconds(5);
}).AddTypedClient<BookingApiClient>();

var app = builder.Build();
app.UseStaticFiles();
app.MapDefaultControllerRoute();
app.Run();
