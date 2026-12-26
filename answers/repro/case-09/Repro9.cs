using System.Net;

namespace BookingTests;

public sealed class Repro9
{
    [Fact]
    public async Task TimestampWithAnotherOffsetIsRejected()
    {
        using var host = new BookingHost();
        using var admin = host.As("north-admin");
        using var response = await admin.GetAsync(
            "/buildings/1/usage?from=2027-01-05T09:00:00-05:00&to=2027-01-05T15:00:00Z&pageSize=20");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
