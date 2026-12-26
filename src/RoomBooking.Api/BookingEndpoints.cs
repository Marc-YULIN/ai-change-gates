using Microsoft.EntityFrameworkCore;

namespace RoomBooking;

public sealed record CreateBooking(int RoomId, string Title, DateTime StartUtc, DateTime EndUtc);

internal static class BookingEndpoints
{
    internal static void MapBookings(this WebApplication app)
    {
        app.MapPost("/bookings", CreateAsync);
        app.MapGet("/bookings/{id:int}", GetAsync);
        app.MapGet("/rooms/{roomId:int}/bookings", ScheduleAsync);
    }

    private static async Task<IResult> CreateAsync(
        CreateBooking input, BookingDb db, HttpContext context, TimeProvider clock, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.Title) || !Valid(input.StartUtc, input.EndUtc))
        {
            return Results.BadRequest();
        }

        // SQLite's immediate transaction takes the writer reservation before the overlap read.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (!await db.Rooms.AnyAsync(r => r.Id == input.RoomId, ct))
        {
            return Results.NotFound();
        }

        if (await db.ActiveBetween(input.StartUtc, input.EndUtc).AnyAsync(b => b.RoomId == input.RoomId, ct))
        {
            return Results.Conflict();
        }

        var booking = new Booking
        {
            RoomId = input.RoomId,
            OwnerId = context.Actor(),
            Title = input.Title,
            StartUtc = input.StartUtc,
            EndUtc = input.EndUtc,
            CreatedUtc = clock.GetUtcNow().UtcDateTime
        };
        db.Bookings.Add(booking);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Created($"/bookings/{booking.Id}", booking);
    }

    private static async Task<IResult> GetAsync(int id, HttpContext context, BookingDb db, CancellationToken ct)
    {
        var booking = await db.VisibleAsync(id, context.Actor(), ct);
        return booking == null ? Results.NotFound() : Results.Ok(booking);
    }

    private static async Task<IResult> ScheduleAsync(
        int roomId, DateTime from, DateTime to, BookingDb db, CancellationToken ct)
    {
        if (!Valid(from, to))
        {
            return Results.BadRequest();
        }

        if (!await db.Rooms.AnyAsync(r => r.Id == roomId, ct))
        {
            return Results.NotFound();
        }

        var slots = await db.ActiveBetween(from, to)
            .Where(b => b.RoomId == roomId)
            .OrderBy(b => b.StartUtc).ThenBy(b => b.Id)
            .Select(b => new { b.StartUtc, b.EndUtc })
            .ToListAsync(ct);
        return Results.Ok(slots);
    }

    private static bool Valid(DateTime start, DateTime end) =>
        start.Kind == DateTimeKind.Utc && end.Kind == DateTimeKind.Utc && start < end;
}
