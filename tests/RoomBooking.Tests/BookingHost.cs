using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using RoomBooking;

namespace BookingTests;

public sealed class BookingHost(ICalendarClient? calendar = null) : WebApplicationFactory<Program>
{
    private readonly string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.db");
    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    public static DateTime Start => new(2027, 1, 5, 9, 0, 0, DateTimeKind.Utc);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Booking", $"Data Source={path};Pooling=False");
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            if (calendar != null)
            {
                services.AddSingleton(calendar);
            }
        });
    }

    public HttpClient As(string actor = "alex")
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", actor);
        return client;
    }

    public static Task<HttpResponseMessage> Post(HttpClient client, int room = 1, int start = 0, int end = 60,
        string title = "Planning") =>
        client.PostAsJsonAsync("/bookings", new CreateBooking(room, title, Start.AddMinutes(start), Start.AddMinutes(end)));

    public static async Task<JsonElement> Create(HttpClient client, int room = 1, int start = 0, int end = 60)
    {
        using var response = await Post(client, room, start, end);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public async Task WithDb(Func<BookingDb, Task> action)
    {
        using var scope = Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<BookingDb>());
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            File.Delete(path);
        }
    }
}
