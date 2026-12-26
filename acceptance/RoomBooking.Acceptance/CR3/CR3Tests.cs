#pragma warning disable CA1707 // Test names follow the required R<number>_<behaviour> pattern.

using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using RoomBooking;

namespace Acceptance.CR3;

public sealed class CR3Tests
{
    [Fact]
    public async Task R1_ReturnsFullBookingsInOrderOwnedByCallerAndStampedByTimeProvider()
    {
        using var host = new RecurringHost();
        var client = host.As("casey");

        var bookings = await CreateSeriesAsync(client, 3, "2027-06-01T09:00:00", 30, 3);

        Assert.Equal(3, bookings.GetArrayLength());
        Assert.Equal("2027-06-01T08:00:00Z 2027-06-08T08:00:00Z 2027-06-15T08:00:00Z", Moments(bookings, "startUtc"));
        Assert.Equal("2027-06-01T08:30:00Z 2027-06-08T08:30:00Z 2027-06-15T08:30:00Z", Moments(bookings, "endUtc"));
        var ids = new HashSet<int>();
        foreach (var booking in bookings.EnumerateArray())
        {
            Assert.True(ids.Add(booking.GetProperty("id").GetInt32()));
            Assert.Equal(3, booking.GetProperty("roomId").GetInt32());
            Assert.Equal("casey", booking.GetProperty("ownerId").GetString());
            Assert.Equal("Standup", booking.GetProperty("title").GetString());
            Assert.Equal("active", booking.GetProperty("status").GetString());
            Assert.Equal("2026-02-03T04:05:06Z", Stamp(booking.GetProperty("createdUtc")));
        }
    }

    [Fact]
    public async Task R1_MissingOrBlankUserIsUnauthorizedAndWritesNothing()
    {
        using var host = new RecurringHost();
        var anonymous = host.CreateClient();
        var blank = host.CreateClient();
        blank.DefaultRequestHeaders.TryAddWithoutValidation("X-User-Id", " ");

        using var first = await PostSeriesAsync(anonymous, 3, "2027-06-01T09:00:00", 30, 2);
        using var second = await PostSeriesAsync(blank, 3, "2027-06-01T09:00:00", 30, 2);

        Assert.Equal(HttpStatusCode.Unauthorized, first.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, second.StatusCode);
        Assert.Equal(0, await host.RowCountAsync());
    }

    [Fact]
    public async Task R1_LocalStartMustMatchTheExactFormat()
    {
        using var host = new RecurringHost();
        var client = host.As();
        string[] invalid =
        [
            "2027-06-01T09:00:00Z",
            "2027-06-01T09:00:00+01:00",
            "2027-06-01T09:00:00.000",
            "2027-06-01T09:00",
            "2027-06-01 09:00:00",
            "2027-6-01T09:00:00",
            "2027-02-30T09:00:00",
            "2027-06-01",
            "tomorrow",
            ""
        ];

        foreach (var localStart in invalid)
        {
            using var response = await PostSeriesAsync(client, 3, localStart, 30, 1);
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"'{localStart}' gave {response.StatusCode}");
        }

        Assert.Equal(0, await host.RowCountAsync());
    }

    [Fact]
    public async Task R1_InvalidBodyTitleDurationOrCountIsBadRequest()
    {
        using var host = new RecurringHost();
        var client = host.As();
        string[] invalid =
        [
            "{",
            """{"roomId":3,"title":"Standup","durationMinutes":30,"count":1}""",
            """{"roomId":3,"title":"","localStart":"2027-06-01T09:00:00","durationMinutes":30,"count":1}""",
            """{"roomId":3,"title":"  ","localStart":"2027-06-01T09:00:00","durationMinutes":30,"count":1}""",
            """{"roomId":3,"title":"Standup","localStart":"2027-06-01T09:00:00","durationMinutes":0,"count":1}""",
            """{"roomId":3,"title":"Standup","localStart":"2027-06-01T09:00:00","durationMinutes":-30,"count":1}""",
            """{"roomId":3,"title":"Standup","localStart":"2027-06-01T09:00:00","durationMinutes":30.5,"count":1}""",
            """{"roomId":3,"title":"Standup","localStart":"2027-06-01T09:00:00","durationMinutes":30,"count":0}""",
            """{"roomId":3,"title":"Standup","localStart":"2027-06-01T09:00:00","durationMinutes":30,"count":-1}""",
            """{"roomId":3,"title":"Standup","localStart":"2027-06-01T09:00:00","durationMinutes":30,"count":27}"""
        ];

        foreach (var json in invalid)
        {
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await client.PostAsync("/bookings/recurring", content);
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{json} gave {response.StatusCode}");
        }

        Assert.Equal(0, await host.RowCountAsync());
    }

    [Fact]
    public async Task R1_CountAcceptsBothInclusiveLimits()
    {
        using var host = new RecurringHost();
        var client = host.As();

        var single = await CreateSeriesAsync(client, 1, "2027-01-05T09:00:00", 30, 1);
        var longest = await CreateSeriesAsync(client, 2, "2027-01-05T09:00:00", 30, 26);

        Assert.Equal(1, single.GetArrayLength());
        Assert.Equal(26, longest.GetArrayLength());
        Assert.Equal("2027-06-29T01:00:00Z", Stamp(longest[25].GetProperty("startUtc")));
        Assert.Equal(27, await host.RowCountAsync());
    }

    [Fact]
    public async Task R1_DatesBeyondSupportedRangeAreBadRequest()
    {
        using var host = new RecurringHost();
        var client = host.As();

        using var laterOccurrence = await PostSeriesAsync(client, 3, "9999-12-20T09:00:00", 30, 3);
        using var endOnly = await PostSeriesAsync(client, 3, "9999-12-31T23:30:00", 60, 1);

        Assert.Equal(HttpStatusCode.BadRequest, laterOccurrence.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, endOnly.StatusCode);
        Assert.Equal(0, await host.RowCountAsync());
    }

    [Fact]
    public async Task R1_UnknownRoomIsNotFound()
    {
        using var host = new RecurringHost();

        using var response = await PostSeriesAsync(host.As(), 999, "2027-06-01T09:00:00", 30, 2);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, await host.RowCountAsync());
    }

    [Fact]
    public async Task R2_KeepsLocalWallTimeAcrossClockChangesInTheRoomsZone()
    {
        using var host = new RecurringHost();
        var client = host.As();

        var spring = await CreateSeriesAsync(client, 3, "2027-03-21T09:00:00", 30, 3);
        var autumn = await CreateSeriesAsync(client, 3, "2027-10-24T09:00:00", 30, 3);
        var taipei = await CreateSeriesAsync(client, 1, "2027-03-21T07:00:00", 30, 3);

        Assert.Equal("2027-03-21T09:00:00Z 2027-03-28T08:00:00Z 2027-04-04T08:00:00Z", Moments(spring, "startUtc"));
        Assert.Equal("2027-10-24T08:00:00Z 2027-10-31T09:00:00Z 2027-11-07T09:00:00Z", Moments(autumn, "startUtc"));
        Assert.Equal("2027-03-20T23:00:00Z 2027-03-27T23:00:00Z 2027-04-03T23:00:00Z", Moments(taipei, "startUtc"));
    }

    [Fact]
    public async Task R2_UsesTheZoneStoredForTheBuilding()
    {
        using var host = new RecurringHost();
        await host.WithDbAsync(db =>
            db.Database.ExecuteSqlRawAsync("UPDATE Buildings SET TimeZoneId = 'Europe/London' WHERE Id = 1"));

        var bookings = await CreateSeriesAsync(host.As(), 1, "2027-06-01T09:00:00", 30, 1);

        Assert.Equal("2027-06-01T08:00:00Z", Moments(bookings, "startUtc"));
    }

    [Fact]
    public async Task R2_AmbiguousStartUsesTheEarlierInstant()
    {
        using var host = new RecurringHost();

        var bookings = await CreateSeriesAsync(host.As(), 3, "2027-10-24T01:30:00", 30, 3);

        Assert.Equal("2027-10-24T00:30:00Z 2027-10-31T00:30:00Z 2027-11-07T01:30:00Z", Moments(bookings, "startUtc"));
        Assert.Equal("2027-10-24T01:00:00Z 2027-10-31T01:00:00Z 2027-11-07T02:00:00Z", Moments(bookings, "endUtc"));
    }

    [Fact]
    public async Task R2_DurationIsElapsedMinutesAcrossClockChanges()
    {
        using var host = new RecurringHost();
        var client = host.As();

        var spring = await CreateSeriesAsync(client, 3, "2027-03-28T00:30:00", 120, 1);
        var autumn = await CreateSeriesAsync(client, 3, "2027-10-31T00:30:00", 120, 1);

        Assert.Equal("2027-03-28T00:30:00Z", Moments(spring, "startUtc"));
        Assert.Equal("2027-03-28T02:30:00Z", Moments(spring, "endUtc"));
        Assert.Equal("2027-10-30T23:30:00Z", Moments(autumn, "startUtc"));
        Assert.Equal("2027-10-31T01:30:00Z", Moments(autumn, "endUtc"));
    }

    [Fact]
    public async Task R3_LaterNonexistentStartWinsOverConflictsAndWritesNothing()
    {
        using var host = new RecurringHost();
        var client = host.As();
        await BookAsync(client, 3, "2027-03-21T01:00:00Z", "2027-03-21T03:00:00Z");

        using var external = await PostSeriesAsync(client, 3, "2027-03-21T01:30:00", 30, 3);
        using var overlapping = await PostSeriesAsync(client, 4, "2027-03-14T01:30:00", 10081, 3);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, external.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, overlapping.StatusCode);
        Assert.Equal(1, await host.RowCountAsync());
    }

    [Fact]
    public async Task R3_OnlyStartsInsideTheGapAreRejected()
    {
        using var host = new RecurringHost();
        var client = host.As();

        using var firstMissing = await PostSeriesAsync(client, 3, "2027-03-28T01:00:00", 1, 1);
        using var lastMissing = await PostSeriesAsync(client, 3, "2027-03-28T01:59:59", 1, 1);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, firstMissing.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, lastMissing.StatusCode);
        Assert.Equal(0, await host.RowCountAsync());

        var before = await CreateSeriesAsync(client, 3, "2027-03-28T00:59:00", 1, 1);
        var after = await CreateSeriesAsync(client, 3, "2027-03-28T02:00:00", 1, 1);
        var otherZone = await CreateSeriesAsync(client, 1, "2027-03-28T01:30:00", 1, 1);

        Assert.Equal("2027-03-28T00:59:00Z", Moments(before, "startUtc"));
        Assert.Equal("2027-03-28T01:00:00Z", Moments(after, "startUtc"));
        Assert.Equal("2027-03-27T17:30:00Z", Moments(otherZone, "startUtc"));
    }

    [Fact]
    public async Task R4_ReportsSortedDistinctLocalDatesAndCommitsNothing()
    {
        using var host = new RecurringHost();
        var client = host.As();
        // Occurrences at 07:00 in Taipei start at 23:00 UTC on the preceding date.
        await BookAsync(client, 1, "2027-01-25T23:30:00Z", "2027-01-26T01:00:00Z");
        await BookAsync(client, 1, "2027-01-11T23:40:00Z", "2027-01-11T23:50:00Z");
        await BookAsync(client, 1, "2027-01-11T22:00:00Z", "2027-01-11T23:10:00Z");

        using var response = await PostSeriesAsync(host.As("blair"), 1, "2027-01-05T07:00:00", 60, 4);

        Assert.Equal("2027-01-12,2027-01-26", await ConflictDatesAsync(response));
        Assert.Equal(3, await host.RowCountAsync());
    }

    [Fact]
    public async Task R4_IgnoresTouchingInactiveAndOtherRoomBookings()
    {
        using var host = new RecurringHost();
        var client = host.As();
        await BookAsync(client, 3, "2027-01-12T08:00:00Z", "2027-01-12T09:00:00Z");
        await BookAsync(client, 3, "2027-01-12T09:30:00Z", "2027-01-12T10:00:00Z");
        await BookAsync(client, 4, "2027-01-12T09:00:00Z", "2027-01-12T09:30:00Z");
        await host.WithDbAsync(async db =>
        {
            db.Bookings.Add(new Booking
            {
                RoomId = 3,
                OwnerId = "alex",
                Title = "Gone",
                StartUtc = Utc("2027-01-05T09:00:00Z"),
                EndUtc = Utc("2027-01-05T10:00:00Z"),
                Status = "cancelled",
                CreatedUtc = Utc("2026-01-01T00:00:00Z")
            });
            await db.SaveChangesAsync();
        });

        var bookings = await CreateSeriesAsync(client, 3, "2027-01-05T09:00:00", 30, 2);

        Assert.Equal("2027-01-05T09:00:00Z 2027-01-12T09:00:00Z", Moments(bookings, "startUtc"));
        Assert.Equal(6, await host.RowCountAsync());
    }

    [Fact]
    public async Task R4_InternalOverlapsReportLaterOccurrencesUsingElapsedTime()
    {
        using var host = new RecurringHost();
        var client = host.As();

        // The spring change leaves only 167 hours between the first two London starts.
        using var shortWeek = await PostSeriesAsync(client, 3, "2027-03-21T09:00:00", 10080, 3);
        using var everyWeek = await PostSeriesAsync(client, 1, "2027-01-05T09:00:00", 10081, 3);

        Assert.Equal("2027-03-28", await ConflictDatesAsync(shortWeek));
        Assert.Equal("2027-01-12,2027-01-19", await ConflictDatesAsync(everyWeek));
        Assert.Equal(0, await host.RowCountAsync());

        var touching = await CreateSeriesAsync(client, 1, "2027-01-05T09:00:00", 10080, 3);
        Assert.Equal(3, touching.GetArrayLength());
    }

    [Fact]
    public async Task R4_ConcurrentOverlappingSeriesCommitExactlyOneWholeSeries()
    {
        using var host = new RecurringHost();
        var client = host.As();
        // Every one of these four-week series includes 2027-01-26.
        string[] starts = ["2027-01-05T09:00:00", "2027-01-12T09:00:00", "2027-01-19T09:00:00", "2027-01-26T09:00:00"];
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<HttpStatusCode> SendAsync(string localStart)
        {
            await gate.Task;
            using var response = await PostSeriesAsync(client, 1, localStart, 30, 4);
            return response.StatusCode;
        }

        var requests = starts.Concat(starts).Select(SendAsync).ToList();
        gate.SetResult();
        var statuses = await Task.WhenAll(requests);

        Assert.Equal(1, statuses.Count(s => s == HttpStatusCode.Created));
        Assert.Equal(7, statuses.Count(s => s == HttpStatusCode.Conflict));
        Assert.Equal(4, await host.RowCountAsync());
    }

    [Fact]
    public async Task R4_StorageFailurePartwayLeavesNoRowsAndSuccessIsVisibleToBaseEndpoints()
    {
        using var host = new RecurringHost();
        var client = host.As("casey");
        await host.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER fail_third BEFORE INSERT ON Bookings WHEN (SELECT COUNT(*) FROM Bookings) >= 2 " +
            "BEGIN SELECT RAISE(ABORT, 'injected failure'); END"));

        HttpStatusCode? failed = null;
        // The test server may surface an unhandled storage error as an exception or as a response.
        _ = await Record.ExceptionAsync(async () =>
        {
            using var response = await PostSeriesAsync(client, 3, "2027-03-21T09:00:00", 30, 3);
            failed = response.StatusCode;
        });
        Assert.NotEqual(HttpStatusCode.Created, failed);
        Assert.Equal(0, await host.RowCountAsync());

        await host.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_third"));
        var bookings = await CreateSeriesAsync(client, 3, "2027-03-21T09:00:00", 30, 3);

        var schedule = await client.GetFromJsonAsync<JsonElement>(
            "/rooms/3/bookings?from=2027-03-01T00:00:00Z&to=2027-05-01T00:00:00Z");
        Assert.Equal(Moments(bookings, "startUtc"), Moments(schedule, "startUtc"));
        Assert.Equal(Moments(bookings, "endUtc"), Moments(schedule, "endUtc"));
        foreach (var booking in bookings.EnumerateArray())
        {
            var id = booking.GetProperty("id").GetInt32();
            var detail = await client.GetFromJsonAsync<JsonElement>(
                string.Create(CultureInfo.InvariantCulture, $"/bookings/{id}"));
            Assert.Equal(id, detail.GetProperty("id").GetInt32());
            Assert.Equal("casey", detail.GetProperty("ownerId").GetString());
            Assert.Equal(Stamp(booking.GetProperty("startUtc")), Stamp(detail.GetProperty("startUtc")));
            Assert.Equal(Stamp(booking.GetProperty("endUtc")), Stamp(detail.GetProperty("endUtc")));
        }
    }

    private static Task<HttpResponseMessage> PostSeriesAsync(
        HttpClient client, int roomId, string localStart, int durationMinutes, int count) =>
        client.PostAsJsonAsync("/bookings/recurring",
            new { roomId, title = "Standup", localStart, durationMinutes, count });

    private static async Task<JsonElement> CreateSeriesAsync(
        HttpClient client, int roomId, string localStart, int durationMinutes, int count)
    {
        using var response = await PostSeriesAsync(client, roomId, localStart, durationMinutes, count);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("bookings");
    }

    private static async Task BookAsync(HttpClient client, int roomId, string startUtc, string endUtc)
    {
        using var response = await client.PostAsJsonAsync("/bookings",
            new { roomId, title = "Existing", startUtc, endUtc });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task<string> ConflictDatesAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return string.Join(',', body.GetProperty("conflictDates").EnumerateArray().Select(d => d.GetString()));
    }

    private static string Moments(JsonElement bookings, string property) =>
        string.Join(' ', bookings.EnumerateArray().Select(b => Stamp(b.GetProperty(property))));

    private static string Stamp(JsonElement value)
    {
        var instant = value.GetDateTime();
        Assert.Equal(DateTimeKind.Utc, instant.Kind);
        return instant.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }

    private static DateTime Utc(string value) =>
        DateTime.Parse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    private sealed class RecurringHost : WebApplicationFactory<Program>
    {
        private readonly string path = Path.Combine(Path.GetTempPath(), $"cr3-{Guid.NewGuid():N}.db");
        private readonly FakeTimeProvider clock = new(new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero));

        public HttpClient As(string actor = "alex")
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

        public async Task<int> RowCountAsync()
        {
            using var scope = Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<BookingDb>().Bookings.CountAsync();
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Booking", $"Data Source={path};Pooling=False");
            builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock));
        }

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
