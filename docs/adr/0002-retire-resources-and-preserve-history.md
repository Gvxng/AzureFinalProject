# Retire resources and preserve booking history

The admin Delete action retires the resource from the active catalog and keeps its record linked to historical bookings. The API returns `409 Conflict` while an approved booking is underway or upcoming, or a future pending request awaits a decision. This preserves reservations members are relying on and gives admins a chance to resolve pending requests explicitly.

Retirement and booking changes use the same resource lock. If retirement completes first, subsequent requests are blocked. If a new request is still pending and its start is in the future, retirement is blocked. An approved booking stops blocking retirement at its end time. A pending request stops blocking retirement at its requested start, when it expires.

Catalog queries show active resources. My Bookings and the Admin weekly calendar still show bookings linked to retired resources. The calendar uses a Toronto-time week and shows the status of each booking so the Admin can identify which intervals are reserved.

The course shows a Delete confirmation and an EF primary key and foreign key relationship. Team 1 applies those ideas to the proposal's booking history rule and implements resource retirement through the FR-7 Delete action.

Code First slides, pp. 45–46 · Proposal, domain and scope · Specification, FR-7 · [Booking changes](0003-serialize-booking-changes-per-resource.md)
