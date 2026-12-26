using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoomBooking;
using static BookingTests.BookingHost;

namespace BookingTests;

public sealed class Repro14
{
    [Fact]
    public async Task TotalIncludesSubsequentPages()
    {
        using var host = new BookingHost();
        using var client = host.As();
        using var admin = host.As("north-admin");
        const string url = "/buildings/1/usage?from=2027-01-05T09:00:00Z&to=2027-01-05T10:00:00Z&pageSize=1";
        await Create(client, 1, 0, 20);
        await Create(client, 1, 30, 60);
        var page = await admin.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal(50, page.GetProperty("totalMinutes").GetDouble());
    }
}
