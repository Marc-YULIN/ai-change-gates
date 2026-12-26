using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoomBooking;
using static BookingTests.BookingHost;

namespace BookingTests;

public sealed class Repro4
{
    [Fact]
    public async Task RepeatHasOneSuccess()
    {
        using var host = new BookingHost();
        using var client = host.As();
        await Create(client);
        for (int i = 0; i < 2; i++)
        {
            using var result = await client.PostAsync("/bookings/1/cancel", null);
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        }
        var entries = await host.As("north-admin").GetFromJsonAsync<AuditEntry[]>("/bookings/1/audit");
        Assert.Single(entries!, entry => entry.Outcome == "success");
    }
}
