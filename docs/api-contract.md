# Campus Resource Booking API contract

Readiness and sign-in are implemented in [issue #2](https://github.com/Gvxng/AzureFinalProject/issues/2) and [issue #3](https://github.com/Gvxng/AzureFinalProject/issues/3). The catalog and booking endpoint groups are the baseline for the Member and Admin workstreams. Elias owns the contract handoff with Loukmane and Yanis reviewing it. [Project spec](https://github.com/Gvxng/AzureFinalProject/issues/1)

## Access, dates, and errors

- MVC calls the API over HTTP on the local Docker Compose network. The Visual Studio HTTPS launch profiles and the deployed Azure apps use HTTPS for MVC-to-API requests. The API owns Identity, SQL access, and authorization. MVC holds the 15-minute JWT server-side, signs the browser in with a `Secure`, `HttpOnly` cookie, and sends `Authorization: Bearer <accessToken>` on protected API requests. MVC clears the session on sign-out and prompts for sign-in again if the token expires or the session is unavailable.
- Member endpoints allow Member and Admin accounts. Admin endpoints require the Admin role. Use the validated subject claim to determine booking ownership.
- JSON uses camel case. Resource, category, and booking IDs are positive integers. Catalog `category` filters by category ID. Submit dates in `YYYY-MM-DD` and times in `HH:mm` for Toronto. Return booking timestamps as UTC. Calendar requests use an inclusive Toronto `from` date and an exclusive `to` date, with `10000-01-01` reserved for the end of the final supported range. List endpoints return JSON arrays, including `[]` for an empty result.
- Return `400` for invalid input, `401` for invalid or absent authentication, `403` for denied role or ownership, `404` for unknown resources or bookings, `409` for current-state conflicts, and retryable `503` for temporary lock failures. Token issuance, booking, and catalog errors use `application/problem+json` with a human-readable `title` and numeric `status`. A `400` with validation errors also includes an `errors` object that maps camel-case request field names to arrays of messages. Use the empty string key for a message that applies to the whole request.

## Endpoint groups

| Method and route | Access | Request and response |
|---|---|---|
| `GET /health/ready` | Public readiness | `200` with a `status` of `ready` when SQL is reachable, migrations are applied, and startup seeding has completed. Otherwise `503` with a `status` of `unavailable`. |
| `POST /api/auth/token` | Sign-in | Accepts `email` and `password` as strings. Returns `200` with `accessToken` (string), `expiresInSeconds` (integer, `900`), `roles` (array of role names), and `userId` (Identity account ID). Invalid values or JSON field types return `400` with validation Problem Details keyed by `email` or `password`. Rejected credentials return `401` with a generic Problem Details message. Incomplete Identity initialization or a SQL outage returns `503` with Problem Details. |
| `GET /api/auth/member` | Member or Admin | Returns `204` when the bearer token authorizes Member access. |
| `GET /api/auth/admin` | Admin | Returns `204` for an authorized Admin, `403` for a Member, and `401` for missing or invalid authentication. |
| `GET /api/resources` | Member | Takes optional `search` (case-insensitive name text), `category` (category ID), and `date` (Toronto date). Filters combine, and no match returns `[]`. The date filter includes resources with a future free window of at least 30 minutes during campus hours that day, so a past date returns `[]`. Returns `200` with an array of active resource summaries. A supplied `date` must be a valid `YYYY-MM-DD` date. An otherwise invalid or blank value returns `400` with a `date` validation error. |
| `GET /api/resources/{id}` | Member | Returns `200` with the detail of an active resource. Returns `404` with Problem Details for an unknown or retired resource. |
| `GET /api/categories` | Member | Returns `200` with an array of every seeded category (`id` and `name`), including categories with zero active resources. MVC uses it for the category filter and admin forms. |
| `GET /api/resources/{id}/availability` | Member | Requires `date`. Returns `200` with `resourceId`, `date`, and arrays named `free` and `busy`. Each interval has `startTime` and `endTime` in Toronto `HH:mm` format. `busy` lists Approved bookings within 08:00–20:00, with overlapping or back-to-back bookings merged. `free` lists the gaps of at least 30 minutes that a new booking could use, starting no earlier than the next whole minute after the current time. Pending, Rejected, and Cancelled bookings occupy no time. A missing or invalid `date` returns `400` with a `date` validation error, and an unknown or retired resource returns `404`. |
| `POST /api/bookings` | Member | Accepts `resourceId`, `date`, `startTime`, and `endTime`. Returns `201` and a Pending booking. An identical Pending request from the same owner returns `409` with `existingBookingId`. An overlap with an Approved booking for the same resource returns `409` with a conflict message. |
| `GET /api/bookings/mine` | Member | Returns `200` with an array of the caller’s booking responses and effective statuses. |
| `DELETE /api/bookings/{id}` | Owner | Takes no body. The owner can withdraw a Pending booking before its start or cancel an Approved booking at least 60 minutes before its start. Both actions store `Cancelled`. Returns `204` for success, `400` with an `id` validation error for an invalid ID, `403` when the caller is not the owner (including an Admin), and `404` for an unknown booking. Returns `409` with the effective booking status in `currentStatus` when the booking state or cutoff prevents the action, for example `Expired` or `Approved` within 60 minutes of its start. Returns `503` with `retryable: true` for a lock timeout or deadlock. The API re-reads the booking and its clock after acquiring the resource lock. |
| `POST /api/admin/resources` | Admin | Accepts the resource write body. Returns `201` with the created resource detail. |
| `PUT /api/admin/resources/{id}` | Admin | Accepts the resource write body. Returns `200` with the updated resource detail. |
| `DELETE /api/admin/resources/{id}` | Admin | Takes no body. Retires an eligible resource and returns `204`. Repeating retirement also returns `204`. Returns `404` for an unknown resource, `409` with a reason if a Pending booking starts in the future or an Approved booking ends in the future, and `503` with `retryable: true` for a resource lock timeout or deadlock. |
| `GET /api/admin/bookings` | Admin | Returns `200` with Pending bookings whose start is in the future, ordered by start and then ID. Each response includes `ownerId` (the Identity account ID as a string). |
| `GET /api/admin/bookings/{id}` | Admin | Returns `200` with the booking, its effective status, and `ownerId`. Use this to check the outcome after an interrupted decision. |
| `POST /api/admin/bookings/{id}/approve` | Admin | Takes no request body. Returns `200` with the Approved booking response. An overlap with an Approved booking returns `409` and preserves Pending. |
| `POST /api/admin/bookings/{id}/reject` | Admin | Takes no request body. Returns `200` with the Rejected booking response. |
| `GET /api/admin/calendar` | Admin | Requires `from` and `to` as query parameters. Returns `200` with an array of booking responses whose intervals intersect the date range, including booking history for retired resources. Bookings are ordered by start and then ID, and each status is the effective status. Returns `400` with a `from` or `to` validation error for a missing or invalid date, when `to` is not after `from`, or when the range exceeds 31 days. A Member receives `403`. |

## Shared payloads

A **resource summary** contains `id` (integer), `name` (string), and `category` (object with integer `id` and string `name`). A **resource detail** adds `description` (string).

The **resource write body** requires `name` (non-blank string), `categoryId` (positive integer from the seed), and `description` (string, empty when there is no description). The category filter and admin forms use the IDs and labels from the fixed category seed, including categories with zero active resources. [Resource category seed](../src/CampusResourceBooking.Api/Data/BookingDbContext.cs)

Both resource writes trim `name` and `description`. `name` allows up to 100 characters and `description` up to 500. Invalid input returns `400` with validation errors keyed by `name`, `categoryId`, or `description`. A category ID that is not in the seed also returns the `categoryId` error. `POST` returns a `Location` header for `/api/resources/{id}`. `PUT` returns `400` for an invalid resource ID, `404` for an unknown resource, and `409` for a retired resource. A Member receives `403` for both writes.

A booking response includes `id`, `resourceId`, `resourceName`, `startUtc`, `endUtc`, and `status`. Status values are `Pending`, `Approved`, `Rejected`, `Cancelled`, and `Expired`. Booking creation and My Bookings include `ownerAction` as `Withdraw` or `Cancel` when the API clock allows the action at response time. Both owner actions produce `Cancelled`. Derive `Expired` when a request remains pending at its start. Only Approved bookings reserve time. [Project spec](https://github.com/Gvxng/AzureFinalProject/issues/1)

New bookings must start in the future, last at least 30 minutes, and fit within 08:00–20:00 on a single Toronto date. Use start-inclusive, end-exclusive intervals so back-to-back bookings do not conflict. Admin approval and rejection require a Pending booking before its start. Return `409` if the booking is no longer eligible for the action. [Project spec](https://github.com/Gvxng/AzureFinalProject/issues/1)

Both review actions return `400` with an `id` validation error for an invalid booking ID, `404` for an unknown booking, and `503` with `retryable: true` for a lock timeout or deadlock. A review conflict returns `409` Problem Details with the effective booking status in `currentStatus` (for example, `Pending` for an overlap or `Expired` when the review window has closed). A failed review leaves the persisted booking state intact.

## Request and response examples

`POST /api/auth/token` with an example account and placeholder password.

```json
{"email":"member@example.test","password":"<synthetic-password>"}
```

`200 OK` with a placeholder JWT.

```json
{"accessToken":"<example-jwt>","expiresInSeconds":900,"roles":["Member"],"userId":"<identity-id>"}
```

`GET /api/resources?category=2` returns `200 OK` with resource summaries.

```json
[{"id":10,"name":"Study Room 2","category":{"id":2,"name":"Study room"}}]
```

`POST /api/admin/resources` and `PUT /api/admin/resources/10` use the same request shape.

```json
{"name":"Study Room 2","categoryId":2,"description":"Seats four."}
```

Both writes return the same resource detail shape as `GET /api/resources/10`.

```json
{"id":10,"name":"Study Room 2","category":{"id":2,"name":"Study room"},"description":"Seats four."}
```

A `400` response for an unknown or invalid category ID gives MVC the field and its message.

```json
{"title":"One or more validation errors occurred.","status":400,"errors":{"categoryId":["Select a valid resource category."]}}
```

`POST /api/bookings` for a local Toronto interval

```json
{"resourceId":10,"date":"2026-12-07","startTime":"09:00","endTime":"09:30"}
```

`201 Created`

```json
{"id":42,"resourceId":10,"resourceName":"Study Room 2","startUtc":"2026-12-07T14:00:00Z","endUtc":"2026-12-07T14:30:00Z","status":"Pending","ownerAction":"Withdraw"}
```

`GET /api/admin/bookings` returns a review list with an `ownerId` on each booking.

```json
[{"id":42,"resourceId":10,"resourceName":"Study Room 2","startUtc":"2026-12-07T14:00:00Z","endUtc":"2026-12-07T14:30:00Z","status":"Pending","ownerId":"example-identity-id"}]
```

`GET /api/admin/calendar?from=2026-12-07&to=2026-12-14` returns an array of base booking responses for the Toronto week. The optional `ownerAction` is specific to owner responses. Each range boundary uses the first valid instant of its Toronto date. Use `to=10000-01-01` as the exclusive boundary to include the last supported date, `9999-12-31`. The 31-day limit still applies.

`GET /api/resources/10/availability?date=2026-12-07`

```json
{"resourceId":10,"date":"2026-12-07","free":[{"startTime":"08:00","endTime":"10:00"},{"startTime":"10:30","endTime":"20:00"}],"busy":[{"startTime":"10:00","endTime":"10:30"}]}
```

For an existing Pending request from the same owner for the same resource and interval, return `409` with `existingBookingId` in the Problem Details body. Different members may each submit a Pending request for the same free interval. A conflict with an Approved booking uses `409` and omits `existingBookingId`. If both conflicts apply, return the Approved-overlap response so the caller knows the time is reserved. The existing request keeps its Pending status. If the resource lock times out or is deadlocked, return `503` with a retryable flag. The readiness response uses the simpler `status` body shown above.

```json
{"title":"A matching request is already pending","status":409,"existingBookingId":42}
```

```json
{"title":"Booking is temporarily unavailable","status":503,"retryable":true}
```

For sign-in with rejected credentials, return `401` with `{"title":"Invalid email or password.","status":401}`. Use the same message for an unknown email and an incorrect password.
