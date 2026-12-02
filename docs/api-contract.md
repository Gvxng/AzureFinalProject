# Campus Resource Booking API contract

The readiness endpoint is implemented in [issue #2](https://github.com/Gvxng/AzureFinalProject/issues/2). The remaining endpoint groups are the baseline for team review before the Member and Admin workstreams implement them. Elias owns the contract handoff with Loukmane and Yanis reviewing it. [Project spec](https://github.com/Gvxng/AzureFinalProject/issues/1)

## Access, dates, and errors

- MVC calls the API over HTTP on the local Docker Compose network. The Visual Studio HTTPS launch profiles and the deployed Azure apps use HTTPS for MVC-to-API requests. The API owns Identity, SQL access, and authorization. MVC will hold the 15-minute JWT server-side and sign the browser in with a cookie.
- Member endpoints allow Member and Admin accounts. Admin endpoints require the Admin role. Use the validated subject claim to determine booking ownership.
- JSON uses camel case. Resource, category, and booking IDs are positive integers. Catalog `category` filters by category ID. Submit dates in `YYYY-MM-DD` and times in `HH:mm` for Toronto. Return booking timestamps as UTC. Calendar requests use an inclusive Toronto `from` date and an exclusive `to` date. List endpoints return JSON arrays, including `[]` for an empty result.
- Return `400` for invalid input, `401` for invalid or absent authentication, `403` for denied role or ownership, `404` for unknown resources or bookings, `409` for current-state conflicts, and retryable `503` for temporary lock failures. Token issuance, booking, and catalog errors use `application/problem+json` with a human-readable `title` and numeric `status`. A `400` with validation errors also includes an `errors` object that maps camel-case request field names to arrays of messages. Use the empty string key for a message that applies to the whole request.

## Endpoint groups

| Method and route | Access | Request and response |
|---|---|---|
| `GET /health/ready` | Public readiness | `200` with a `status` of `ready` when SQL and the initial migration are ready. Otherwise `503` with a `status` of `unavailable`. |
| `POST /api/auth/token` | Sign-in | Accepts `email` and `password` as strings. Returns `200` with `accessToken` (string), `expiresInSeconds` (integer, `900`), and `roles` (array of `Member` or `Admin` strings). Invalid input returns `400` with validation Problem Details. Rejected credentials return `401` with a generic Problem Details message. |
| `GET /api/resources` | Member | Takes optional `search` (name text), `category` (category ID), and `date` (Toronto date). Returns `200` with an array of active resource summaries. |
| `GET /api/resources/{id}` | Member | Returns `200` with the resource detail. |
| `GET /api/resources/{id}/availability` | Member | Accepts `date`. Returns `200` with `resourceId`, `date`, and arrays named `free` and `busy`. Each interval has `startTime` and `endTime` in Toronto `HH:mm` format. |
| `POST /api/bookings` | Member | Accepts `resourceId`, `date`, `startTime`, and `endTime`. Returns `201` and a Pending booking. An identical Pending request from the same owner returns `409` with `existingBookingId`. An overlap with an Approved booking for the same resource returns `409` with a conflict message. |
| `GET /api/bookings/mine` | Member | Returns `200` with an array of the caller’s booking responses and effective statuses. |
| `DELETE /api/bookings/{id}` | Owner | Withdraws or cancels within the applicable window. Returns `204`. |
| `POST /api/admin/resources` | Admin | Accepts the resource write body. Returns `201` with the created resource detail. |
| `PUT /api/admin/resources/{id}` | Admin | Accepts the resource write body. Returns `200` with the updated resource detail. |
| `DELETE /api/admin/resources/{id}` | Admin | Retires an eligible resource and returns `204`. Bookings that block retirement return `409`. |
| `GET /api/admin/bookings` | Admin | Returns `200` with an array of booking responses that also include `ownerId` (the Identity account ID as a string). |
| `POST /api/admin/bookings/{id}/approve` | Admin | Takes no request body. Returns `200` with the Approved booking response. An overlap returns `409` and preserves Pending. |
| `POST /api/admin/bookings/{id}/reject` | Admin | Takes no request body. Returns `200` with the Rejected booking response. |
| `GET /api/admin/calendar` | Admin | Accepts `from` and `to`. Returns `200` with an array of booking responses whose intervals intersect the date range, including booking history for retired resources. |

## Shared payloads

A **resource summary** contains `id` (integer), `name` (string), and `category` (object with integer `id` and string `name`). A **resource detail** adds `description` (string).

The **resource write body** requires `name` (non-blank string), `categoryId` (positive integer from the seed), and `description` (string, empty when there is no description). The category filter and admin forms use the IDs and labels from the fixed category seed, including categories with zero active resources. [Resource category seed](../src/CampusResourceBooking.Api/Data/BookingDbContext.cs)

A booking response includes `id`, `resourceId`, `resourceName`, `startUtc`, `endUtc`, and `status`. Status values are `Pending`, `Approved`, `Rejected`, `Cancelled`, and `Expired`. Both owner actions produce `Cancelled`. Derive `Expired` when a request remains pending at its start. Only Approved bookings reserve time. [Project spec](https://github.com/Gvxng/AzureFinalProject/issues/1)

## Request and response examples

`GET /api/resources?category=2` returns `200 OK` with resource summaries.

```json
[{"id":12,"name":"Study Room 2","category":{"id":2,"name":"Study room"}}]
```

`POST /api/admin/resources` and `PUT /api/admin/resources/12` use the same request shape.

```json
{"name":"Study Room 2","categoryId":2,"description":"Seats four."}
```

Both writes return the same resource detail shape as `GET /api/resources/12`.

```json
{"id":12,"name":"Study Room 2","category":{"id":2,"name":"Study room"},"description":"Seats four."}
```

A `400` response for an unknown or invalid category ID gives MVC the field and its message.

```json
{"title":"One or more validation errors occurred.","status":400,"errors":{"categoryId":["Select a valid resource category."]}}
```

`POST /api/bookings` for a local Toronto interval

```json
{"resourceId":12,"date":"2026-12-07","startTime":"09:00","endTime":"09:30"}
```

`201 Created`

```json
{"id":42,"resourceId":12,"resourceName":"Study Room 2","startUtc":"2026-12-07T14:00:00Z","endUtc":"2026-12-07T14:30:00Z","status":"Pending"}
```

`GET /api/resources/12/availability?date=2026-12-07`

```json
{"resourceId":12,"date":"2026-12-07","free":[{"startTime":"08:00","endTime":"10:00"},{"startTime":"10:30","endTime":"20:00"}],"busy":[{"startTime":"10:00","endTime":"10:30"}]}
```

For an existing Pending request from the same owner for the same resource and interval, return `409` with `existingBookingId` in the Problem Details body. Different members may each submit a Pending request for the same free interval. A conflict with an Approved booking uses `409` and omits `existingBookingId`. If the resource lock times out or is deadlocked, return `503` with a retryable flag. The readiness response uses the simpler `status` body shown above.

```json
{"title":"A matching request is already pending","status":409,"existingBookingId":42}
```

```json
{"title":"Booking is temporarily unavailable","status":503,"retryable":true}
```

For sign-in with rejected credentials, return `401` with `{"title":"Invalid email or password.","status":401}`. Use the same message for an unknown email and an incorrect password.
