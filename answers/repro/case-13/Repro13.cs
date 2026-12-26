using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoomBooking;
using static BookingTests.BookingHost;

namespace BookingTests;

public sealed class Repro13
{
    [Fact]
    public async Task HistoryFailureRollsBackStatus()
    {
        using var host = new BookingHost();
        using var client = host.As();
        await Create(client);
        await host.WithDb(db => db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER prevent_history BEFORE INSERT ON AuditEntries BEGIN SELECT RAISE(ABORT, 'no history'); END;"));
        using var response = await client.PostAsync("/bookings/1/cancel", null);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        await host.WithDb(async db =>
        {
            Assert.Equal("active", (await db.Bookings.SingleAsync()).Status);
            Assert.Empty(await db.AuditEntries.ToListAsync());
        });
    }
}
