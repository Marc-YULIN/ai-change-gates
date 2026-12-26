using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoomBooking;
using static BookingTests.BookingHost;

namespace BookingTests;

public sealed class Repro11
{
    [Fact]
    public async Task AdminCannotReleaseAcrossBuildings()
    {
        using var host = new BookingHost();
        using var client = host.As();
        await Create(client);
        using var response = await host.As("west-admin").PostAsync("/bookings/1/cancel", null);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await host.WithDb(async db => Assert.Equal("denied", (await db.AuditEntries.SingleAsync()).Outcome));
    }
}
