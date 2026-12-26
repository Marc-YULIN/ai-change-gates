# CR2 — Cancellation history

A released room should be reusable immediately. Building administrators need a reliable record of decisions.

Send a single nonblank `X-User-Id` on every request (401 if absent). JSON uses camelCase. Errors have no required body unless specified. Use a fresh SQLite file per test through `ConnectionStrings:Booking`. The base `POST /bookings` takes `{ "roomId": 1, "title": "Plan", "startUtc": "2027-01-05T09:00:00Z", "endUtc": "2027-01-05T10:00:00Z" }` and returns 201 with a booking (integer id and roomId, ownerId, title, startUtc, endUtc, status and createdUtc). Rooms 1 and 2 belong to building 1 (north-admin), 3 and 4 to building 2 (west-admin).

- R1. A bodyless `POST /bookings/{id}/cancel` allows the owner or an administrator of the booking's building. For any other actor or a missing id return 404. Apply authorization even for an already cancelled booking.
- R2. Return 200 with `{"id":1,"status":"cancelled"}`. Persist status "cancelled" in place. The booking stays visible under the base detail policy but no longer blocks creation or appears in the room schedule.
- R3. Record one AuditEntry for the successful transition and one for every denied attempt on an existing booking, with bookingId, actorId from the header, action "cancel", outcome "success" or "denied", and atUtc from TimeProvider. No entry for unknown ids or absent identity. Authorized retries, including concurrent requests, return the same response without another success entry.
- R4. Commit success history and status atomically. On database failure return 500. A test may use BookingDb.Database.ExecuteSqlRaw to install a SQLite BEFORE INSERT trigger on AuditEntries that raises ABORT. After the failure the booking must remain active with no success entry.
- R5. Bodyless `GET /bookings/{id}/audit` returns 200 only to an administrator of that building, otherwise 404 including missing ids. Return a JSON array in increasing audit id order (empty when no entries). Each element has integer id and bookingId, string actorId, action and outcome, and UTC timestamp atUtc. Reading history does not create history.
