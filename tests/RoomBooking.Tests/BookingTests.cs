using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoomBooking;
using static BookingTests.BookingHost;

namespace BookingTests;

public sealed class BookingTests
{
    [Fact]
    public async Task SeedMatchesTheBuildings()
    {
        using var host = new BookingHost();
        await host.WithDb(async db =>
        {
            Assert.Equal(["Asia/Taipei", "Europe/London"],
                await db.Buildings.OrderBy(b => b.Id).Select(b => b.TimeZoneId).ToArrayAsync());
            for (int id = 1; id <= 2; id++)
            {
                Assert.Equal(2, await db.Rooms.CountAsync(r => r.BuildingId == id));
                Assert.Equal(1, await db.BuildingAdmins.CountAsync(a => a.BuildingId == id));
            }
        });
    }

    [Fact]
    public async Task IdentityRequiredOnEveryRoute()
    {
        using var host = new BookingHost();
        using var client = host.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(client)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/bookings/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/rooms/1/bookings")).StatusCode);
    }

    [Fact]
    public async Task CreationReturnsStoredDetailsAndLocation()
    {
        using var host = new BookingHost();
        using var client = host.As();
        using var response = await Post(client);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("/bookings/1", response.Headers.Location?.OriginalString);
        var booking = await client.GetFromJsonAsync<Booking>(response.Headers.Location);
        Assert.NotNull(booking);
        Assert.Equal("alex", booking.OwnerId);
        Assert.Equal("Planning", booking.Title);
        Assert.Equal("active", booking.Status);
        Assert.Equal(Start, booking.StartUtc);
        Assert.Equal(Start.AddHours(1), booking.EndUtc);
        Assert.Equal(host.Clock.GetUtcNow().UtcDateTime, booking.CreatedUtc);
        Assert.Equal(DateTimeKind.Utc, booking.CreatedUtc.Kind);
    }

    [Theory]
    [InlineData(0, 60)]
    [InlineData(-10, 10)]
    [InlineData(30, 90)]
    [InlineData(10, 40)]
    [InlineData(-1, 61)]
    public async Task RejectsIntersections(int start, int end)
    {
        using var host = new BookingHost();
        await Create(host.As());
        using var response = await Post(host.As("tom"), 1, start, end);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task AllowsBothNeighborsAndAnotherRoom()
    {
        using var host = new BookingHost();
        using var client = host.As();
        await Create(client);
        await Create(client, 1, -60, 0);
        await Create(client, 1, 60, 120);
        await Create(client, 2);
    }

    [Theory]
    [InlineData(0, 0, "Prep")]
    [InlineData(50, 10, "Prep")]
    [InlineData(0, 10, " ")]
    public async Task RejectsInvalidInput(int start, int end, string title)
    {
        using var host = new BookingHost();
        using var response = await Post(host.As(), 1, start, end, title);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UnknownResourcesReturnNotFound()
    {
        using var host = new BookingHost();
        using var client = host.As();
        Assert.Equal(HttpStatusCode.NotFound, (await Post(client, 80)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/bookings/80")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Schedule(80))).StatusCode);
    }

    [Theory]
    [InlineData("alex", HttpStatusCode.OK)]
    [InlineData("north-admin", HttpStatusCode.OK)]
    [InlineData("west-admin", HttpStatusCode.NotFound)]
    [InlineData("kim", HttpStatusCode.NotFound)]
    public async Task DetailsRespectBuildingScope(string actor, HttpStatusCode expected)
    {
        using var host = new BookingHost();
        await Create(host.As());
        Assert.Equal(expected, (await host.As(actor).GetAsync("/bookings/1")).StatusCode);
    }

    private static string Schedule(int room) => $"/rooms/{room}/bookings?from={Start:O}&to={Start.AddHours(1):O}";

    [Fact]
    public async Task ScheduleShowsOnlyOverlappingSlotsInOrder()
    {
        using var host = new BookingHost();
        using var client = host.As();
        await Create(client, 1, 60, 90);
        await Create(client, 1, 30, 60);
        await Create(client, 1, -30, 10);
        await Create(client, 2);
        var slots = await host.As("sam").GetFromJsonAsync<JsonElement>(Schedule(1));
        Assert.Equal(2, slots.GetArrayLength());
        Assert.Equal(Start.AddMinutes(-30), slots[0].GetProperty("startUtc").GetDateTime());
        Assert.Equal(2, slots[1].EnumerateObject().Count());
    }

    [Fact]
    public async Task ScheduleNeedsAPositiveRange()
    {
        using var host = new BookingHost();
        using var response = await host.As().GetAsync($"/rooms/1/bookings?from={Start:O}&to={Start:O}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ConcurrentWritersReserveOnce()
    {
        using var host = new BookingHost();
        using var client = host.As();
        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Post(client)));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(4, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        await host.WithDb(async db => Assert.Equal(1, await db.Bookings.CountAsync()));
    }

    [Fact]
    public async Task CalendarAcceptsSeparateAddsForOneReference()
    {
        var calendar = new MemoryCalendar();
        var item = new CalendarEvent("A", "Briefing", Start, Start.AddHours(1), 1);
        Assert.NotEqual(await calendar.AddEventAsync(item, default), await calendar.AddEventAsync(item, default));
        Assert.Equal(2, (await calendar.ListEventsAsync(default)).Count);
    }
}
