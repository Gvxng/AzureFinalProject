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
BOOKING_DATE = (datetime.date.today() + datetime.timedelta(days=2)).isoformat()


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


def sql_command(query, database="CampusResourceBooking"):
    return [
        "docker", "compose", "exec", "-T", "sql", "sh", "-c",
        'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd '
        '-S localhost -U sa -C -b -h -1 -W -d "$2" -Q "SET NOCOUNT ON; $1"',
        "sh", query, database,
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


def write_resource(method, path, expected, token, body):
    # Small PUT/POST helper for the Admin resource checks.
    message = urllib.request.Request(API_URL + path, data=json.dumps(body).encode(), method=method,
                                     headers={"Authorization": f"Bearer {token}", "Content-Type": "application/json"})
    try:
        response = urllib.request.urlopen(message, timeout=25)
    except urllib.error.HTTPError as failure:
        response = failure
    with response:
        assert response.status == expected, f"{method} {path}: expected {expected}, got {response.status}"
        return json.load(response)


def verify_admin_resources(member_token):
    # Admins create and edit resources in SQL Server. Members receive 403 and change nothing.
    admin_token = sign_in("ADMIN_1")["accessToken"]
    body = {"name": "Media Lab C-130", "categoryId": 3, "description": "Twelve editing stations."}
    write_resource("POST", "/api/admin/resources", 403, member_token, body)
    invalid = write_resource("POST", "/api/admin/resources", 400, admin_token, body | {"categoryId": 99})
    assert list(invalid["errors"]) == ["categoryId"], invalid

    created = write_resource("POST", "/api/admin/resources", 201, admin_token, body)
    path = f"/api/admin/resources/{created['id']}"
    assert request(f"/api/resources/{created['id']}", 200, token=member_token) == created

    edited = {"name": "Media Lab C-131", "categoryId": 3, "description": "Fourteen editing stations."}
    write_resource("PUT", path, 403, member_token, edited | {"name": "Member edit"})
    updated = write_resource("PUT", path, 200, admin_token, edited)
    assert updated == {"id": created["id"], "name": "Media Lab C-131",
                       "category": {"id": 3, "name": "Lab"}, "description": "Fourteen editing stations."}
    assert request(f"/api/resources/{created['id']}", 200, token=member_token) == updated
    assert [item["id"] for item in request("/api/resources?search=media&category=3", 200, token=member_token)] \
        == [created["id"]]
    assert sql(f"SELECT CONCAT(Name, '|', CategoryId, '|', IsRetired) FROM Resources WHERE Id = {created['id']};") \
        == "Media Lab C-131|3|0"
    print("Admin resource creation and editing persisted in SQL Server.")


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


def verify_lock_timeout(token):
    with hold_application_lock("CampusResourceBooking:Resource:11"):
        result = create(token, booking_payload(11), 503)
        assert result["retryable"] is True

    assert sql("SELECT COUNT(*) FROM Bookings WHERE ResourceId = 11;") == "0"
    assert create(token, booking_payload(11), 201)["status"] == "Pending"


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


def verify_runtime_permissions(member, admin):
    # Give a disposable SQL login the same least-privilege booking grants as the Azure runtime.
    password = "Aa1!" + secrets.token_hex(24)
    if os.environ.get("GITHUB_ACTIONS") == "true":
        print(f"::add-mask::{password}", flush=True)
    sql(f"""
        CREATE LOGIN [booking_runtime_fixture] WITH PASSWORD = N'{password}';
        CREATE USER [booking_runtime_fixture] FOR LOGIN [booking_runtime_fixture];
        GRANT SELECT ON OBJECT::dbo.[__EFMigrationsHistory] TO [booking_runtime_fixture];
        GRANT SELECT ON OBJECT::dbo.ResourceCategories TO [booking_runtime_fixture];
        GRANT SELECT ON OBJECT::dbo.Resources TO [booking_runtime_fixture];
        GRANT SELECT, INSERT ON OBJECT::dbo.Bookings TO [booking_runtime_fixture];
        GRANT UPDATE (Status) ON OBJECT::dbo.Bookings TO [booking_runtime_fixture];
    """)
    approve_id = create(member, booking_payload(16), 201)["id"]
    reject_id = create(member, booking_payload(17), 201)["id"]
    runtime_env = dict(os.environ,
        ConnectionStrings__BookingDatabase="Server=sql,1433;Database=CampusResourceBooking;"
        "User Id=booking_runtime_fixture;Encrypt=True;TrustServerCertificate=True;Connect Timeout=5",
        BookingDatabase__LocalPassword=password)
    with run_api(runtime_env, ("ConnectionStrings__BookingDatabase", "BookingDatabase__LocalPassword")) as (runtime_url, container_id):
        wait_until_ready(runtime_url, container_id)
        approved = request(f"/api/admin/bookings/{approve_id}/approve", 200,
                           token=admin, method="POST", base_url=runtime_url)
        rejected = request(f"/api/admin/bookings/{reject_id}/reject", 200,
                           token=admin, method="POST", base_url=runtime_url)
        assert approved["status"] == "Approved" and rejected["status"] == "Rejected"
        print("Approval and rejection passed using a SQL login with column-level UPDATE on Bookings.Status.")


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


def main():
    member_one = sign_in("MEMBER_1")
    token = member_one["accessToken"]
    verify_catalog(token)
    verify_admin_resources(token)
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

    verify_lock_timeout(token)
    verify_review(token, other_token, admin_token)
    verify_review_deadlock(token, admin_token)
    verify_runtime_permissions(token, admin_token)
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
    for problem in (history_error, creation_error, review_error, decision_error):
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
