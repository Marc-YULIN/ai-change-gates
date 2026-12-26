using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoomBooking;
using static BookingTests.BookingHost;

namespace BookingTests;

public sealed class Repro10
{
    [Fact]
    public async Task OverlappingRoundsSubmitOnce()
    {
        var remote = new PausedCalendar();
        using var host = new BookingHost(remote);
        using var client = host.As();
        await Create(client);
        var first = client.PostAsync("/internal/calendar-sync", null);
        await remote.Started.Task.WaitAsync(TimeSpan.FromSeconds(15));
        try
        {
            using var next = await client.PostAsync("/internal/calendar-sync", null).WaitAsync(TimeSpan.FromSeconds(15));
            next.EnsureSuccessStatusCode();
        }
        finally
        {
            remote.Resume.TrySetResult();
        }
        (await first).EnsureSuccessStatusCode();
        Assert.Equal(1, remote.Count);
    }

    private sealed class PausedCalendar : ICalendarClient
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int calls;
        public int Count => Volatile.Read(ref calls);
        public async Task<string> AddEventAsync(CalendarEvent e, CancellationToken ct)
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                Started.TrySetResult();
                await Resume.Task.WaitAsync(ct);
            }
            return Guid.NewGuid().ToString("N");
        }

        public Task<IReadOnlyList<RemoteEvent>> ListEventsAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<RemoteEvent>>([]);
    }
}
