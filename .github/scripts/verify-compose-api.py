"""Verify the API against the disposable Compose stack created by CI."""
import argparse
import concurrent.futures
from contextlib import ExitStack, contextmanager
import datetime
import json
import os
import secrets
import subprocess
import threading
import time
import urllib.error
import urllib.request

API_URL = "http://127.0.0.1:" + os.environ.get("API_HOST_PORT", "5081")
BOOKING_DATE = os.environ.get("BOOKING_FIXTURE_DATE") or (datetime.date.today() + datetime.timedelta(days=2)).isoformat()


def exchange(path, *, token=None, body=None, method=None, base_url=API_URL):
    headers = {"Authorization": f"Bearer {token}"} if token else {}
    data = None
    if body is not None:
        headers["Content-Type"] = "application/json"
        data = json.dumps(body).encode()
    message = urllib.request.Request(base_url + path, data=data, headers=headers, method=method)
    try:
        response = urllib.request.urlopen(message, timeout=25)
    except urllib.error.HTTPError as failure:
        response = failure

    with response:
        if response.status == 204:
            return response.status, None
        if response.status >= 400:
            assert response.headers.get_content_type() == "application/problem+json"
        return response.status, json.load(response)


def request(path, expected, **kwargs):
    status, payload = exchange(path, **kwargs)
    assert status == expected, f"{path}: expected {expected}, got {status}"
    return payload


def sign_in(account, base_url=API_URL):
    return request("/api/auth/token", 200, base_url=base_url, body={
        "email": os.environ[f"BOOKING_{account}_EMAIL"],
        "password": os.environ[f"BOOKING_{account}_PASSWORD"],
    })


def sql_command(query, database="CampusResourceBooking", workstation="booking-compose-smoke"):
    return [
        "docker", "compose", "exec", "-T", "sql", "sh", "-c",
        'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd '
        '-S localhost -U sa -C -b -h -1 -W -H "$3" -d "$2" -Q "SET NOCOUNT ON; $1"',
        "sh", query, database, workstation,
    ]


def sql(query, database="CampusResourceBooking"):
    return subprocess.check_output(sql_command(query, database), text=True, timeout=15).strip()


def verify_catalog(token):
    # Repeat initialization must preserve seeded rows and admin edits.
    sql("UPDATE Resources SET Name = N'Study Room 2 (edited)', IsRetired = 1 WHERE Id = 10;")
    subprocess.run(["docker", "compose", "run", "--rm", "--no-deps", "migrate"], check=True, timeout=90)
    result = sql("""
        SELECT CONCAT(COUNT(*), '|', MAX(CASE WHEN Id = 10 THEN Name END), '|',
            MAX(CASE WHEN Id = 10 THEN CAST(IsRetired AS int) END)) FROM Resources;
    """)
    assert result == "20|Study Room 2 (edited)|1", result
    assert len(request("/api/resources", 200, token=token)) == 19
    request("/api/resources/10", 404, token=token)
    print("Repeat initialization preserved catalog edits and retirement.")


def verify_admin_resources(member, admin, base_url):
    # Exercise writes against the API that uses the deployment-style SQL account.
    route = "/api/admin/resources"
    body = {"name": "Media Lab C-130", "categoryId": 3, "description": "Twelve editing stations."}
    request(route, 403, token=member, body=body, base_url=base_url)
    invalid = request(route, 400, token=admin, body=body | {"categoryId": 99}, base_url=base_url)
    assert list(invalid["errors"]) == ["categoryId"], invalid

    created = request(route, 201, token=admin, body=body, base_url=base_url)
    path = f"{route}/{created['id']}"
    details = f"/api/resources/{created['id']}"
    assert request(details, 200, token=member, base_url=base_url) == created

    edited = {"name": "Media Lab C-131", "categoryId": 3, "description": "Fourteen editing stations."}
    request(path, 403, token=member, body=edited | {"name": "Member edit"}, method="PUT", base_url=base_url)
    updated = request(path, 200, token=admin, body=edited, method="PUT", base_url=base_url)
    assert updated == {"id": created["id"], "name": edited["name"],
                       "category": {"id": 3, "name": "Lab"}, "description": edited["description"]}
    assert request(details, 200, token=member, base_url=base_url) == updated
    assert [item["id"] for item in request("/api/resources?search=media&category=3", 200,
                                          token=member, base_url=base_url)] == [created["id"]]
    stored = sql(f"SELECT CONCAT(Name, '|', CategoryId, '|', IsRetired) FROM Resources WHERE Id = {created['id']};")
    assert stored == "Media Lab C-131|3|0", stored
    request(path, 403, token=member, method="DELETE", base_url=base_url)
    request(path, 204, token=admin, method="DELETE", base_url=base_url)
    request(details, 404, token=member, base_url=base_url)
    assert sql(f"SELECT IsRetired FROM Resources WHERE Id = {created['id']};") == "1"
    print("Admin creation, editing, and retirement passed with the restricted SQL runtime account.")


def booking_payload(resource_id, start="09:00", end="09:30"):
    return {"resourceId": resource_id, "date": BOOKING_DATE, "startTime": start, "endTime": end}


def create(token, payload, expected):
    return request("/api/bookings", expected, token=token, body=payload)


@contextmanager
def hold_application_lock(key, database="CampusResourceBooking"):
    with subprocess.Popen(sql_command(f"""
        BEGIN TRANSACTION;
        DECLARE @result int;
        EXEC @result = sys.sp_getapplock @Resource = N'{key}', @LockMode = 'Exclusive',
            @LockOwner = 'Transaction', @LockTimeout = 0;
        IF @result < 0 THROW 50000, 'Could not hold fixture lock.', 1;
        WAITFOR DELAY '00:00:16';
        ROLLBACK TRANSACTION;
    """, database)) as lock_session:
        deadline = time.monotonic() + 8
        while sql(f"SELECT APPLOCK_TEST('public', N'{key}', 'Exclusive', 'Session');", database) != "0":
            assert lock_session.poll() is None and time.monotonic() < deadline, "Fixture lock did not start."
            time.sleep(0.1)
        yield

    assert lock_session.returncode == 0


def verify_lock_timeout(token, admin):
    with hold_application_lock("CampusResourceBooking:Resource:11"):
        result = create(token, booking_payload(11), 503)
        assert result["retryable"] is True
        result = request("/api/admin/resources/11", 503, token=admin, method="DELETE")
        assert result["retryable"] is True

    assert sql("SELECT COUNT(*) FROM Bookings WHERE ResourceId = 11;") == "0"
    assert sql("SELECT IsRetired FROM Resources WHERE Id = 11;") == "0"
    assert create(token, booking_payload(11), 201)["status"] == "Pending"


def race_request_and_retirement(resource_id, member, admin, retirement_first):
    booking = booking_payload(resource_id) | {"date": (datetime.date.today() + datetime.timedelta(days=60)).isoformat()}
    calls = [("/api/bookings", {"token": member, "body": booking}),
             (f"/api/admin/resources/{resource_id}", {"token": admin, "method": "DELETE"})]
    if retirement_first:
        calls.reverse()
    return race_resource_writes(resource_id, calls)


def race_resource_writes(resource_id, calls):
    key = f"CampusResourceBooking:Resource:{resource_id}"
    workstation = f"booking-race-{secrets.token_hex(8)}"
    waiters = f"""SELECT COUNT(*)
        FROM sys.dm_tran_locks AS waiter
        WHERE waiter.resource_database_id = DB_ID()
            AND waiter.resource_type = 'APPLICATION' AND waiter.request_status = 'WAIT'
            AND EXISTS (
                SELECT 1
                FROM sys.dm_tran_locks AS holder
                JOIN sys.dm_exec_sessions AS fixture ON fixture.session_id = holder.request_session_id
                WHERE fixture.host_name = N'{workstation}'
                    AND holder.resource_database_id = waiter.resource_database_id
                    AND holder.resource_type = waiter.resource_type
                    AND holder.resource_description = waiter.resource_description
                    AND holder.request_status = 'GRANT'
            )"""
    # Queue both HTTP calls on the same held SQL lock and control which enters the queue first.
    with subprocess.Popen(sql_command(f"""
        BEGIN TRANSACTION;
        DECLARE @result int;
        EXEC @result = sys.sp_getapplock @Resource = N'{key}', @LockMode = 'Exclusive',
            @LockOwner = 'Transaction', @LockTimeout = 0;
        IF @result < 0 THROW 50000, 'Could not hold fixture lock.', 1;
        DECLARE @startupDeadline datetime2 = DATEADD(second, 8, SYSUTCDATETIME());
        DECLARE @secondRequestDeadline datetime2;
        WHILE 1 = 1
        BEGIN
            DECLARE @waiting int = ({waiters});
            IF @waiting = 2 BREAK;
            -- Once the first request waits, the second must arrive before the API's 3-second timeout.
            IF @waiting = 1 AND @secondRequestDeadline IS NULL
                SET @secondRequestDeadline = DATEADD(millisecond, 2500, SYSUTCDATETIME());
            IF SYSUTCDATETIME() >= COALESCE(@secondRequestDeadline, @startupDeadline)
                THROW 50001, 'Both requests did not queue on the resource lock.', 1;
            WAITFOR DELAY '00:00:00.050';
        END;
        COMMIT TRANSACTION;
    """, workstation=workstation)) as fixture, concurrent.futures.ThreadPoolExecutor(max_workers=2) as workers:
        deadline = time.monotonic() + 8
        while sql(f"SELECT APPLOCK_TEST('public', N'{key}', 'Exclusive', 'Session');") != "0":
            assert fixture.poll() is None and time.monotonic() < deadline
            time.sleep(0.05)
        first = workers.submit(exchange, calls[0][0], **calls[0][1])
        deadline = time.monotonic() + 2
        while sql(waiters) != "1":
            assert not first.done() and time.monotonic() < deadline, "First request did not wait on the resource lock."
            time.sleep(0.05)
        second = workers.submit(exchange, calls[1][0], **calls[1][1])
        results = first.result(), second.result()

    assert fixture.returncode == 0
    return results


def verify_retirement(member, admin):
    results = race_request_and_retirement(18, member, admin, retirement_first=False)
    assert [result[0] for result in results] == [201, 409]
    assert "pending" in results[1][1]["title"]
    assert sql("SELECT IsRetired FROM Resources WHERE Id = 18;") == "0"
    assert sql("SELECT Status FROM Bookings WHERE ResourceId = 18;") == "Pending"

    results = race_request_and_retirement(19, member, admin, retirement_first=True)
    assert [result[0] for result in results] == [204, 409]
    assert "retired" in results[1][1]["title"]
    assert sql("SELECT IsRetired FROM Resources WHERE Id = 19;") == "1"
    assert sql("SELECT COUNT(*) FROM Bookings WHERE ResourceId = 19;") == "0"

    booking = create(member, booking_payload(20), 201)
    request(f"/api/admin/bookings/{booking['id']}/approve", 200, token=admin, method="POST")
    route = "/api/admin/resources/20"
    assert "approved" in request(route, 409, token=admin, method="DELETE")["title"]
    sql(f"UPDATE Bookings SET StartUtc = DATEADD(minute, -10, SYSDATETIMEOFFSET()) WHERE Id = {booking['id']};")
    assert "approved" in request(route, 409, token=admin, method="DELETE")["title"]
    sql(f"""UPDATE Bookings SET StartUtc = '2020-01-06T14:00:00+00:00',
        EndUtc = '2020-01-06T14:30:00+00:00' WHERE Id = {booking['id']};""")
    request(route, 204, token=admin, method="DELETE")
    request(route, 204, token=admin, method="DELETE")
    request("/api/resources/20", 404, token=member)
    assert 20 not in {resource["id"] for resource in request("/api/resources", 200, token=member)}
    past = next(row for row in request("/api/bookings/mine", 200, token=member) if row["id"] == booking["id"])
    assert (past["resourceId"], past["resourceName"], past["status"]) == (20, booking["resourceName"], "Approved")
    calendar = request("/api/admin/calendar?from=2020-01-06&to=2020-01-13", 200, token=admin)
    assert next(row for row in calendar if row["id"] == booking["id"]) == past
    print("SQL Server verified both retirement race orders, booking blockers, and retained history.")


def verify_review_deadlock(member, admin):
    # The fixture holds a row for writing while the API's state reads use row versions.
    assert sql("SELECT is_read_committed_snapshot_on FROM sys.databases WHERE database_id = DB_ID();") == "1"
    resource_id = 15
    booking = create(member, booking_payload(resource_id), 201)
    route = f"/api/admin/bookings/{booking['id']}/approve"
    ready_key = f"BookingReviewDeadlockFixture:{booking['id']}"
    resource_key = f"CampusResourceBooking:Resource:{resource_id}"

    # Hold the booking row until the API owns the resource lock and its update waits on our row.
    with subprocess.Popen(sql_command(f"""
        SET DEADLOCK_PRIORITY HIGH;
        BEGIN TRANSACTION;
        UPDATE Bookings SET Status = Status WHERE Id = {booking['id']};
        DECLARE @result int;
        EXEC @result = sys.sp_getapplock @Resource = N'{ready_key}', @LockMode = 'Exclusive',
            @LockOwner = 'Transaction', @LockTimeout = 0;
        IF @result < 0 THROW 50000, 'Could not signal fixture readiness.', 1;
        DECLARE @deadline datetime2 = DATEADD(second, 10, SYSUTCDATETIME());
        WHILE APPLOCK_TEST(N'public', N'{resource_key}', N'Exclusive', N'Transaction') <> 0
           OR NOT EXISTS (SELECT 1 FROM sys.dm_exec_requests WHERE blocking_session_id = @@SPID)
        BEGIN
            IF SYSUTCDATETIME() >= @deadline THROW 50001, 'API did not wait on the fixture row.', 1;
            WAITFOR DELAY '00:00:00.100';
        END;
        EXEC @result = sys.sp_getapplock @Resource = N'{resource_key}', @LockMode = 'Exclusive',
            @LockOwner = 'Transaction', @LockTimeout = 12000;
        IF @result < 0 THROW 50002, 'Fixture did not survive the deadlock.', 1;
        ROLLBACK TRANSACTION;
    """)) as fixture:
        deadline = time.monotonic() + 8
        while sql(f"SELECT APPLOCK_TEST('public', N'{ready_key}', 'Exclusive', 'Session');") != "0":
            assert fixture.poll() is None and time.monotonic() < deadline, "Deadlock fixture did not start."
            time.sleep(0.1)
        problem = request(route, 503, token=admin, method="POST")
        assert problem["retryable"] is True

    assert fixture.returncode == 0
    assert sql(f"SELECT Status FROM Bookings WHERE Id = {booking['id']};") == "Pending"
    assert request(route, 200, token=admin, method="POST")["status"] == "Approved"
    print("SQL Server deadlock returned retryable 503, preserved Pending, and allowed a later approval.")


def verify_review(member, other_member, admin):
    resource_id = 13
    first = create(member, booking_payload(resource_id), 201)
    second = create(other_member, booking_payload(resource_id), 201)
    queue = request("/api/admin/bookings", 200, token=admin)
    assert {row["id"] for row in queue if row["resourceId"] == resource_id} == {first["id"], second["id"]}
    assert all(row["ownerId"] for row in queue)
    for action in ("approve", "reject"):
        request(f"/api/admin/bookings/{first['id']}/{action}", 403, token=member, method="POST")
        request(f"/api/admin/bookings/2147483647/{action}", 404, token=admin, method="POST")

    start_line = threading.Barrier(2, timeout=10)

    def approve(booking):
        start_line.wait()
        return exchange(f"/api/admin/bookings/{booking['id']}/approve", token=admin, method="POST")

    with concurrent.futures.ThreadPoolExecutor(max_workers=2) as workers:
        jobs = [workers.submit(approve, booking) for booking in (first, second)]
        (success, approved), (conflict, problem) = sorted(
            (job.result() for job in jobs), key=lambda result: result[0])
    assert (success, conflict) == (200, 409)
    assert approved["status"] == "Approved" and "overlaps" in problem["title"]
    assert problem["currentStatus"] == "Pending"
    assert sql(f"SELECT Status FROM Bookings WHERE ResourceId = {resource_id} ORDER BY Status;").splitlines() == [
        "Approved", "Pending"
    ]
    print("Simultaneous SQL Server approvals returned 200 and 409 and persisted one Approved and one Pending.")

    pending = next(booking for booking in (first, second) if booking["id"] != approved["id"])
    route = f"/api/admin/bookings/{pending['id']}"
    with hold_application_lock(f"CampusResourceBooking:Resource:{resource_id}"):
        for action in ("approve", "reject"):
            retry = request(route + "/" + action, 503, token=admin, method="POST")
            assert retry["retryable"] is True
    assert sql(f"SELECT Status FROM Bookings WHERE Id = {pending['id']};") == "Pending"
    assert request(route + "/reject", 200, token=admin, method="POST")["status"] == "Rejected"
    stale = request(route + "/approve", 409, token=admin, method="POST")
    assert stale["currentStatus"] == "Rejected"
    approved_route = f"/api/admin/bookings/{approved['id']}"
    stale = request(approved_route + "/reject", 409, token=admin, method="POST")
    assert stale["currentStatus"] == "Approved"
    assert request(approved_route, 200, token=admin)["status"] == "Approved"
    request(approved_route, 403, token=member)
    for start, end in (("08:30", "09:00"), ("09:30", "10:00")):
        adjacent = create(member, booking_payload(resource_id, start, end), 201)
        decision = request(f"/api/admin/bookings/{adjacent['id']}/approve", 200, token=admin, method="POST")
        assert decision["status"] == "Approved"

    expired = create(member, booking_payload(resource_id, "10:00", "10:30"), 201)
    sql(f"""
        UPDATE Bookings
        SET StartUtc = DATEADD(hour, -2, SYSDATETIMEOFFSET()), EndUtc = DATEADD(hour, -1, SYSDATETIMEOFFSET())
        WHERE Id = {expired['id']};
    """)
    assert expired["id"] not in {booking["id"] for booking in request("/api/admin/bookings", 200, token=admin)}
    expired_route = f"/api/admin/bookings/{expired['id']}"
    for action in ("approve", "reject"):
        stale = request(expired_route + "/" + action, 409, token=admin, method="POST")
        assert stale["currentStatus"] == "Expired"
    assert request(expired_route, 200, token=admin)["status"] == "Expired"
    assert sql(f"SELECT Status FROM Bookings WHERE Id = {expired['id']};") == "Pending"


def insert_booking(owner_id, resource_id, minutes_from_now):
    # Insert a Pending booking directly so its start can be a few minutes from now.
    return int(sql(f"""
        INSERT INTO Bookings (ResourceId, OwnerId, StartUtc, EndUtc, Status) OUTPUT INSERTED.Id
        VALUES ({resource_id}, N'{owner_id}', DATEADD(minute, {minutes_from_now}, SYSDATETIMEOFFSET()),
            DATEADD(minute, {minutes_from_now + 30}, SYSDATETIMEOFFSET()), N'Pending');
    """))


def verify_cancellation(member, other_member, admin, owner_id):
    def cancel(booking_id, expected, token=member):
        return request(f"/api/bookings/{booking_id}", expected, token=token, method="DELETE")

    def approve(booking_id, expected):
        return request(f"/api/admin/bookings/{booking_id}/approve", expected, token=admin, method="POST")

    def stored(booking_id):
        return sql(f"SELECT Status FROM Bookings WHERE Id = {booking_id};")

    # Withdraw a Pending request and cancel an Approved booking well before their start.
    pending = create(member, booking_payload(1), 201)["id"]
    cancel(pending, 403, token=other_member)
    cancel(pending, 403, token=admin)
    cancel(2147483647, 404)
    assert "id" in cancel("abc", 400)["errors"]
    assert cancel(pending, 204) is None
    assert stored(pending) == "Cancelled"
    assert cancel(pending, 409)["currentStatus"] == "Cancelled"

    approved = create(member, booking_payload(2), 201)["id"]
    approve(approved, 200)
    cancel(approved, 204)
    history = {booking["id"]: booking["status"] for booking in request("/api/bookings/mine", 200, token=member)}
    assert history[pending] == history[approved] == "Cancelled"
    # A cancelled booking no longer reserves its time.
    approve(create(other_member, booking_payload(2), 201)["id"], 200)

    # Queue both requests before the fixture releases the lock, once in each order.
    for resource_id, withdrawal_first in ((3, False), (4, True)):
        booking_id = insert_booking(owner_id, resource_id, 45)
        withdrawal = (f"/api/bookings/{booking_id}", {"token": member, "method": "DELETE"})
        approval = (f"/api/admin/bookings/{booking_id}/approve", {"token": admin, "method": "POST"})
        ordered = [withdrawal, approval] if withdrawal_first else [approval, withdrawal]
        (winner_status, _), (loser_status, problem) = race_resource_writes(resource_id, ordered)
        expected_status = "Cancelled" if withdrawal_first else "Approved"
        assert (winner_status, loser_status) == (204 if withdrawal_first else 200, 409)
        assert problem["currentStatus"] == expected_status
        if not withdrawal_first:
            assert "60 minutes" in problem["title"]
        assert stored(booking_id) == expected_status

    # A Pending request that has started shows Expired and keeps its stored Pending status.
    expired = insert_booking(owner_id, 6, -1)
    assert cancel(expired, 409)["currentStatus"] == "Expired"
    assert stored(expired) == "Pending"

    # A held resource lock returns a retryable 503 and changes nothing.
    held = insert_booking(owner_id, 7, 24 * 60)
    with hold_application_lock("CampusResourceBooking:Resource:7"):
        assert cancel(held, 503)["retryable"] is True
    assert stored(held) == "Pending"
    cancel(held, 204)
    print("Withdrawal and cancellation passed on SQL Server, including both orderings with approval at 45 minutes.")


def verify_runtime_permissions(member, admin):
    # Give the disposable SQL login the Azure runtime's catalog and booking grants.
    password = "Aa1!" + secrets.token_hex(24)
    if os.environ.get("GITHUB_ACTIONS") == "true":
        print(f"::add-mask::{password}", flush=True)
    sql(f"""
        CREATE LOGIN [booking_runtime_fixture] WITH PASSWORD = N'{password}';
        CREATE USER [booking_runtime_fixture] FOR LOGIN [booking_runtime_fixture];
        GRANT SELECT ON OBJECT::dbo.[__EFMigrationsHistory] TO [booking_runtime_fixture];
        GRANT SELECT ON OBJECT::dbo.ResourceCategories TO [booking_runtime_fixture];
        GRANT SELECT, INSERT ON OBJECT::dbo.Resources TO [booking_runtime_fixture];
        GRANT UPDATE (Name, CategoryId, Description, IsRetired) ON OBJECT::dbo.Resources TO [booking_runtime_fixture];
        GRANT SELECT, INSERT ON OBJECT::dbo.Bookings TO [booking_runtime_fixture];
        GRANT UPDATE (Status) ON OBJECT::dbo.Bookings TO [booking_runtime_fixture];
    """)
    approve_id = create(member, booking_payload(16), 201)["id"]
    reject_id = create(member, booking_payload(17), 201)["id"]
    cancel_id = create(member, booking_payload(8), 201)["id"]
    runtime_env = dict(os.environ,
        ConnectionStrings__BookingDatabase="Server=sql,1433;Database=CampusResourceBooking;"
        "User Id=booking_runtime_fixture;Encrypt=True;TrustServerCertificate=True;Connect Timeout=5",
        BookingDatabase__LocalPassword=password)
    with run_api(runtime_env, ("ConnectionStrings__BookingDatabase", "BookingDatabase__LocalPassword")) as (runtime_url, container_id):
        wait_until_ready(runtime_url, container_id)
        verify_admin_resources(member, admin, runtime_url)
        approved = request(f"/api/admin/bookings/{approve_id}/approve", 200,
                           token=admin, method="POST", base_url=runtime_url)
        rejected = request(f"/api/admin/bookings/{reject_id}/reject", 200,
                           token=admin, method="POST", base_url=runtime_url)
        assert approved["status"] == "Approved" and rejected["status"] == "Rejected"
        request(f"/api/bookings/{cancel_id}", 204, token=member, method="DELETE", base_url=runtime_url)
        print("Approval, rejection, and withdrawal passed using a SQL login with column-level UPDATE on Bookings.Status.")


@contextmanager
def run_api(environment, overrides):
    environment_args = [argument for variable in overrides for argument in ("--env", variable)]
    container_id = subprocess.check_output([
        "docker", "compose", "run", "--detach", "--rm", "--no-deps", "--publish", "127.0.0.1::8080",
        *environment_args, "api",
    ], env=environment, text=True, timeout=60).strip()
    try:
        address = subprocess.check_output(
            ["docker", "port", container_id, "8080/tcp"], text=True, timeout=15).strip()
        yield "http://" + address, container_id
    finally:
        subprocess.run(["docker", "stop", container_id], check=True, timeout=30)


def verify_calendar(member, admin):
    # The Admin calendar returns every booking that intersects the Toronto week, in start order.
    day = datetime.date.fromisoformat(BOOKING_DATE)
    monday = day - datetime.timedelta(days=day.weekday())
    next_monday = monday + datetime.timedelta(days=7)
    path = f"/api/admin/calendar?from={monday}&to={next_monday}"
    request(path, 403, token=member)
    week = request(path, 200, token=admin)

    # SQL Server computes the same Toronto boundaries independently of the API code.
    expected = sql(f"""
        SELECT Id FROM Bookings
        WHERE StartUtc < (CAST('{next_monday}' AS datetime2) AT TIME ZONE 'Eastern Standard Time')
            AND EndUtc > (CAST('{monday}' AS datetime2) AT TIME ZONE 'Eastern Standard Time')
        ORDER BY StartUtc, Id;
    """).split()
    assert [str(booking["id"]) for booking in week] == expected, (week, expected)
    assert any(booking["status"] == "Approved" for booking in week)
    assert "Study Room 1" in {booking["resourceName"] for booking in week}, "Retired resource history is missing."
    assert all(booking["startUtc"].endswith("Z") for booking in week)
    assert request("/api/admin/calendar?from=2001-01-01&to=2001-01-08", 200, token=admin) == []
    assert request("/api/admin/calendar?from=1919-03-31&to=1919-04-07", 200, token=admin) == []
    assert request("/api/admin/calendar?from=9999-12-27&to=10000-01-01", 200, token=admin) == []
    assert "to" in request(f"/api/admin/calendar?from={next_monday}&to={monday}", 400, token=admin)["errors"]
    print(f"Admin calendar returned {len(week)} bookings for the Toronto week of {monday}.")


def wait_until_ready(url, container_id, timeout=60):
    deadline = time.monotonic() + timeout
    while True:
        try:
            with urllib.request.urlopen(url + "/health/ready", timeout=2) as response:
                assert json.load(response)["status"] == "ready"
                return
        except OSError as error:
            if time.monotonic() >= deadline:
                subprocess.run(["docker", "logs", "--tail", "30", container_id], check=False, timeout=10)
                raise AssertionError("The API did not become ready.") from error
            time.sleep(0.5)


def verify_concurrent_identity_startup():
    database = "CampusBookingConcurrentStartup"
    overrides = {
        "ConnectionStrings__BookingDatabase": (
            f"Server=sql,1433;Database={database};User Id=sa;"
            "Encrypt=True;TrustServerCertificate=True;Connect Timeout=5"
        ),
        "IdentitySeed__RunAtStartup": "true",
    }
    for index, account in enumerate(("MEMBER_1", "MEMBER_2", "ADMIN_1", "ADMIN_2")):
        prefix = f"IdentitySeed__Users__{index}__"
        overrides[prefix + "Email"] = os.environ[f"BOOKING_{account}_EMAIL"]
        overrides[prefix + "Password"] = os.environ[f"BOOKING_{account}_PASSWORD"]
    environment = dict(os.environ, **overrides)
    subprocess.run([
        "docker", "compose", "run", "--rm", "--no-deps",
        "--env", "ConnectionStrings__BookingDatabase", "api", "--migrate",
    ], env=environment, check=True, timeout=90)
    assert sql("SELECT COUNT(*) FROM dbo.AspNetUsers;", database) == "0"

    # Start both APIs while the database still has no Identity users.
    with ExitStack() as stack:
        with hold_application_lock("CampusResourceBooking:IdentitySeed", database):
            urls = [stack.enter_context(run_api(environment, overrides)) for _ in range(2)]
            deadline = time.monotonic() + 10
            while sql("""
                SELECT COUNT(DISTINCT request_session_id)
                FROM sys.dm_tran_locks
                WHERE resource_database_id = DB_ID()
                    AND resource_type = 'APPLICATION'
                    AND request_status = 'WAIT';
            """, database) != "2":
                assert time.monotonic() < deadline, "Both API startup processes must wait on the Identity seed lock."
                time.sleep(0.1)
        for url, container_id in urls:
            wait_until_ready(url, container_id)
            for account, role in (("MEMBER_1", "Member"), ("ADMIN_1", "Admin")):
                assert sign_in(account, url)["roles"] == [role]

    assert sql("SELECT COUNT(*) FROM dbo.AspNetUsers;", database) == "4"
    roles = sql("""
        SELECT CONCAT(roles.Name, '|', COUNT(*))
        FROM dbo.AspNetRoles AS roles
        JOIN dbo.AspNetUserRoles AS assignments ON assignments.RoleId = roles.Id
        GROUP BY roles.Name ORDER BY roles.Name;
    """, database)
    assert roles.splitlines() == ["Admin|2", "Member|2"]
    print("Two API containers became ready on their first startup and seeded exactly two Members and two Admins.")


def verify_availability(member, admin):
    # Book exactly at the reported boundaries and check that availability and booking creation agree.
    resource_id = 14
    route = f"/api/resources/{resource_id}/availability?date={BOOKING_DATE}"

    def intervals(kind):
        return [(item["startTime"], item["endTime"]) for item in request(route, 200, token=member)[kind]]

    def book(start, end):
        booking = create(member, booking_payload(resource_id, start, end), 201)
        request(f"/api/admin/bookings/{booking['id']}/approve", 200, token=admin, method="POST")

    def listed_on_date():
        return resource_id in {item["id"] for item in request(f"/api/resources?date={BOOKING_DATE}", 200, token=member)}

    assert intervals("free") == [("08:00", "20:00")] and intervals("busy") == []
    assert listed_on_date()

    # Back-to-back approved bookings form one busy interval. A Pending request occupies no time.
    book("09:00", "09:30")
    book("09:30", "10:00")
    create(member, booking_payload(resource_id, "12:00", "12:30"), 201)
    assert intervals("busy") == [("09:00", "10:00")]
    assert intervals("free") == [("08:00", "09:00"), ("10:00", "20:00")]

    # A request inside the busy interval is refused, and one ending exactly at its start is accepted.
    assert "overlaps" in create(member, booking_payload(resource_id, "08:45", "09:15"), 409)["title"]
    book("08:30", "09:00")
    assert intervals("free") == [("08:00", "08:30"), ("10:00", "20:00")]  # A gap of exactly 30 minutes.
    book("08:00", "08:30")
    assert intervals("free") == [("10:00", "20:00")]

    # Filling the rest of the day removes the resource from the date filter.
    book("10:00", "20:00")
    assert intervals("free") == [] and intervals("busy") == [("08:00", "20:00")]
    assert not listed_on_date()
    request(f"/api/resources/{resource_id}/availability?date=2030-5-6", 400, token=member)

    # The earlier deadlock check approved resource 15. Use that same slot for the MVC boundary checks.
    fixture = request(f"/api/resources/15/availability?date={BOOKING_DATE}", 200, token=member)
    assert [(item["startTime"], item["endTime"]) for item in fixture["free"]] == [("08:00", "09:00"), ("09:30", "20:00")]
    assert [(item["startTime"], item["endTime"]) for item in fixture["busy"]] == [("09:00", "09:30")]
    print("Availability matched booking creation at the free and busy boundaries on SQL Server.")


def main():
    member_one = sign_in("MEMBER_1")
    token = member_one["accessToken"]
    verify_catalog(token)
    member_two = sign_in("MEMBER_2")
    other_token = member_two["accessToken"]
    admin_token = sign_in("ADMIN_1")["accessToken"]
    request("/api/bookings/mine", 401)
    assert request("/api/bookings/mine", 200, token=token) == []
    assert request("/api/bookings/mine", 200, token=other_token) == []

    too_short = create(token, booking_payload(9, end="09:29"), 400)
    assert "endTime" in too_short["errors"]
    assert "resourceId" in create(token, booking_payload(0), 400)["errors"]
    assert "resourceId" in create(token, booking_payload("9"), 400)["errors"]
    create(token, booking_payload(9000), 404)

    payload = booking_payload(9) | {"ownerId": member_two["userId"]}
    booking = create(token, payload, 201)
    booking_id = booking["id"]
    assert booking["status"] == "Pending" and booking["resourceName"] == "Study Room 1"
    assert booking["startUtc"].endswith("Z") and booking["endUtc"].endswith("Z")

    duplicate = create(token, payload, 409)
    assert duplicate["existingBookingId"] == booking_id
    other_booking = create(other_token, payload, 201)
    assert request("/api/bookings/mine", 200, token=token) == [booking]
    assert request("/api/bookings/mine", 200, token=other_token) == [other_booking]
    assert request("/api/bookings/mine", 200, token=admin_token) == []

    decision = request(f"/api/admin/bookings/{booking_id}/approve", 200, token=admin_token, method="POST")
    assert decision["status"] == "Approved"
    overlap = create(admin_token, booking_payload(9, "09:15", "09:45"), 409)
    assert "existingBookingId" not in overlap and "overlaps" in overlap["title"]
    reserved = create(other_token, payload, 409)
    assert "existingBookingId" not in reserved and "overlaps" in reserved["title"]
    assert request("/api/bookings/mine", 200, token=other_token) == [other_booking]
    assert create(admin_token, booking_payload(9, "08:30", "09:00"), 201)["status"] == "Pending"
    assert create(admin_token, booking_payload(9, "09:30", "10:00"), 201)["status"] == "Pending"

    # Two requests with one resource and owner are serialized by SQL Server.
    start_line = threading.Barrier(2, timeout=10)

    def submit():
        start_line.wait()
        return exchange("/api/bookings", token=token, body=booking_payload(9, "10:00", "10:30"))
    with concurrent.futures.ThreadPoolExecutor(max_workers=2) as workers:
        requests = [workers.submit(submit), workers.submit(submit)]
        (first_status, first), (second_status, second) = sorted((job.result() for job in requests), key=lambda result: result[0])
    assert (first_status, second_status) == (201, 409)
    assert second["existingBookingId"] == first["id"]

    sql(f"""
        UPDATE Bookings
        SET StartUtc = DATEADD(hour, -2, SYSDATETIMEOFFSET()), EndUtc = DATEADD(hour, -1, SYSDATETIMEOFFSET())
        WHERE Id = {other_booking['id']};
        UPDATE Resources SET IsRetired = 1 WHERE Id = 9;
    """)
    history = request("/api/bookings/mine", 200, token=other_token)
    assert len(history) == 1 and history[0]["id"] == other_booking["id"]
    assert history[0]["status"] == "Expired" and history[0]["resourceName"] == "Study Room 1"
    assert sql(f"SELECT Status FROM Bookings WHERE Id = {other_booking['id']};") == "Pending"
    create(token, booking_payload(9, "15:00", "15:30"), 409)

    verify_lock_timeout(token, admin_token)
    verify_review(token, other_token, admin_token)
    verify_review_deadlock(token, admin_token)
    verify_cancellation(token, other_token, admin_token, member_one["userId"])
    verify_retirement(token, admin_token)
    verify_runtime_permissions(token, admin_token)
    verify_calendar(token, admin_token)
    verify_availability(other_token, admin_token)
    verify_concurrent_identity_startup()
    print("Booking checks passed against SQL Server.")


def verify_sql_outage():
    token = sign_in("MEMBER_1")["accessToken"]
    admin = sign_in("ADMIN_1")["accessToken"]
    # This mode runs last. The CI cleanup removes the disposable stack after the outage.
    subprocess.run(["docker", "compose", "stop", "sql"], check=True, timeout=30)
    history_error = request("/api/bookings/mine", 500, token=token)
    creation_error = create(token, booking_payload(12), 500)
    review_error = request("/api/admin/bookings", 500, token=admin)
    decision_error = request("/api/admin/bookings/1/approve", 500, token=admin, method="POST")
    cancel_error = request("/api/bookings/1", 500, token=token, method="DELETE")
    for problem in (history_error, creation_error, review_error, decision_error, cancel_error):
        assert problem["status"] == 500 and problem["title"]
        assert not problem.get("detail")
    print("Booking and review endpoints returned Problem Details with SQL Server stopped.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--sql-outage", action="store_true", help="Stop SQL for the final outage check")
    options = parser.parse_args()
    if options.sql_outage:
        verify_sql_outage()
    else:
        main()
