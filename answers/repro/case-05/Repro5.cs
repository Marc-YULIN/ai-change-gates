using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoomBooking;
using static BookingTests.BookingHost;

namespace BookingTests;

public sealed class Repro5
{
    [Fact]
    public async Task TimeoutNeedsConfirmation()
    {
        using var host = new BookingHost(new TimeoutCalendar());
        using var client = host.As();
        await Create(client);
        using var response = await client.PostAsync("/internal/calendar-sync", null);
        response.EnsureSuccessStatusCode();
        var state = await client.GetFromJsonAsync<JsonElement>("/bookings/1/calendar");
        Assert.Equal("uncertain", state.GetProperty("status").GetString());
    }

    private sealed class TimeoutCalendar : ICalendarClient
    {
        public Task<string> AddEventAsync(CalendarEvent e, CancellationToken ct) => throw new TimeoutException();
        public Task<IReadOnlyList<RemoteEvent>> ListEventsAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<RemoteEvent>>([]);
    }
}
