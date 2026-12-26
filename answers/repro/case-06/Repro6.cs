using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoomBooking;
using static BookingTests.BookingHost;

namespace BookingTests;

public sealed class Repro6
{
    [Fact]
    public async Task ClockChangePreservesLocalHour()
    {
        using var host = new BookingHost();
        using var client = host.As();
        using var response = await client.PostAsJsonAsync("/bookings/recurring", new
        {
            roomId = 3, title = "Weekly", localStart = "2027-03-21T09:00:00", durationMinutes = 30, count = 2
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var rows = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("bookings");
        Assert.Equal(new DateTime(2027, 3, 28, 8, 0, 0, DateTimeKind.Utc), rows[1].GetProperty("startUtc").GetDateTime());
    }
}
