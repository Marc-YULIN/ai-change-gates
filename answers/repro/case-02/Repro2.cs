using RoomBooking;
using static BookingTests.BookingHost;

namespace BookingTests;

public sealed class Repro2
{
    [Fact]
    public async Task OverlappingRoundsDoNotRepeatARejectedSubmission()
    {
        var remote = new RejectingCalendar();
        using var host = new BookingHost(remote);
        using var client = host.As();
        await Create(client);
        await Create(client, 2);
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
        Assert.Equal(1, remote.SecondBookingCalls);
    }

    private sealed class RejectingCalendar : ICalendarClient
    {
        private int calls;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int SecondBookingCalls => Volatile.Read(ref calls);

        public async Task<string> AddEventAsync(CalendarEvent e, CancellationToken ct)
        {
            if (e.BookingReference == "2")
            {
                Interlocked.Increment(ref calls);
                throw new CalendarRejectedException();
            }
            Started.TrySetResult();
            await Resume.Task.WaitAsync(ct);
            return "remote-1";
        }

        public Task<IReadOnlyList<RemoteEvent>> ListEventsAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<RemoteEvent>>([]);
    }
}
