using System.Collections.Concurrent;
using System.Globalization;

namespace RoomBooking;

public sealed record CalendarEvent(string BookingReference, string Title, DateTime StartUtc, DateTime EndUtc, int RoomId);
public sealed record RemoteEvent(string Id, string BookingReference);

public interface ICalendarClient
{
    Task<string> AddEventAsync(CalendarEvent e, CancellationToken ct);
    Task<IReadOnlyList<RemoteEvent>> ListEventsAsync(CancellationToken ct);
}

public sealed class CalendarRejectedException : Exception
{
    public CalendarRejectedException() { }
    public CalendarRejectedException(string message) : base(message) { }
    public CalendarRejectedException(string message, Exception innerException) : base(message, innerException) { }
}

public sealed class MemoryCalendar : ICalendarClient
{
    private readonly ConcurrentQueue<RemoteEvent> events = new();
    private long sequence;

    public Task<string> AddEventAsync(CalendarEvent e, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(e);
        ct.ThrowIfCancellationRequested();
        var id = Interlocked.Increment(ref sequence).ToString(CultureInfo.InvariantCulture);
        events.Enqueue(new RemoteEvent(id, e.BookingReference));
        return Task.FromResult(id);
    }

    public Task<IReadOnlyList<RemoteEvent>> ListEventsAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<RemoteEvent>>(events.ToArray());
    }
}
