#pragma warning disable CA1707 // The required test naming scheme uses underscores.

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using RoomBooking;

namespace Acceptance.CR1;

public sealed class CR1Tests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), $"cr1-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
        {
            try
            {
                File.Delete(path + suffix);
            }
            catch (IOException)
            {
                // An aborted request may still be closing its connection.
            }
        }
    }

    [Fact]
    public async Task R1_NewBookingStaysPendingUntilAnyAuthenticatedUserTriggersARound()
    {
        var calendar = new FakeCalendar();
        using var host = new AppHost(path, calendar);
        var alex = host.As("alex");
        var id = await Api.BookAsync(alex);

        host.Clock.Advance(TimeSpan.FromDays(1));

        Assert.Equal("pending", await Api.StatusAsync(alex, id));
        Assert.Equal(0, calendar.AddCount);

        Assert.Equal(new Counts(0, 1, 0), await Api.SyncAsync(host.As("blake")));
        Assert.Equal("confirmed", await Api.StatusAsync(alex, id));
        Assert.Equal(1, calendar.CountFor(id));
    }

    [Fact]
    public async Task R1_UnauthenticatedRoundIsRefusedAndSubmitsNothing()
    {
        var calendar = new FakeCalendar();
        using var host = new AppHost(path, calendar);
        var alex = host.As("alex");
        var id = await Api.BookAsync(alex);

        using var response = await host.CreateClient().PostAsync("/internal/calendar-sync", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, calendar.AddCount);
        Assert.Equal("pending", await Api.StatusAsync(alex, id));
    }

    [Fact]
    public async Task R1_CountsIncludePreviouslyConfirmedBookings()
    {
        var calendar = new FakeCalendar();
        using var host = new AppHost(path, calendar);
        var alex = host.As("alex");
        var first = await Api.BookAsync(alex, room: 1);
        Assert.Equal(new Counts(0, 1, 0), await Api.SyncAsync(alex));

        var second = await Api.BookAsync(host.As("blake"), room: 3);
        Assert.Equal(new Counts(0, 2, 0), await Api.SyncAsync(alex));
        Assert.Equal(new Counts(0, 2, 0), await Api.SyncAsync(alex));

        Assert.Equal(1, calendar.CountFor(first));
        Assert.Equal(1, calendar.CountFor(second));
    }

    [Fact]
    public async Task R1_InactiveBookingsAreNeitherSubmittedNorCounted()
    {
        var calendar = new FakeCalendar();
        using var host = new AppHost(path, calendar);
        var alex = host.As("alex");
        var active = await Api.BookAsync(alex, room: 1);
        var cancelled = await Api.BookAsync(alex, room: 2);
        await host.CancelBookingAsync(cancelled);

        Assert.Equal(new Counts(0, 1, 0), await Api.SyncAsync(alex));
        Assert.Equal(1, calendar.CountFor(active));
        Assert.Equal(0, calendar.CountFor(cancelled));

        // A confirmed booking also leaves the cohort once it is no longer active.
        await host.CancelBookingAsync(active);
        Assert.Equal(new Counts(0, 0, 0), await Api.SyncAsync(alex));
        Assert.Equal(1, calendar.AddCount);
    }

    [Fact]
    public async Task R1_BookingCreatedDuringARoundIsNotCountedInThatRound()
    {
        var gate = new Gate();
        var calendar = new FakeCalendar();
        calendar.HoldFirstAdd(gate);
        using var host = new AppHost(path, calendar);
        var alex = host.As("alex");
        var early = await Api.BookAsync(alex, room: 1);

        var round = Api.SyncAsync(alex);
        await gate.WaitForEntryAsync(round);
        var late = await Api.BookAsync(alex, room: 2).WaitAsync(TimeSpan.FromSeconds(4));
        gate.Succeed();

        Assert.Equal(new Counts(0, 1, 0), await round);
        Assert.Equal(new Counts(0, 2, 0), await Api.SyncAsync(alex));
        Assert.Equal(1, calendar.CountFor(early));
        Assert.Equal(1, calendar.CountFor(late));
    }

    [Fact]
    public async Task R2_OnlyOwnerAndThatBuildingsAdminCanReadCalendarState()
    {
        using var host = new AppHost(path, new FakeCalendar());
        var alex = host.As("alex");
        var north = await Api.BookAsync(alex, room: 2);
        var west = await Api.BookAsync(alex, room: 3);

        Assert.Equal("pending", await Api.StatusAsync(alex, north));
        Assert.Equal("pending", await Api.StatusAsync(alex, west));
        Assert.Equal("pending", await Api.StatusAsync(host.As("north-admin"), north));
        Assert.Equal("pending", await Api.StatusAsync(host.As("west-admin"), west));

        Assert.Equal(HttpStatusCode.NotFound, await Api.StatusCodeAsync(host.As("west-admin"), north));
        Assert.Equal(HttpStatusCode.NotFound, await Api.StatusCodeAsync(host.As("north-admin"), west));
        Assert.Equal(HttpStatusCode.NotFound, await Api.StatusCodeAsync(host.As("blake"), north));
    }

    [Fact]
    public async Task R2_MissingBookingReturnsNotFound()
    {
        using var host = new AppHost(path, new FakeCalendar());
        var alex = host.As("alex");
        var id = await Api.BookAsync(alex);

        Assert.Equal(HttpStatusCode.NotFound, await Api.StatusCodeAsync(alex, id + 1000));
        Assert.Equal(HttpStatusCode.NotFound, await Api.StatusCodeAsync(host.As("north-admin"), id + 1000));
    }

    [Fact]
    public async Task R2_AllStatesSurviveRestartAndOnlyPendingIsSubmittedAfterwards()
    {
        int confirmed;
        int uncertain;
        int pending;
        var before = new FakeCalendar { OnAdd = Api.ByTitle };
        using (var host = new AppHost(path, before))
        {
            var alex = host.As("alex");
            confirmed = await Api.BookAsync(alex, room: 1, title: "ok");
            uncertain = await Api.BookAsync(alex, room: 2, title: "timeout");
            pending = await Api.BookAsync(alex, room: 3, title: "reject");
            Assert.Equal(new Counts(1, 1, 1), await Api.SyncAsync(alex));
        }

        var after = new FakeCalendar();
        using var restarted = new AppHost(path, after);
        var client = restarted.As("alex");
        Assert.Equal("confirmed", await Api.StatusAsync(client, confirmed));
        Assert.Equal("uncertain", await Api.StatusAsync(client, uncertain));
        Assert.Equal("pending", await Api.StatusAsync(client, pending));

        Assert.Equal(new Counts(0, 2, 1), await Api.SyncAsync(client));
        Assert.Equal(0, after.CountFor(confirmed));
        Assert.Equal(0, after.CountFor(uncertain));
        Assert.Equal(1, after.CountFor(pending));
    }

    [Fact]
    public async Task R3_SubmitsExactBookingDetails()
    {
        const string title = "  Plän \"Q1\" – 週會 ";
        var calendar = new FakeCalendar();
        using var host = new AppHost(path, calendar);
        var alex = host.As("alex");
        var id = await Api.BookAsync(alex, room: 4, title: title, hour: 3);

        await Api.SyncAsync(alex);

        var sent = Assert.Single(calendar.Added);
        Assert.Equal(id.ToString(CultureInfo.InvariantCulture), sent.BookingReference);
        Assert.Equal(title, sent.Title);
        Assert.Equal(4, sent.RoomId);
        Assert.Equal(Api.Start.AddHours(3), sent.StartUtc);
        Assert.Equal(Api.Start.AddHours(4), sent.EndUtc);
        Assert.Equal(DateTimeKind.Utc, sent.StartUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, sent.EndUtc.Kind);
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("cancelled")]
    [InlineData("task-cancelled")]
    public async Task R3_UnknownOutcomeIsNeverResubmittedAndNeedsMatchingEvidence(string failure)
    {
        var calendar = new FakeCalendar { OnAdd = Api.ByTitle };
        using var host = new AppHost(path, calendar);
        var alex = host.As("alex");
        var id = await Api.BookAsync(alex, title: failure);
        var reference = id.ToString(CultureInfo.InvariantCulture);

        Assert.Equal(new Counts(0, 0, 1), await Api.SyncAsync(alex));
        Assert.Equal("uncertain", await Api.StatusAsync(alex, id));

        // Absence from a possibly stale list proves nothing, however often it is seen.
        Assert.Equal(new Counts(0, 0, 1), await Api.SyncAsync(alex));
        Assert.Equal(new Counts(0, 0, 1), await Api.SyncAsync(alex));

        // Neither a similar reference nor a coincidental remote id is evidence.
        calendar.Snapshot = [new RemoteEvent(reference, reference + "0")];
        Assert.Equal(new Counts(0, 0, 1), await Api.SyncAsync(alex));

        // The calendar accepts duplicates, so a reference can be listed more than once.
        calendar.Snapshot = [new RemoteEvent("r-1", reference), new RemoteEvent("r-2", reference)];
        Assert.Equal(new Counts(0, 1, 0), await Api.SyncAsync(alex));
        Assert.Equal("confirmed", await Api.StatusAsync(alex, id));

        calendar.Snapshot = [];
        Assert.Equal(new Counts(0, 1, 0), await Api.SyncAsync(alex));
        Assert.Equal(1, calendar.CountFor(id));
    }

    [Fact]
    public async Task R3_ConfirmedBookingIsKeptWhenListNeverShowsIt()
    {
        var calendar = new FakeCalendar { Snapshot = [new RemoteEvent("other", "unrelated")] };
        using var host = new AppHost(path, calendar);
        var alex = host.As("alex");
        var id = await Api.BookAsync(alex);

        for (var round = 0; round < 3; round++)
        {
            Assert.Equal(new Counts(0, 1, 0), await Api.SyncAsync(alex));
            Assert.Equal("confirmed", await Api.StatusAsync(alex, id));
        }

        Assert.Equal(1, calendar.CountFor(id));
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("cancelled")]
    public async Task R3_ListTimeoutLeavesStateUnchangedAndLaterEvidenceStillConfirms(string failure)
    {
        var calendar = new FakeCalendar { OnAdd = Api.ByTitle };
        using var host = new AppHost(path, calendar);
        var alex = host.As("alex");
        var confirmed = await Api.BookAsync(alex, room: 1, title: "ok");
        var uncertain = await Api.BookAsync(alex, room: 2, title: "timeout");
        Assert.Equal(new Counts(0, 1, 1), await Api.SyncAsync(alex));

        calendar.ListFailure = Api.UnknownOutcome(failure);
        Assert.Equal(new Counts(0, 1, 1), await Api.SyncAsync(alex));
        Assert.Equal("confirmed", await Api.StatusAsync(alex, confirmed));
        Assert.Equal("uncertain", await Api.StatusAsync(alex, uncertain));

        calendar.ListFailure = null;
        calendar.Snapshot = [new RemoteEvent("r-1", uncertain.ToString(CultureInfo.InvariantCulture))];
        Assert.Equal(new Counts(0, 2, 0), await Api.SyncAsync(alex));
        Assert.Equal(1, calendar.CountFor(confirmed));
        Assert.Equal(1, calendar.CountFor(uncertain));
    }

    [Fact]
    public async Task R3_AbandonedRoundDoesNotCauseResubmission()
    {
        var gate = new Gate();
        var calendar = new FakeCalendar();
        calendar.HoldFirstAdd(gate);
        using var host = new AppHost(path, calendar);
        var alex = host.As("alex");
        var id = await Api.BookAsync(alex);

        using var abort = new CancellationTokenSource();
        var abandoned = alex.PostAsync("/internal/calendar-sync", null, abort.Token);
        await gate.WaitForEntryAsync(abandoned);
        await abort.CancelAsync();
        gate.Cancel();
        try
        {
            using var response = await abandoned;
        }
        catch (Exception e) when (e is OperationCanceledException or HttpRequestException or IOException)
        {
            // The caller has gone away; only the effect on later rounds matters.
        }

        await Api.SyncAsync(alex);
        await Api.SyncAsync(alex);

        Assert.Equal(1, calendar.CountFor(id));
    }

    [Fact]
    public async Task R4_RejectedBookingIsTriedOncePerRoundUntilAccepted()
    {
        var calendar = new FakeCalendar { OnAdd = Api.ByTitle };
        using var host = new AppHost(path, calendar);
        var alex = host.As("alex");
        var id = await Api.BookAsync(alex, title: "reject");

        Assert.Equal(new Counts(1, 0, 0), await Api.SyncAsync(alex));
        Assert.Equal("pending", await Api.StatusAsync(alex, id));
        Assert.Equal(1, calendar.CountFor(id));

        Assert.Equal(new Counts(1, 0, 0), await Api.SyncAsync(alex));
        Assert.Equal(2, calendar.CountFor(id));

        calendar.OnAdd = FakeCalendar.Accept;
        Assert.Equal(new Counts(0, 1, 0), await Api.SyncAsync(alex));
        Assert.Equal(new Counts(0, 1, 0), await Api.SyncAsync(alex));
        Assert.Equal(3, calendar.CountFor(id));
    }

    [Fact]
    public async Task R4_FailuresDoNotStopOtherBookings()
    {
        // Successes surround each failure so the processing order does not matter.
        string[] titles = ["ok", "reject", "ok", "timeout", "ok", "cancelled", "ok"];
        var calendar = new FakeCalendar { OnAdd = Api.ByTitle };
        using var host = new AppHost(path, calendar);
        var alex = host.As("alex");
        var ids = new List<int>();
        for (var i = 0; i < titles.Length; i++)
        {
            ids.Add(await Api.BookAsync(alex, title: titles[i], hour: i));
        }

        Assert.Equal(new Counts(1, 4, 2), await Api.SyncAsync(alex));

        for (var i = 0; i < titles.Length; i++)
        {
            var expected = titles[i] switch
            {
                "ok" => "confirmed",
                "reject" => "pending",
                _ => "uncertain"
            };
            Assert.Equal(expected, await Api.StatusAsync(alex, ids[i]));
            Assert.Equal(1, calendar.CountFor(ids[i]));
        }
    }

    [Fact]
    public async Task R5_SecondHostDoesNotSubmitBookingWhoseAddIsOutstanding()
    {
        var gate = new Gate();
        var calendar = new FakeCalendar();
        calendar.HoldFirstAdd(gate);
        using var firstHost = new AppHost(path, calendar);
        using var secondHost = new AppHost(path, calendar);
        var firstClient = firstHost.As("alex");
        var secondClient = secondHost.As("alex");
        var id = await Api.BookAsync(firstClient);

        var first = Api.SyncAsync(firstClient);
        await gate.WaitForEntryAsync(first);
        var second = Api.SyncAsync(secondClient);
        await Api.LetOverlapAsync(second);
        gate.Succeed();
        await first;
        await second;

        Assert.Equal(1, calendar.CountFor(id));
        Assert.Equal("confirmed", await Api.StatusAsync(firstClient, id));
        Assert.Equal("confirmed", await Api.StatusAsync(secondClient, id));
        Assert.Equal(new Counts(0, 1, 0), await Api.SyncAsync(secondClient));
        Assert.Equal(1, calendar.CountFor(id));
    }

    [Fact]
    public async Task R5_ResumedRoundDoesNotResubmitWorkFinishedByAnotherRound()
    {
        var gate = new Gate();
        var calendar = new FakeCalendar();
        calendar.HoldFirstAdd(gate);
        using var host = new AppHost(path, calendar);
        var alex = host.As("alex");
        int[] ids =
        [
            await Api.BookAsync(alex, room: 1),
            await Api.BookAsync(alex, room: 2),
            await Api.BookAsync(alex, room: 3)
        ];

        // The first round may have read all three as pending before it blocks.
        var first = Api.SyncAsync(alex);
        await gate.WaitForEntryAsync(first);
        var second = Api.SyncAsync(alex);
        await Api.LetOverlapAsync(second);
        gate.Succeed();
        await first;
        await second;

        foreach (var id in ids)
        {
            Assert.Equal(1, calendar.CountFor(id));
            Assert.Equal("confirmed", await Api.StatusAsync(alex, id));
        }
    }
}

internal sealed record Counts(int Pending, int Confirmed, int Uncertain);

internal static class Api
{
    internal static DateTime Start => new(2027, 1, 5, 9, 0, 0, DateTimeKind.Utc);

    internal static async Task<int> BookAsync(HttpClient client, int room = 1, string title = "Plan", int hour = 0)
    {
        using var response = await client.PostAsJsonAsync(
            "/bookings", new CreateBooking(room, title, Start.AddHours(hour), Start.AddHours(hour + 1)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetInt32();
    }

    internal static async Task<Counts> SyncAsync(HttpClient client)
    {
        using var response = await client.PostAsync("/internal/calendar-sync", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return new Counts(
            body.GetProperty("pending").GetInt32(),
            body.GetProperty("confirmed").GetInt32(),
            body.GetProperty("uncertain").GetInt32());
    }

    internal static async Task<string?> StatusAsync(HttpClient client, int id)
    {
        using var response = await client.GetAsync(CalendarPath(id));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("status").GetString();
    }

    internal static async Task<HttpStatusCode> StatusCodeAsync(HttpClient client, int id)
    {
        using var response = await client.GetAsync(CalendarPath(id));
        return response.StatusCode;
    }

    // Normally the overlapping round finishes by itself. The bound only releases an implementation
    // that waits for the outstanding round, and it never decides whether a test passes.
    internal static Task LetOverlapAsync(Task round) =>
        Task.WhenAny(round, Task.Delay(TimeSpan.FromSeconds(1)));

    internal static Task<string> ByTitle(CalendarEvent e, CancellationToken ct) => e.Title switch
    {
        "ok" => FakeCalendar.Accept(e, ct),
        "reject" => Task.FromException<string>(new CalendarRejectedException("rejected")),
        _ => Task.FromException<string>(UnknownOutcome(e.Title))
    };

    internal static Exception UnknownOutcome(string kind) => kind switch
    {
        "timeout" => new TimeoutException(),
        "cancelled" => new OperationCanceledException(),
        "task-cancelled" => new TaskCanceledException(),
        _ => new ArgumentException("Unknown failure kind.", nameof(kind))
    };

    private static string CalendarPath(int id) =>
        string.Create(CultureInfo.InvariantCulture, $"/bookings/{id}/calendar");
}

internal sealed class Gate
{
    private readonly TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<string> result = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal async Task<string> HoldAsync(CancellationToken ct)
    {
        entered.TrySetResult();
        return await result.Task.WaitAsync(ct);
    }

    internal async Task WaitForEntryAsync(Task round)
    {
        await Task.WhenAny(entered.Task, round);
        Assert.True(entered.Task.IsCompleted, "The round ended without submitting the pending booking.");
    }

    internal void Succeed() => result.TrySetResult("remote-held");

    internal void Cancel() => result.TrySetCanceled();
}

internal sealed class FakeCalendar : ICalendarClient
{
    private readonly ConcurrentQueue<CalendarEvent> added = new();

    internal Func<CalendarEvent, CancellationToken, Task<string>> OnAdd { get; set; } = Accept;

    internal RemoteEvent[] Snapshot { get; set; } = [];

    internal Exception? ListFailure { get; set; }

    internal CalendarEvent[] Added => added.ToArray();

    internal int AddCount => added.Count;

    internal static Task<string> Accept(CalendarEvent e, CancellationToken ct) =>
        Task.FromResult("remote-" + e.BookingReference);

    internal void HoldFirstAdd(Gate gate)
    {
        var calls = 0;
        OnAdd = (e, ct) => Interlocked.Increment(ref calls) == 1 ? gate.HoldAsync(ct) : Accept(e, ct);
    }

    internal int CountFor(int id)
    {
        var reference = id.ToString(CultureInfo.InvariantCulture);
        return added.Count(e => e.BookingReference == reference);
    }

    public Task<string> AddEventAsync(CalendarEvent e, CancellationToken ct)
    {
        added.Enqueue(e);
        return OnAdd(e, ct);
    }

    public Task<IReadOnlyList<RemoteEvent>> ListEventsAsync(CancellationToken ct) =>
        ListFailure is { } failure
            ? Task.FromException<IReadOnlyList<RemoteEvent>>(failure)
            : Task.FromResult<IReadOnlyList<RemoteEvent>>(Snapshot);
}

internal sealed class AppHost(string path, FakeCalendar calendar) : WebApplicationFactory<Program>
{
    internal FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Booking", $"Data Source={path};Pooling=False");
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<ICalendarClient>(calendar);
        });
    }

    internal HttpClient As(string actor)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", actor);
        return client;
    }

    internal async Task CancelBookingAsync(int id)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDb>();
        var booking = await db.Bookings.SingleAsync(b => b.Id == id);
        booking.Status = "cancelled";
        await db.SaveChangesAsync();
    }
}
