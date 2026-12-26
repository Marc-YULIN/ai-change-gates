using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoomBooking;
using static BookingTests.BookingHost;

namespace BookingTests;

public sealed class Repro3
{
    [Fact]
    public async Task SameStartSurvivesCursor()
    {
        using var host = new BookingHost();
        using var client = host.As();
        using var admin = host.As("north-admin");
        const string url = "/buildings/1/usage?from=2027-01-05T09:00:00Z&to=2027-01-05T10:00:00Z&pageSize=1";
        await Create(client);
        await Create(client, 2);
        var first = await admin.GetFromJsonAsync<JsonElement>(url);
        var after = Uri.EscapeDataString(first.GetProperty("nextCursor").GetString()!);
        var second = await admin.GetFromJsonAsync<JsonElement>(url + "&cursor=" + after);
        Assert.Single(second.GetProperty("items").EnumerateArray());
        Assert.Equal(2, second.GetProperty("items")[0].GetProperty("id").GetInt32());
    }
}
