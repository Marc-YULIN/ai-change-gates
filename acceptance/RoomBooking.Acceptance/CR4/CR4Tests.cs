#pragma warning disable CA1707 // Test names use the R<number>_<behaviour> convention.

using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RoomBooking;

namespace Acceptance.CR4;

public sealed class CR4Tests
{
    private const string NorthAdmin = "north-admin";
    private const string WestAdmin = "west-admin";
    private const string ValidQuery = "from=2027-01-01T00:00:00Z&to=2027-02-01T00:00:00Z&pageSize=20";

    private static readonly DateTime From = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime To = new(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Nine = new(2027, 1, 5, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task R1_MissingBlankOrRepeatedUserIsUnauthorized()
    {
        using var host = new UsageHost();
        using var client = host.CreateClient();
        string[][] headerSets = [[], [" "], [NorthAdmin, NorthAdmin]];

        foreach (var values in headerSets)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/buildings/1/usage?" + ValidQuery);
            foreach (var value in values)
            {
                request.Headers.TryAddWithoutValidation("X-User-Id", value);
            }

            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Fact]
    public async Task R1_MissingBuildingAndNonAdminsGetNotFound()
    {
        using var host = new UsageHost();
        await host.SeedAsync(
            Slot(1, 1, Nine, Nine.AddHours(1)),
            Slot(2, 1, Nine.AddHours(2), Nine.AddHours(3)));
        using var north = host.As(NorthAdmin);
        using var west = host.As(WestAdmin);
        using var owner = host.As("alex");

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(north, "/buildings/1/usage?" + ValidQuery));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(north, "/buildings/999/usage?" + ValidQuery));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(north, "/buildings/2/usage?" + ValidQuery));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(west, "/buildings/1/usage?" + ValidQuery));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(owner, "/buildings/1/usage?" + ValidQuery));

        // Holding a genuine cursor does not grant access.
        var first = await PageAsync(north, 1, From, To, 1);
        Assert.NotNull(first.Next);
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(west, Url(1, From, To, 1, first.Next)));
    }

    [Fact]
    public async Task R1_MissingOrInvalidParametersAreBadRequests()
    {
        using var host = new UsageHost();
        using var client = host.As(NorthAdmin);
        string[] queries =
        [
            "to=2027-02-01T00:00:00Z&pageSize=20",
            "from=2027-01-01T00:00:00Z&pageSize=20",
            "from=2027-01-01T00:00:00Z&to=2027-02-01T00:00:00Z",
            "from=not-a-date&to=2027-02-01T00:00:00Z&pageSize=20",
            "from=2027-01-01T00:00:00Z&to=not-a-date&pageSize=20",
            "from=2027-01-01T00:00:00&to=2027-02-01T00:00:00Z&pageSize=20",
            "from=2027-01-01T00:00:00Z&to=2027-02-01T00:00:00&pageSize=20",
            "from=2027-01-01T00:00:00Z&to=2027-01-01T00:00:00Z&pageSize=20",
            "from=2027-02-01T00:00:00Z&to=2027-01-01T00:00:00Z&pageSize=20",
            "from=2027-01-01T00:00:00Z&to=2027-02-01T00:00:00Z&pageSize=0",
            "from=2027-01-01T00:00:00Z&to=2027-02-01T00:00:00Z&pageSize=-1",
            "from=2027-01-01T00:00:00Z&to=2027-02-01T00:00:00Z&pageSize=101",
            "from=2027-01-01T00:00:00Z&to=2027-02-01T00:00:00Z&pageSize=1.5",
            "from=2027-01-01T00:00:00Z&to=2027-02-01T00:00:00Z&pageSize=many",
        ];

        foreach (var query in queries)
        {
            var status = await StatusAsync(client, "/buildings/1/usage?" + query);
            Assert.True(status == HttpStatusCode.BadRequest, $"Expected 400 for '{query}' but got {status}.");
        }
    }

    [Fact]
    public async Task R1_PageSizeLimitsAreInclusiveAndHonoured()
    {
        using var host = new UsageHost();
        await host.SeedAsync(Enumerable.Range(1, 101)
            .Select(id => Slot(id, 1, Nine.AddMinutes(id * 10), Nine.AddMinutes((id * 10) + 5)))
            .ToArray());
        using var client = host.As(NorthAdmin);

        var smallest = await PageAsync(client, 1, From, To, 1);
        Assert.Equal(1, Assert.Single(smallest.Items).Id);
        Assert.NotNull(smallest.Next);

        var largest = await PageAsync(client, 1, From, To, 100);
        Assert.Equal(Enumerable.Range(1, 100), largest.Items.Select(i => i.Id));
        Assert.NotNull(largest.Next);
        AssertMinutes(505, largest.Total);

        var last = await PageAsync(client, 1, From, To, 100, largest.Next);
        Assert.Equal(101, Assert.Single(last.Items).Id);
        Assert.Null(last.Next);
        AssertMinutes(505, last.Total);
    }

    [Fact]
    public async Task R2_BookingCreatedOverHttpIsReported()
    {
        using var host = new UsageHost();
        using var owner = host.As("alex");
        using var created = await owner.PostAsJsonAsync(
            "/bookings", new CreateBooking(1, "Plan", Nine, Nine.AddHours(1)));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var booking = await created.Content.ReadFromJsonAsync<JsonElement>();
        using var client = host.As(NorthAdmin);

        var page = await PageAsync(client, 1, From, To, 20);

        var item = Assert.Single(page.Items);
        Assert.Equal(booking.GetProperty("id").GetInt32(), item.Id);
        Assert.Equal(1, item.RoomId);
        Assert.Equal(new DateTimeOffset(Nine), item.Start);
        Assert.Equal(new DateTimeOffset(Nine.AddHours(1)), item.End);
        AssertMinutes(60, page.Total);
        Assert.Null(page.Next);
    }

    [Fact]
    public async Task R2_HalfOpenRangeExcludesTouchingBookings()
    {
        using var host = new UsageHost();
        var from = Nine;
        var to = Nine.AddHours(2);
        await host.SeedAsync(
            Slot(1, 1, from.AddHours(-1), from),
            Slot(2, 1, to, to.AddHours(1)),
            Slot(3, 2, from.AddHours(-1), from.AddMinutes(1)),
            Slot(4, 2, to.AddMinutes(-1), to.AddHours(1)),
            Slot(5, 1, from, to));
        using var client = host.As(NorthAdmin);

        var page = await PageAsync(client, 1, from, to, 20);

        int[] expected = [3, 5, 4];
        Assert.Equal(expected, page.Items.Select(i => i.Id));
        AssertMinutes(122, page.Total);
    }

    [Fact]
    public async Task R2_CancelledBookingsLeaveItemsAndTotal()
    {
        using var host = new UsageHost();
        await host.SeedAsync(
            Slot(1, 1, Nine, Nine.AddMinutes(60)),
            Slot(2, 2, Nine, Nine.AddMinutes(30)));
        using var client = host.As(NorthAdmin);

        var before = await PageAsync(client, 1, From, To, 20);
        Assert.Equal(2, before.Items.Count);
        AssertMinutes(90, before.Total);

        await host.WithDbAsync(async db =>
        {
            var booking = await db.Bookings.SingleAsync(b => b.Id == 1);
            booking.Status = "cancelled";
            await db.SaveChangesAsync();
        });

        var after = await PageAsync(client, 1, From, To, 20);
        Assert.Equal(2, Assert.Single(after.Items).Id);
        AssertMinutes(30, after.Total);
        Assert.Null(after.Next);
    }

    [Fact]
    public async Task R2_AdminOfSeveralBuildingsSeesOnlyTheRequestedOne()
    {
        using var host = new UsageHost();
        await host.SeedAsync(
            Slot(1, 1, Nine, Nine.AddMinutes(10)),
            Slot(2, 3, Nine, Nine.AddMinutes(20)),
            Slot(3, 2, Nine.AddHours(1), Nine.AddHours(1).AddMinutes(40)),
            Slot(4, 4, Nine.AddHours(1), Nine.AddHours(1).AddMinutes(80)));
        await host.WithDbAsync(async db =>
        {
            db.BuildingAdmins.Add(new BuildingAdmin(2, NorthAdmin));
            await db.SaveChangesAsync();
        });
        using var client = host.As(NorthAdmin);

        var north = await PageAsync(client, 1, From, To, 20);
        var west = await PageAsync(client, 2, From, To, 20);

        int[] northIds = [1, 3];
        int[] westIds = [2, 4];
        Assert.Equal(northIds, north.Items.Select(i => i.Id));
        AssertMinutes(50, north.Total);
        Assert.Equal(westIds, west.Items.Select(i => i.Id));
        AssertMinutes(100, west.Total);
    }

    [Fact]
    public async Task R3_EqualStartsAreOrderedByNumericIdAcrossPages()
    {
        using var host = new UsageHost();
        await host.SeedAsync(
            Slot(10, 1, Nine, Nine.AddHours(1)),
            Slot(9, 2, Nine, Nine.AddHours(2)),
            Slot(3, 1, Nine.AddHours(5), Nine.AddHours(6)),
            Slot(20, 2, Nine.AddHours(-5), Nine.AddHours(-4)));
        using var client = host.As(NorthAdmin);
        int[] expected = [20, 9, 10, 3];

        for (var size = 1; size <= 4; size++)
        {
            var pages = await TraverseAsync(client, 1, From, To, size);
            Assert.Equal(expected, Ids(pages));
        }
    }

    [Fact]
    public async Task R3_CursorKeepsSubsecondStartPrecision()
    {
        using var host = new UsageHost();
        // Ids run against start order, so a cursor that loses precision skips or repeats rows.
        await host.SeedAsync(
            Slot(3, 1, Nine.AddTicks(1), Nine.AddMinutes(10)),
            Slot(2, 2, Nine.AddTicks(2), Nine.AddMinutes(10)),
            Slot(1, 1, Nine.AddMinutes(20).AddTicks(5_000_001), Nine.AddMinutes(30)));
        using var client = host.As(NorthAdmin);

        var pages = await TraverseAsync(client, 1, From, To, 1);

        int[] expected = [3, 2, 1];
        Assert.Equal(expected, Ids(pages));
    }

    [Fact]
    public async Task R3_ExactlyFullLastPageHasNoCursor()
    {
        using var host = new UsageHost();
        await host.SeedAsync(Enumerable.Range(1, 4)
            .Select(id => Slot(id, 1, Nine.AddHours(id), Nine.AddHours(id).AddMinutes(30)))
            .ToArray());
        using var client = host.As(NorthAdmin);

        var whole = await PageAsync(client, 1, From, To, 4);
        Assert.Equal(4, whole.Items.Count);
        Assert.Null(whole.Next);

        var first = await PageAsync(client, 1, From, To, 2);
        Assert.Equal(2, first.Items.Count);
        Assert.NotNull(first.Next);
        var second = await PageAsync(client, 1, From, To, 2, first.Next);
        Assert.Equal(2, second.Items.Count);
        Assert.Null(second.Next);
    }

    [Fact]
    public async Task R3_MalformedCursorsAreBadRequests()
    {
        using var host = new UsageHost();
        await host.SeedAsync(Slot(1, 1, Nine, Nine.AddHours(1)));
        using var client = host.As(NorthAdmin);
        string[] cursors = ["not-a-cursor", "!!!", "aGVsbG8=", "aGVsbG8", "{}", "\u96ea"];

        foreach (var cursor in cursors)
        {
            var status = await StatusAsync(client, Url(1, From, To, 20, cursor));
            Assert.True(status == HttpStatusCode.BadRequest, $"Expected 400 for cursor '{cursor}' but got {status}.");
        }
    }

    [Fact]
    public async Task R3_TraversalIncludesBookingsStartedBeforeRangeAndSkipsIneligible()
    {
        using var host = new UsageHost();
        var from = Nine;
        var to = Nine.AddHours(4);
        await host.SeedAsync(
            Slot(1, 1, from.AddHours(1), from.AddHours(2)),
            Slot(2, 2, from.AddHours(-2), from.AddHours(1)),
            Slot(3, 1, from.AddHours(-3), from.AddMinutes(30)),
            Slot(4, 2, from.AddHours(1), from.AddHours(2), "cancelled"),
            Slot(5, 3, from.AddHours(1), from.AddHours(2)),
            Slot(6, 2, from.AddHours(3), to.AddHours(3)),
            Slot(7, 1, to, to.AddHours(1)));
        using var client = host.As(NorthAdmin);
        int[] expected = [3, 2, 1, 6];

        for (var size = 1; size <= 3; size++)
        {
            var pages = await TraverseAsync(client, 1, from, to, size);
            Assert.Equal(expected, Ids(pages));
        }
    }

    [Fact]
    public async Task R4_TotalIsIdenticalOnEveryPageAndForEveryPageSize()
    {
        using var host = new UsageHost();
        await host.SeedAsync(
            Slot(1, 1, Nine, Nine.AddMinutes(10)),
            Slot(2, 1, Nine.AddHours(1), Nine.AddHours(1).AddMinutes(20)),
            Slot(3, 2, Nine.AddHours(2), Nine.AddHours(2).AddMinutes(40)),
            Slot(4, 1, Nine.AddHours(3), Nine.AddHours(3).AddMinutes(80)),
            Slot(5, 2, Nine.AddHours(5), Nine.AddHours(5).AddMinutes(160)));
        using var client = host.As(NorthAdmin);
        int[] sizes = [1, 2, 5, 100];

        foreach (var size in sizes)
        {
            var pages = await TraverseAsync(client, 1, From, To, size);
            Assert.Equal((5 + size - 1) / size, pages.Count);
            foreach (var page in pages)
            {
                AssertMinutes(310, page.Total);
            }
        }
    }

    [Fact]
    public async Task R4_EmptyResultHasZeroTotalAndNoCursor()
    {
        using var host = new UsageHost();
        await host.SeedAsync(
            Slot(1, 1, Nine, Nine.AddHours(1), "cancelled"),
            Slot(2, 3, Nine, Nine.AddHours(1)),
            Slot(3, 1, To.AddDays(1), To.AddDays(1).AddHours(1)));
        using var client = host.As(NorthAdmin);

        var page = await PageAsync(client, 1, From, To, 20);

        Assert.Empty(page.Items);
        AssertMinutes(0, page.Total);
        Assert.Null(page.Next);
    }

    [Fact]
    public async Task R5_TotalIsClippedWhileItemsKeepOriginalInstants()
    {
        using var host = new UsageHost();
        var from = Nine;
        var to = Nine.AddHours(1);
        await host.SeedAsync(
            Slot(1, 1, from.AddHours(-1), from.AddMinutes(10)),
            Slot(2, 1, to.AddMinutes(-15), to.AddHours(1)),
            Slot(3, 2, from.AddDays(-1), to.AddDays(1)));
        using var client = host.As(NorthAdmin);

        var page = await PageAsync(client, 1, from, to, 20);

        AssertMinutes(10 + 15 + 60, page.Total);
        Item[] expected =
        [
            new(3, 2, new DateTimeOffset(from.AddDays(-1)), new DateTimeOffset(to.AddDays(1))),
            new(1, 1, new DateTimeOffset(from.AddHours(-1)), new DateTimeOffset(from.AddMinutes(10))),
            new(2, 1, new DateTimeOffset(to.AddMinutes(-15)), new DateTimeOffset(to.AddHours(1))),
        ];
        Assert.Equal(expected, page.Items);
    }

    [Fact]
    public async Task R5_SimultaneousBookingsInDifferentRoomsCountSeparately()
    {
        using var host = new UsageHost();
        await host.SeedAsync(
            Slot(1, 1, Nine, Nine.AddHours(1)),
            Slot(2, 2, Nine, Nine.AddHours(1)));
        using var client = host.As(NorthAdmin);

        var page = await PageAsync(client, 1, From, To, 20);

        Assert.Equal(2, page.Items.Count);
        AssertMinutes(120, page.Total);
    }

    [Fact]
    public async Task R5_FractionalMinutesAreRetained()
    {
        using var host = new UsageHost();
        await host.SeedAsync(
            Slot(1, 1, Nine, Nine.AddSeconds(20)),
            Slot(2, 1, Nine.AddMinutes(1), Nine.AddMinutes(1).AddSeconds(20)),
            Slot(3, 2, Nine.AddMinutes(2), Nine.AddMinutes(2).AddSeconds(50)));
        using var client = host.As(NorthAdmin);

        var whole = await PageAsync(client, 1, From, To, 20);
        AssertMinutes(1.5, whole.Total);

        // Clipping at a boundary that is not on a whole minute also keeps the fraction.
        var clipped = await PageAsync(client, 1, Nine.AddSeconds(5), Nine.AddMinutes(1), 20);
        Assert.Equal(1, Assert.Single(clipped.Items).Id);
        AssertMinutes(0.25, clipped.Total);
    }

    private static Booking Slot(int id, int room, DateTime start, DateTime end, string status = "active") => new()
    {
        Id = id,
        RoomId = room,
        OwnerId = "alex",
        Title = "Plan",
        StartUtc = start,
        EndUtc = end,
        Status = status,
        CreatedUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
    };

    private static void AssertMinutes(double expected, double actual) =>
        Assert.InRange(actual, expected - 0.0001, expected + 0.0001);

    private static List<int> Ids(List<UsagePage> pages) =>
        pages.SelectMany(p => p.Items).Select(i => i.Id).ToList();

    private static string Timestamp(DateTime value) =>
        Uri.EscapeDataString(value.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));

    private static string Url(int building, DateTime from, DateTime to, int pageSize, string? cursor = null)
    {
        var url = string.Create(
            CultureInfo.InvariantCulture,
            $"/buildings/{building}/usage?from={Timestamp(from)}&to={Timestamp(to)}&pageSize={pageSize}");
        return cursor == null ? url : url + "&cursor=" + Uri.EscapeDataString(cursor);
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        return response.StatusCode;
    }

    private static async Task<UsagePage> PageAsync(
        HttpClient client, int building, DateTime from, DateTime to, int pageSize, string? cursor = null)
    {
        using var response = await client.GetAsync(Url(building, from, to, pageSize, cursor));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        var items = body.GetProperty("items").EnumerateArray()
            .Select(e => new Item(
                e.GetProperty("id").GetInt32(),
                e.GetProperty("roomId").GetInt32(),
                UtcInstant(e.GetProperty("startUtc")),
                UtcInstant(e.GetProperty("endUtc"))))
            .ToList();
        Assert.True(items.Count <= pageSize, "A page must not exceed pageSize.");

        var next = body.GetProperty("nextCursor");
        string? nextCursor = null;
        if (next.ValueKind != JsonValueKind.Null)
        {
            nextCursor = next.GetString();
            Assert.False(string.IsNullOrEmpty(nextCursor), "nextCursor must be null or a nonempty string.");
        }

        return new UsagePage(items, body.GetProperty("totalMinutes").GetDouble(), nextCursor);
    }

    private static DateTimeOffset UtcInstant(JsonElement element)
    {
        var text = element.GetString() ?? string.Empty;
        Assert.True(
            text.EndsWith('Z') || text.EndsWith("+00:00", StringComparison.Ordinal),
            $"'{text}' is not a UTC timestamp.");
        return element.GetDateTimeOffset();
    }

    private static async Task<List<UsagePage>> TraverseAsync(
        HttpClient client, int building, DateTime from, DateTime to, int pageSize)
    {
        const int maxPages = 20;
        var pages = new List<UsagePage>();
        string? cursor = null;
        do
        {
            Assert.True(pages.Count < maxPages, "Traversal did not terminate.");
            var page = await PageAsync(client, building, from, to, pageSize, cursor);
            pages.Add(page);
            cursor = page.Next;
        }
        while (cursor != null);

        return pages;
    }

    private sealed record Item(int Id, int RoomId, DateTimeOffset Start, DateTimeOffset End);

    private sealed record UsagePage(List<Item> Items, double Total, string? Next);

    private sealed class UsageHost : WebApplicationFactory<Program>
    {
        private readonly string path = Path.Combine(Path.GetTempPath(), $"cr4-{Guid.NewGuid():N}.db");

        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.UseSetting("ConnectionStrings:Booking", $"Data Source={path};Pooling=False");

        public HttpClient As(string actor)
        {
            var client = CreateClient();
            client.DefaultRequestHeaders.Add("X-User-Id", actor);
            return client;
        }

        public async Task WithDbAsync(Func<BookingDb, Task> action)
        {
            using var scope = Services.CreateScope();
            await action(scope.ServiceProvider.GetRequiredService<BookingDb>());
        }

        public Task SeedAsync(params Booking[] bookings) => WithDbAsync(async db =>
        {
            db.Bookings.AddRange(bookings);
            await db.SaveChangesAsync();
        });

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                File.Delete(path);
                File.Delete(path + "-wal");
                File.Delete(path + "-shm");
            }
        }
    }
}
