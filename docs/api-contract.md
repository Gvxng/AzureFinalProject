# Campus Resource Booking API contract

The readiness endpoint is implemented in [issue #2](https://github.com/Gvxng/AzureFinalProject/issues/2). The remaining endpoint groups are the baseline for team review before the Member and Admin workstreams implement them. Elias owns the contract handoff with Loukmane and Yanis reviewing it. [Project spec](https://github.com/Gvxng/AzureFinalProject/issues/1)

## Access, dates, and errors

- MVC calls the API over HTTP. The API owns Identity, SQL access, and authorization. MVC will hold the 15-minute JWT server-side and sign the browser in with a cookie.
- Member endpoints allow Member and Admin accounts. Admin endpoints require the Admin role. Use the validated subject claim to determine booking ownership.
- JSON uses camel case. Resource, category, and booking IDs are positive integers. Catalog `category` filters by category ID. Submit dates in `YYYY-MM-DD` and times in `HH:mm` for Toronto. Return booking timestamps as UTC. Calendar requests use an inclusive Toronto `from` date and an exclusive `to` date. List endpoints return JSON arrays, including `[]` for an empty result.
- Return `400` for invalid input, `401` for invalid or absent authentication, `403` for denied role or ownership, `404` for unknown resources or bookings, `409` for current-state conflicts, and retryable `503` for temporary lock failures. Booking and catalog errors use Problem Details with field errors where applicable.

## Endpoint groups

| Method and route | Access | Request and response |
|---|---|---|
| `GET /health/ready` | Public readiness | `200` with a `status` of `ready` when SQL and the initial migration are ready. Otherwise `503` with a `status` of `unavailable`. |
| `POST /api/auth/token` | Sign-in | Accepts `email` and `password`. Returns `accessToken`, `expiresInSeconds`, and `roles`. |
| `GET /api/resources` | Member | Filters by `search`, `category`, and `date`. Returns active resources with `id`, `name`, and `category`. |
| `GET /api/resources/{id}` | Member | Returns the resource’s summary and `description`. |
| `GET /api/resources/{id}/availability` | Member | Accepts `date`. Returns `resourceId`, `date`, and arrays named `free` and `busy`. Each interval has `startTime` and `endTime` in Toronto `HH:mm` format. |
| `POST /api/bookings` | Member | Accepts `resourceId`, `date`, `startTime`, and `endTime`. Returns `201` and a Pending booking. An identical pending request returns `409` with the existing booking ID. |
| `GET /api/bookings/mine` | Member | Returns the caller’s booking history and effective statuses. |
| `DELETE /api/bookings/{id}` | Owner | Withdraws or cancels within the applicable window. Returns `204`. |
| `POST /api/admin/resources` | Admin | Accepts `name`, `categoryId`, and `description`. Returns `201` and the created resource. |
| `PUT /api/admin/resources/{id}` | Admin | Accepts editable resource fields and returns the updated resource. |
| `DELETE /api/admin/resources/{id}` | Admin | Retires an eligible resource and returns `204`. Bookings that block retirement return `409`. |
| `GET /api/admin/bookings` | Admin | Returns booking responses with `ownerId` for review. The owner ID is the Identity account identifier. |
| `POST /api/admin/bookings/{id}/approve` | Admin | Returns the Approved booking. An overlap returns `409` and preserves Pending. |
| `POST /api/admin/bookings/{id}/reject` | Admin | Returns the Rejected booking. |
| `GET /api/admin/calendar` | Admin | Accepts `from` and `to`. Returns booking responses whose intervals intersect the date range, including booking history for retired resources. |

A booking response includes `id`, `resourceId`, `resourceName`, `startUtc`, `endUtc`, and `status`. Status values are `Pending`, `Approved`, `Rejected`, `Cancelled`, and `Expired`. Both owner actions produce `Cancelled`. Derive `Expired` when a request remains pending at its start. Only Approved bookings reserve time. [Booking concurrency ADR](adr/0003-serialize-booking-changes-per-resource.md)

## Request and response examples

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
{"resourceId":12,"date":"2026-12-07","free":[{"startTime":"08:00","endTime":"09:00"},{"startTime":"09:30","endTime":"20:00"}],"busy":[{"startTime":"09:00","endTime":"09:30"}]}
```

For an existing identical Pending request, return `409` with `existingBookingId` in the Problem Details body. If the resource lock times out or is deadlocked, return `503` with a retryable flag. The readiness response uses the simpler `status` body shown above.

```json
{"title":"A matching request is already pending","status":409,"existingBookingId":42}
```

```json
{"title":"Booking is temporarily unavailable","status":503,"retryable":true}
```
