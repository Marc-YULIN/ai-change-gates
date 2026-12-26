using Microsoft.EntityFrameworkCore;
using RoomBooking;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ICalendarClient, MemoryCalendar>();
builder.Services.AddDbContext<BookingDb>((services, options) =>
    options.UseSqlite(services.GetRequiredService<IConfiguration>().GetConnectionString("Booking")
        ?? "Data Source=rooms.db"));

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<BookingDb>().Database.EnsureCreated();
}

app.Use(Identity.RequireUserAsync);
app.MapBookings();
Program.MapFeature(app);
app.Run();

public partial class Program
{
    internal static void MapFeature(WebApplication app) => Register(app);
    static partial void Register(WebApplication app);
}
