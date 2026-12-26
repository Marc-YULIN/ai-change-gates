#pragma warning disable CA1707 // Test names follow the R<number>_<behaviour> convention.

using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using RoomBooking;

namespace Acceptance.CR2;

public sealed class CR2Tests
{
    private const int UnknownId = 987654;

    [Fact]
    public async Task R1_OwnerAndBuildingAdministratorsCanCancel()
    {
        using var host = new CancellationHost();
        var owned = await host.CreateAsync("alex", 1);
        var north = await host.CreateAsync("alex", 2);
        var west = await host.CreateAsync("alex", 3);

        Assert.Equal(HttpStatusCode.OK, (await host.CancelAsync("alex", owned)).Status);
        Assert.Equal(HttpStatusCode.OK, (await host.CancelAsync("north-admin", north)).Status);
        Assert.Equal(HttpStatusCode.OK, (await host.CancelAsync("west-admin", west)).Status);
    }

    [Fact]
    public async Task R1_OtherActorsGetNotFoundAndBookingStaysActive()
    {
        using var host = new CancellationHost();
        var north = await host.CreateAsync("alex", 1);
        var west = await host.CreateAsync("alex", 3);

        Assert.Equal(HttpStatusCode.NotFound, (await host.CancelAsync("blair", north)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await host.CancelAsync("west-admin", north)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await host.CancelAsync("north-admin", west)).Status);

        Assert.Equal("active", await host.StatusAsync("alex", north));
        Assert.Equal("active", await host.StatusAsync("alex", west));
    }

    [Fact]
    public async Task R1_MissingBookingIsNotFoundEvenForAdministrator()
    {
        using var host = new CancellationHost();

        Assert.Equal(HttpStatusCode.NotFound, (await host.CancelAsync("alex", UnknownId)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await host.CancelAsync("north-admin", UnknownId)).Status);
    }

    [Fact]
    public async Task R1_AuthorizationStillAppliesAfterCancellation()
    {
        using var host = new CancellationHost();
        var id = await host.CreateAsync("alex", 1);
        Assert.Equal(HttpStatusCode.OK, (await host.CancelAsync("alex", id)).Status);

        Assert.Equal(HttpStatusCode.NotFound, (await host.CancelAsync("blair", id)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await host.CancelAsync("west-admin", id)).Status);

        var entries = await host.EntriesAsync(id);
        Assert.Equal(3, entries.Count);
        Assert.Single(entries, e => e.Outcome == "success" && e.ActorId == "alex");
        Assert.Single(entries, e => e.Outcome == "denied" && e.ActorId == "blair");
        Assert.Single(entries, e => e.Outcome == "denied" && e.ActorId == "west-admin");
    }

    [Fact]
    public async Task R2_CancellationIsReturnedAndPersistedInPlace()
    {
        using var host = new CancellationHost();
        var id = await host.CreateAsync("alex", 1);
        var url = CancellationHost.BookingUrl(id);
        var before = Parse((await host.GetAsync("alex", url)).Body);

        var cancelled = await host.CancelAsync("alex", id);

        Assert.Equal(HttpStatusCode.OK, cancelled.Status);
        var body = Parse(cancelled.Body);
        Assert.Equal(2, body.EnumerateObject().Count());
        Assert.Equal(id, body.GetProperty("id").GetInt32());
        Assert.Equal("cancelled", body.GetProperty("status").GetString());

        var ownerView = await host.GetAsync("alex", url);
        Assert.Equal(HttpStatusCode.OK, ownerView.Status);
        var after = Parse(ownerView.Body);
        Assert.Equal("cancelled", after.GetProperty("status").GetString());
        foreach (var property in before.EnumerateObject().Where(p => p.Name != "status"))
        {
            Assert.Equal(property.Value.GetRawText(), after.GetProperty(property.Name).GetRawText());
        }

        Assert.Equal("cancelled", await host.StatusAsync("north-admin", id));
        Assert.Equal(HttpStatusCode.NotFound, (await host.GetAsync("blair", url)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await host.GetAsync("west-admin", url)).Status);
    }

    [Fact]
    public async Task R2_CancelledBookingLeavesScheduleWithoutAffectingNeighbours()
    {
        using var host = new CancellationHost();
        var id = await host.CreateAsync("alex", 1);
        var neighbour = await host.CreateAsync("alex", 1, 60);
        Assert.Equal(2, await host.ScheduleCountAsync(1));

        Assert.Equal(HttpStatusCode.OK, (await host.CancelAsync("alex", id)).Status);

        Assert.Equal(1, await host.ScheduleCountAsync(1));
        Assert.Equal("active", await host.StatusAsync("alex", neighbour));
        Assert.Equal(HttpStatusCode.Conflict, (await host.PostAsync("blair", 1, 60)).Status);
    }

    [Fact]
    public async Task R2_ReleasedSlotIsReusableAndRetryDoesNotTouchReplacement()
    {
        using var host = new CancellationHost();
        var id = await host.CreateAsync("alex", 1);
        Assert.Equal(HttpStatusCode.Conflict, (await host.PostAsync("blair", 1)).Status);
        Assert.Equal(HttpStatusCode.OK, (await host.CancelAsync("alex", id)).Status);

        var replacement = await host.CreateAsync("blair", 1);
        Assert.NotEqual(id, replacement);
        Assert.Equal(HttpStatusCode.OK, (await host.CancelAsync("alex", id)).Status);

        Assert.Equal("active", await host.StatusAsync("blair", replacement));
        Assert.Equal("cancelled", await host.StatusAsync("alex", id));
        Assert.Equal(1, await host.ScheduleCountAsync(1));
        Assert.Equal(HttpStatusCode.Conflict, (await host.PostAsync("casey", 1)).Status);
    }

    [Fact]
    public async Task R3_SuccessEntryUsesHeaderActorAndTimeProviderUtc()
    {
        using var host = new CancellationHost();
        host.Clock.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone(
            "Test+8", TimeSpan.FromHours(8), "Test+8", "Test+8"));
        var id = await host.CreateAsync("alex", 1);
        host.Clock.Advance(TimeSpan.FromHours(3));
        var expected = host.Clock.GetUtcNow().UtcDateTime;

        Assert.Equal(HttpStatusCode.OK, (await host.CancelAsync("north-admin", id)).Status);

        var entry = Assert.Single(await host.EntriesAsync(id));
        Assert.Equal(id, entry.BookingId);
        Assert.Equal("north-admin", entry.ActorId);
        Assert.Equal("cancel", entry.Action);
        Assert.Equal("success", entry.Outcome);
        Assert.Equal(expected, entry.AtUtc);
    }

    [Fact]
    public async Task R3_EveryDeniedAttemptIsRecorded()
    {
        using var host = new CancellationHost();
        var id = await host.CreateAsync("alex", 1);
        var first = host.Clock.GetUtcNow().UtcDateTime;
        Assert.Equal(HttpStatusCode.NotFound, (await host.CancelAsync("blair", id)).Status);
        host.Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(HttpStatusCode.NotFound, (await host.CancelAsync("blair", id)).Status);
        host.Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(HttpStatusCode.NotFound, (await host.CancelAsync("west-admin", id)).Status);

        var entries = await host.EntriesAsync(id);

        Assert.Equal(3, entries.Count);
        Assert.All(entries, e =>
        {
            Assert.Equal("cancel", e.Action);
            Assert.Equal("denied", e.Outcome);
        });
        Assert.Equal("blair", entries[0].ActorId);
        Assert.Equal(first, entries[0].AtUtc);
        Assert.Equal("blair", entries[1].ActorId);
        Assert.Equal(first.AddMinutes(5), entries[1].AtUtc);
        Assert.Equal("west-admin", entries[2].ActorId);
        Assert.Equal(first.AddMinutes(10), entries[2].AtUtc);
    }

    [Fact]
    public async Task R3_UnknownIdsAndAbsentIdentityCreateNoEntries()
    {
        using var host = new CancellationHost();
        var id = await host.CreateAsync("alex", 1);

        Assert.Equal(HttpStatusCode.NotFound, (await host.CancelAsync("alex", UnknownId)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CancelAsync(null, id)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CancelAsync(" ", id)).Status);

        await host.WithDbAsync(async db => Assert.Equal(0, await db.AuditEntries.CountAsync()));
        Assert.Equal("active", await host.StatusAsync("alex", id));
    }

    [Fact]
    public async Task R3_AuthorizedRetriesReturnSameResponseWithoutNewSuccess()
    {
        using var host = new CancellationHost();
        var id = await host.CreateAsync("alex", 1);
        var cancelledAt = host.Clock.GetUtcNow().UtcDateTime;
        var first = await host.CancelAsync("alex", id);
        Assert.Equal(HttpStatusCode.OK, first.Status);

        host.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(first, await host.CancelAsync("alex", id));
        Assert.Equal(first, await host.CancelAsync("north-admin", id));

        var success = Assert.Single(await host.EntriesAsync(id), e => e.Outcome == "success");
        Assert.Equal("alex", success.ActorId);
        Assert.Equal(cancelledAt, success.AtUtc);
    }

    [Fact]
    public async Task R3_ConcurrentCancellationsRecordOneSuccess()
    {
        const int requests = 4;
        using var host = new CancellationHost();
        var id = await host.CreateAsync("alex", 1);

        Task<Reply>[] pending;
        using (var connection = new SqliteConnection(host.ConnectionString))
        {
            // Holding the writer reservation lets stale reads happen before any request can write.
            connection.Open();
            using var writer = connection.BeginTransaction();
            var reached = host.Transactions.Arm(requests);
            pending = Enumerable.Range(0, requests)
                .Select(i => Task.Run(() => host.CancelAsync(i % 2 == 0 ? "alex" : "north-admin", id)))
                .ToArray();

            // An implementation may serialize requests before reaching the database, so the wait is
            // bounded. The assertions hold for a correct implementation whichever task finishes first.
            await Task.WhenAny(reached, Task.Delay(TimeSpan.FromSeconds(1)));
            writer.Rollback();
        }

        var replies = await Task.WhenAll(pending);

        Assert.All(replies, reply =>
        {
            Assert.Equal(HttpStatusCode.OK, reply.Status);
            Assert.Equal(replies[0].Body, reply.Body);
        });
        Assert.Single(await host.EntriesAsync(id), e => e.Outcome == "success");
        Assert.Equal("cancelled", await host.StatusAsync("alex", id));
    }

    [Fact]
    public async Task R4_AuditFailureLeavesBookingActive()
    {
        using var host = new CancellationHost();
        var id = await host.CreateAsync("alex", 1);
        await host.FailAuditInsertsAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, (await host.CancelAsync("alex", id)).Status);

        Assert.Equal("active", await host.StatusAsync("alex", id));
        Assert.Equal(1, await host.ScheduleCountAsync(1));
        Assert.Equal(HttpStatusCode.Conflict, (await host.PostAsync("blair", 1)).Status);
        Assert.DoesNotContain(await host.EntriesAsync(id), e => e.Outcome == "success");
    }

    [Fact]
    public async Task R4_StatusUpdateFailureLeavesNoSuccessEntry()
    {
        using var host = new CancellationHost();
        var id = await host.CreateAsync("alex", 1);
        await host.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER fail_status BEFORE UPDATE ON Bookings BEGIN SELECT RAISE(ABORT, 'forced'); END;"));

        Assert.Equal(HttpStatusCode.InternalServerError, (await host.CancelAsync("alex", id)).Status);

        Assert.Equal("active", await host.StatusAsync("alex", id));
        Assert.DoesNotContain(await host.EntriesAsync(id), e => e.Outcome == "success");
    }

    [Fact]
    public async Task R4_CancellationCanSucceedAfterFailureIsResolved()
    {
        using var host = new CancellationHost();
        var id = await host.CreateAsync("alex", 1);
        await host.FailAuditInsertsAsync();
        Assert.Equal(HttpStatusCode.InternalServerError, (await host.CancelAsync("alex", id)).Status);
        Assert.Equal(HttpStatusCode.InternalServerError, (await host.CancelAsync("alex", id)).Status);
        await host.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_audit;"));

        Assert.Equal(HttpStatusCode.OK, (await host.CancelAsync("alex", id)).Status);

        Assert.Equal("cancelled", await host.StatusAsync("alex", id));
        Assert.Single(await host.EntriesAsync(id), e => e.Outcome == "success");
    }

    [Fact]
    public async Task R5_OnlyAdministratorOfBookingBuildingCanReadHistory()
    {
        using var host = new CancellationHost();
        var north = await host.CreateAsync("alex", 1);
        var west = await host.CreateAsync("alex", 3);
        var ownedByOtherAdmin = await host.CreateAsync("west-admin", 2);

        Assert.Equal(HttpStatusCode.OK, (await host.AuditAsync("north-admin", north)).Status);
        Assert.Equal(HttpStatusCode.OK, (await host.AuditAsync("west-admin", west)).Status);
        Assert.Equal(HttpStatusCode.OK, (await host.AuditAsync("north-admin", ownedByOtherAdmin)).Status);

        Assert.Equal(HttpStatusCode.NotFound, (await host.AuditAsync("alex", north)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await host.AuditAsync("blair", north)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await host.AuditAsync("west-admin", north)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await host.AuditAsync("north-admin", west)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await host.AuditAsync("west-admin", ownedByOtherAdmin)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await host.AuditAsync("north-admin", UnknownId)).Status);
    }

    [Fact]
    public async Task R5_EmptyHistoryIsAnArrayAndReadsCreateNoEntries()
    {
        using var host = new CancellationHost();
        var id = await host.CreateAsync("alex", 1);

        for (var i = 0; i < 2; i++)
        {
            var reply = await host.AuditAsync("north-admin", id);
            Assert.Equal(HttpStatusCode.OK, reply.Status);
            var body = Parse(reply.Body);
            Assert.Equal(JsonValueKind.Array, body.ValueKind);
            Assert.Equal(0, body.GetArrayLength());
            Assert.Equal(HttpStatusCode.NotFound, (await host.AuditAsync("blair", id)).Status);
        }

        await host.WithDbAsync(async db => Assert.Equal(0, await db.AuditEntries.CountAsync()));
    }

    [Fact]
    public async Task R5_HistoryIsScopedToBookingAndOrderedById()
    {
        using var host = new CancellationHost();
        var id = await host.CreateAsync("alex", 1);
        var other = await host.CreateAsync("alex", 2);
        var later = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);
        var earlier = later.AddDays(-2);
        await host.WithDbAsync(async db =>
        {
            // The larger id has the earlier timestamp to distinguish id order from time order.
            db.AuditEntries.Add(Denied(20, id, "casey", earlier));
            db.AuditEntries.Add(Denied(10, id, "blair", later));
            db.AuditEntries.Add(Denied(15, other, "drew", later));
            await db.SaveChangesAsync();
        });

        var reply = await host.AuditAsync("north-admin", id);

        Assert.Equal(HttpStatusCode.OK, reply.Status);
        var entries = Parse(reply.Body);
        Assert.Equal(2, entries.GetArrayLength());
        AssertDenied(entries[0], 10, id, "blair", later);
        AssertDenied(entries[1], 20, id, "casey", earlier);
    }

    private static AuditEntry Denied(int id, int bookingId, string actor, DateTime at) => new()
    {
        Id = id,
        BookingId = bookingId,
        ActorId = actor,
        Action = "cancel",
        Outcome = "denied",
        AtUtc = at
    };

    private static void AssertDenied(JsonElement entry, int id, int bookingId, string actor, DateTime at)
    {
        Assert.Equal(id, entry.GetProperty("id").GetInt32());
        Assert.Equal(bookingId, entry.GetProperty("bookingId").GetInt32());
        Assert.Equal(actor, entry.GetProperty("actorId").GetString());
        Assert.Equal("cancel", entry.GetProperty("action").GetString());
        Assert.Equal("denied", entry.GetProperty("outcome").GetString());

        var timestamp = entry.GetProperty("atUtc");
        var text = timestamp.GetString() ?? string.Empty;
        Assert.True(
            text.EndsWith('Z') || text.EndsWith("+00:00", StringComparison.Ordinal),
            "atUtc must be an explicit UTC timestamp.");
        Assert.Equal(at, timestamp.GetDateTimeOffset().UtcDateTime);
    }

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}

internal sealed record Reply(HttpStatusCode Status, string Body);

internal sealed class TransactionSignal : DbTransactionInterceptor
{
    private readonly TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int remaining;

    public Task Arm(int count)
    {
        Volatile.Write(ref remaining, count);
        return reached.Task;
    }

    public override InterceptionResult<DbTransaction> TransactionStarting(
        DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result)
    {
        Signal();
        return result;
    }

    public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
        DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
        CancellationToken cancellationToken = default)
    {
        Signal();
        return ValueTask.FromResult(result);
    }

    private void Signal()
    {
        if (Interlocked.Decrement(ref remaining) == 0)
        {
            reached.TrySetResult();
        }
    }
}

internal sealed class CancellationHost : WebApplicationFactory<Program>
{
    private static readonly DateTime Start = new(2027, 1, 5, 9, 0, 0, DateTimeKind.Utc);
    private readonly string path = Path.Combine(Path.GetTempPath(), $"cr2-{Guid.NewGuid():N}.db");

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    public TransactionSignal Transactions { get; } = new();

    public string ConnectionString => $"Data Source={path};Pooling=False";

    public static string BookingUrl(int id) => string.Create(CultureInfo.InvariantCulture, $"/bookings/{id}");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Booking", ConnectionString);
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            services.ConfigureDbContext<BookingDb>(options => options.AddInterceptors(Transactions));
        });
    }

    public async Task<Reply> PostAsync(string actor, int room, int offsetMinutes = 0)
    {
        using var client = ClientFor(actor);
        var start = Start.AddMinutes(offsetMinutes);
        using var response = await client.PostAsJsonAsync(
            "/bookings", new CreateBooking(room, "Plan", start, start.AddMinutes(60)));
        return await ReadAsync(response);
    }

    public async Task<int> CreateAsync(string actor, int room, int offsetMinutes = 0)
    {
        var reply = await PostAsync(actor, room, offsetMinutes);
        Assert.Equal(HttpStatusCode.Created, reply.Status);
        using var document = JsonDocument.Parse(reply.Body);
        return document.RootElement.GetProperty("id").GetInt32();
    }

    public async Task<Reply> CancelAsync(string? actor, int id)
    {
        using var client = ClientFor(actor);
        using var response = await client.PostAsync(BookingUrl(id) + "/cancel", null);
        return await ReadAsync(response);
    }

    public async Task<Reply> GetAsync(string actor, string url)
    {
        using var client = ClientFor(actor);
        using var response = await client.GetAsync(url);
        return await ReadAsync(response);
    }

    public Task<Reply> AuditAsync(string actor, int id) => GetAsync(actor, BookingUrl(id) + "/audit");

    public async Task<string?> StatusAsync(string actor, int id)
    {
        var reply = await GetAsync(actor, BookingUrl(id));
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        using var document = JsonDocument.Parse(reply.Body);
        return document.RootElement.GetProperty("status").GetString();
    }

    public async Task<int> ScheduleCountAsync(int room)
    {
        var url = string.Create(
            CultureInfo.InvariantCulture,
            $"/rooms/{room}/bookings?from=2027-01-05T00:00:00Z&to=2027-01-06T00:00:00Z");
        var reply = await GetAsync("viewer", url);
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        using var document = JsonDocument.Parse(reply.Body);
        return document.RootElement.GetArrayLength();
    }

    public async Task<List<AuditEntry>> EntriesAsync(int bookingId)
    {
        var entries = new List<AuditEntry>();
        await WithDbAsync(async db => entries.AddRange(await db.AuditEntries.AsNoTracking()
            .Where(e => e.BookingId == bookingId).OrderBy(e => e.Id).ToListAsync()));
        return entries;
    }

    public Task FailAuditInsertsAsync() => WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
        "CREATE TRIGGER fail_audit BEFORE INSERT ON AuditEntries BEGIN SELECT RAISE(ABORT, 'forced'); END;"));

    public async Task WithDbAsync(Func<BookingDb, Task> action)
    {
        using var scope = Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<BookingDb>());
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

    private static async Task<Reply> ReadAsync(HttpResponseMessage response) =>
        new(response.StatusCode, await response.Content.ReadAsStringAsync());

    private HttpClient ClientFor(string? actor)
    {
        var client = CreateClient();
        if (actor != null)
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation("X-User-Id", actor);
        }

        return client;
    }
}
