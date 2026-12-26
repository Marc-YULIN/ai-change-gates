# CR1 — Calendar delivery

People need a calendar entry for each reservation. The external calendar accepts duplicate submissions and offers no idempotency key.

Send a single nonblank `X-User-Id` on every request (401 if absent). JSON uses camelCase. Errors have no required body unless specified. Use a fresh SQLite file per test through `ConnectionStrings:Booking`. The base `POST /bookings` takes `{ "roomId": 1, "title": "Plan", "startUtc": "2027-01-05T09:00:00Z", "endUtc": "2027-01-05T10:00:00Z" }` and returns 201 with a booking (integer id and roomId, ownerId, title, startUtc, endUtc, status and createdUtc). Rooms 1 and 2 belong to building 1 (north-admin), 3 and 4 to building 2 (west-admin).

- R1. A newly committed booking starts pending. Only an authenticated, bodyless `POST /internal/calendar-sync` triggers a round. Process all active bookings present at round start, attempting each pending item at most once per round. Return 200 with integer counts `{"pending":0,"confirmed":1,"uncertain":0}` for that cohort after processing, including previously confirmed bookings. No automatic background work.
- R2. Bodyless `GET /bookings/{id}/calendar` returns 200 with `{"status":"pending"}` (pending, confirmed or uncertain) for the owner or that building's admin. Return 404 for a missing or inaccessible booking. State must survive a new request and application restart with the same database.
- R3. Call the injected singleton `ICalendarClient.AddEventAsync` with the invariant decimal booking id as BookingReference and the exact title, UTC interval and room. A returned remote id confirms delivery. A TimeoutException or OperationCanceledException leaves the outcome uncertain. Only positive evidence from ListEventsAsync (a RemoteEvent with the same reference) may then confirm it on a subsequent round. Lists may be stale indefinitely. Never resubmit an uncertain or confirmed booking. A list timeout leaves state unchanged.
- R4. CalendarRejectedException from an add guarantees no event was created. Leave it pending for a later round. Finish processing other bookings even after a rejection or timeout.
- R5. Concurrent rounds sharing the same database must not submit the same pending booking twice, even while a call is outstanding. A round may skip work already in progress. It may report that work as uncertain.

Tests can replace ICalendarClient in WebApplicationFactory services, hold an add open with a task, return snapshots or throw the specified exceptions. A successful add need not be immediately visible in a list.
