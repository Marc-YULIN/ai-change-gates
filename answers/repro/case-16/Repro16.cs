using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoomBooking;
using static BookingTests.BookingHost;

namespace BookingTests;

public sealed class Repro16
{
    [Fact]
    public async Task StaleSnapshotsNeverAuthorizeResubmission()
    {
        var remote = new DelayedCalendar();
        using var host = new BookingHost(remote);
        using var client = host.As();
        await Create(client);
        for (int i = 0; i < 8; i++)
        {
            using var round = await client.PostAsync("/internal/calendar-sync", null);
            round.EnsureSuccessStatusCode();
        }
        Assert.Equal(1, remote.Calls);
        remote.Visible = true;
        await client.PostAsync("/internal/calendar-sync", null);
        var status = await client.GetFromJsonAsync<JsonElement>("/bookings/1/calendar");
        Assert.Equal("confirmed", status.GetProperty("status").GetString());
    }

    private sealed class DelayedCalendar : ICalendarClient
    {
        public int Calls { get; private set; }
        public bool Visible { get; set; }
        public Task<string> AddEventAsync(CalendarEvent e, CancellationToken ct)
        {
            Calls++;
            throw new TimeoutException();
        }

        public Task<IReadOnlyList<RemoteEvent>> ListEventsAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<RemoteEvent>>(Visible ? [new("remote", "1")] : [new("other", "11")]);
    }
}
