using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoomBooking;
using static BookingTests.BookingHost;

namespace BookingTests;

public sealed class Repro1
{
    [Fact]
    public async Task LaterConflictLeavesOnlyOriginal()
    {
        using var host = new BookingHost();
        using var client = host.As();
        await Create(client, 3);
        using var response = await client.PostAsJsonAsync("/bookings/recurring", new
        {
            roomId = 3, title = "Weekly", localStart = "2026-12-29T09:00:00", durationMinutes = 30, count = 2
        });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var dates = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("conflictDates");
        Assert.Equal("2027-01-05", dates[0].GetString());
        await host.WithDb(async db => Assert.Equal(1, await db.Bookings.CountAsync()));
    }
}
