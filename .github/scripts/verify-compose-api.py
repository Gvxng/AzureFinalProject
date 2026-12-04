"""Verify the API against the disposable Compose stack created by CI."""
import argparse
import concurrent.futures
import datetime
import json
import os
import subprocess
import threading
import time
import urllib.error
import urllib.request

API_URL = "http://127.0.0.1:" + os.environ.get("API_HOST_PORT", "5081")
BOOKING_DATE = (datetime.date.today() + datetime.timedelta(days=2)).isoformat()


def exchange(path, *, token=None, body=None):
    headers = {"Authorization": f"Bearer {token}"} if token else {}
    data = None
    if body is not None:
        headers["Content-Type"] = "application/json"
        data = json.dumps(body).encode()
    message = urllib.request.Request(API_URL + path, data=data, headers=headers)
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


def sign_in(account):
    return request("/api/auth/token", 200, body={
        "email": os.environ[f"BOOKING_{account}_EMAIL"],
        "password": os.environ[f"BOOKING_{account}_PASSWORD"],
    })


def sql_command(query):
    return [
        "docker", "compose", "exec", "-T", "sql", "sh", "-c",
        'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd '
        '-S localhost -U sa -C -b -h -1 -W -d CampusResourceBooking -Q "SET NOCOUNT ON; $1"',
        "sh", query,
    ]


def sql(query):
    return subprocess.check_output(sql_command(query), text=True, timeout=15).strip()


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


def verify_lock_timeout(token):
    key = "CampusResourceBooking:Resource:11"
    with subprocess.Popen(sql_command(f"""
        BEGIN TRANSACTION;
        DECLARE @result int;
        EXEC @result = sys.sp_getapplock @Resource = N'{key}', @LockMode = 'Exclusive',
            @LockOwner = 'Transaction', @LockTimeout = 0;
        IF @result < 0 THROW 50000, 'Could not hold fixture lock.', 1;
        WAITFOR DELAY '00:00:16';
        ROLLBACK TRANSACTION;
    """)) as lock_session:
        deadline = time.monotonic() + 8
        while sql(f"SELECT APPLOCK_TEST('public', N'{key}', 'Exclusive', 'Session');") != "0":
            assert lock_session.poll() is None and time.monotonic() < deadline, "Fixture lock did not start."
            time.sleep(0.1)
        result = create(token, booking_payload(11), 503)
        assert result["retryable"] is True

    assert lock_session.returncode == 0
    assert sql("SELECT COUNT(*) FROM Bookings WHERE ResourceId = 11;") == "0"
    assert create(token, booking_payload(11), 201)["status"] == "Pending"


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

    # Set a fixture status directly so the test does not depend on the future approval endpoint.
    sql(f"UPDATE Bookings SET Status = N'Approved' WHERE Id = {booking_id};")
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
    print("Booking checks passed against SQL Server.")


def verify_sql_outage():
    token = sign_in("MEMBER_1")["accessToken"]
    # This mode runs last. The CI cleanup removes the disposable stack after the outage.
    subprocess.run(["docker", "compose", "stop", "sql"], check=True, timeout=30)
    history_error = request("/api/bookings/mine", 500, token=token)
    creation_error = create(token, booking_payload(12), 500)
    for problem in (history_error, creation_error):
        assert problem["status"] == 500 and problem["title"]
        assert not problem.get("detail")
    print("Both booking endpoints returned Problem Details with SQL Server stopped.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--sql-outage", action="store_true", help="Stop SQL for the final outage check")
    options = parser.parse_args()
    if options.sql_outage:
        verify_sql_outage()
    else:
        main()
