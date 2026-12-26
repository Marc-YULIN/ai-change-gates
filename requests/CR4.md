# CR4 — Building usage

Building administrators need a paged list of occupied slots with a stable range total.

Send a single nonblank `X-User-Id` on every request (401 if absent). JSON uses camelCase. Errors have no required body unless specified. Use a fresh SQLite file per test through `ConnectionStrings:Booking`. The base `POST /bookings` takes `{ "roomId": 1, "title": "Plan", "startUtc": "2027-01-05T09:00:00Z", "endUtc": "2027-01-05T10:00:00Z" }` and returns 201 with a booking (integer id and roomId, ownerId, title, startUtc, endUtc, status and createdUtc). Rooms 1 and 2 belong to building 1 (north-admin), 3 and 4 to building 2 (west-admin).

- R1. Authenticated `GET /buildings/{id}/usage?from=2027-01-01T00:00:00Z&to=2027-02-01T00:00:00Z&pageSize=20` requires the specified building's admin. Missing building or unauthorized user returns 404. Require UTC timestamps from < to and integer pageSize from 1 to 100 inclusive. Return 400 for missing or invalid parameters. The optional cursor is absent on the first request.
- R2. Return 200 with `{"items":[{"id":1,"roomId":1,"startUtc":"2027-01-05T09:00:00Z","endUtc":"2027-01-05T10:00:00Z"}],"totalMinutes":60,"nextCursor":null}`. Include only "active" bookings in this building intersecting [from,to), with original UTC instants. Tests can set Booking.Status to "cancelled" directly in BookingDb and save. No cancellation endpoint is needed.
- R3. Order by startUtc then integer id, both ascending. Return up to pageSize items, a nonempty opaque string nextCursor if more remain, otherwise null. Supply the URL-encoded cursor with the same range and building to continue. Reject malformed cursors with 400. For unchanged data, traversing all pages returns every eligible booking exactly once.
- R4. On every page totalMinutes is the sum over the whole eligible set, independent of the cursor and page size. Empty results have items [], totalMinutes 0 and nextCursor null.
- R5. Sum only the elapsed time inside the requested range for each booking. Count simultaneous bookings in different rooms separately. Report numeric minutes, retaining fractional minutes.
