# Host Identity and issue JWTs in the API

The WebAPI owns ASP.NET Core Identity accounts, password checks, roles, and JWT issuance because it already owns SQL access. MVC handles browser sign-in with a Secure, HttpOnly cookie and keeps each session's short-lived JWT server-side. This gives MVC sign-in and role-aware views while keeping account storage and authorization in one service.

- Require sign-in for the catalog and booking workflows. The API validates the JWT signature, issuer, audience, and lifetime. It derives the user's stable Identity ID and role from the validated claims. Admins can use the Member workflows, including cancellation of their own bookings. My Bookings is scoped to the signed-in user.
- Use a fixed 15-minute JWT lifetime as illustrated in WebAPI p. 26. MVC clears its session on sign-out and prompts for sign-in again when the token expires or its server-side session is unavailable. A direct API call with a missing or invalid token returns `401`. The API returns `403` for a Member on an Admin route or a user attempting to cancel another owner's booking.
- Bind create forms to a request model with resource and time inputs. The API supplies the new booking's owner and status. Return meaningful server-side validation errors and display them in the MVC form.
- Require antiforgery validation on MVC form submissions that change state, including booking creation, approval, and cancellation. [ASP.NET Core antiforgery](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0)

The course teaches Identity with an EF-backed store and role checks, JWT issuance and validation in the API, and server-side sessions with secure cookies. The proposal's diagram combines these patterns. TR-2 and the rubric put database access in the API. TR-5 and the proposal checklist use different wording about Identity placement, so the implementation report should show both the API account store and the MVC sign-in flow.

Authentication slides, pp. 8–10, 15–17 · MVC 2 slides, pp. 35–38 · WebAPI slides, pp. 13–20, 23–28 · State management slides, pp. 57, 59–61 · Specification, FR-10, FR-11, TR-2 and TR-5 · Rubric, implementation
