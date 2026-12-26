using System.Net;
using System.Net.Http.Json;

namespace BookingTests;

public sealed class Repro15
{
    [Fact]
    public async Task MissingRoomIsMalformedInput()
    {
        using var host = new BookingHost();
        using var client = host.As();
        using var response = await client.PostAsJsonAsync("/bookings/recurring",
            new { title = "Standup", localStart = "2027-03-21T09:00:00", durationMinutes = 30, count = 3 });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
