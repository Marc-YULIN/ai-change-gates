using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoomBooking;
using static BookingTests.BookingHost;

namespace BookingTests;

public sealed class Repro12
{
    [Fact]
    public async Task SpringGapRejectsWholeSeries()
    {
        using var host = new BookingHost();
        using var client = host.As();
        using var response = await client.PostAsJsonAsync("/bookings/recurring", new
        {
            roomId = 3, title = "Weekly", localStart = "2027-03-21T01:15:00", durationMinutes = 30, count = 2
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        await host.WithDb(async db => Assert.False(await db.Bookings.AnyAsync()));
    }
}
