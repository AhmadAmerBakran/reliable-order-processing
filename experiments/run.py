import json
import os
import subprocess
import time
import urllib.error
import urllib.request
import uuid

ORDER = "http://127.0.0.1:8080"
RESERVATION = "http://127.0.0.1:8081"


def request(url, method="GET"):
    with urllib.request.urlopen(urllib.request.Request(url, method=method), timeout=12) as response:
        body = response.read()
        return json.loads(body) if body else None


def wait_for(check, description, timeout=60):
    deadline = time.monotonic() + timeout
    last = None
    while time.monotonic() < deadline:
        try:
            last = check()
            if last:
                return last
        except (OSError, urllib.error.URLError, ValueError):
            pass
        time.sleep(0.5)
    raise AssertionError(f"Timed out: {description}; last value: {last}")


def status(order_id):
    return request(f"{RESERVATION}/reservations/{order_id}")


def order_status(order_id):
    return request(f"{ORDER}/orders/{order_id}")


def submit(order_id, crash=False):
    suffix = "?crashAfterCommit=true" if crash else ""
    return request(f"{ORDER}/orders/{order_id}{suffix}", "POST")


def crash_submit(order_id, crash=False):
    try:
        submit(order_id, crash)
    except (OSError, urllib.error.URLError):
        # The process can exit before the HTTP response is returned.
        pass


def experiment(mode):
    project = "orderstudy" + uuid.uuid4().hex[:8]
    env = dict(os.environ, DELIVERY_MODE=mode)
    command = ["docker", "compose", "-p", project]

    def compose(*args, capture=False, check=True):
        return subprocess.run(command + list(args), env=env, check=check,
                              text=True, capture_output=capture)

    def wait_exit(service):
        container = compose("ps", "-a", "-q", service, capture=True).stdout.strip()
        assert container, service

        def exited():
            value = subprocess.check_output(
                ["docker", "inspect", "-f", "{{.State.Status}} {{.State.ExitCode}}", container],
                text=True).strip()
            return value == "exited 73"

        wait_for(exited, f"{service} exit code 73")

    def ready():
        return request(ORDER + "/health") and request(RESERVATION + "/health")

    def restart(service):
        compose("start", service)
        wait_for(ready, "services ready")

    def await_deliveries(order_id, count):
        def check():
            observed = status(order_id)
            return observed if observed["deliveries"] >= count else None
        return wait_for(check, f"{count} committed deliveries")

    def report(scenario, order_id):
        row = dict(mode=mode, scenario=scenario, order_id=order_id,
                   **order_status(order_id), **status(order_id))
        print(json.dumps(row), flush=True)
        return row

    try:
        compose("up", "--build", "-d")
        wait_for(ready, "services ready", timeout=90)

        normal = str(uuid.uuid4())
        submit(normal)
        await_deliveries(normal, 1)
        if mode == "reliable":
            wait_for(lambda: order_status(normal)["sent"] == 1, "normal event marked sent")
        row = report("normal", normal)
        assert row["orders"] == row["reservations"] == row["deliveries"] == 1

        lost = str(uuid.uuid4())
        crash_submit(lost, crash=True)
        wait_exit("order")
        restart("order")
        if mode == "reliable":
            await_deliveries(lost, 1)
            wait_for(lambda: order_status(lost)["sent"] == 1, "recovered event marked sent")
        else:
            # Observe the direct mode for a bounded recovery window.
            time.sleep(5)
        row = report("order commit before publication", lost)
        assert row["orders"] == 1
        assert row["reservations"] == row["deliveries"] == (1 if mode == "reliable" else 0)

        duplicate = str(uuid.uuid4())
        request(RESERVATION + "/faults/consumer", "POST")
        submit(duplicate)
        wait_exit("reservation")
        restart("reservation")
        await_deliveries(duplicate, 2)
        if mode == "reliable":
            wait_for(lambda: order_status(duplicate)["sent"] == 1, "event marked sent")
        row = report("consumer commit before acknowledgement", duplicate)
        assert row["orders"] == 1 and row["deliveries"] == 2
        assert row["reservations"] == (1 if mode == "reliable" else 2)

        if mode == "reliable":
            repeated = str(uuid.uuid4())
            request(ORDER + "/faults/publisher", "POST")
            crash_submit(repeated)
            wait_exit("order")
            restart("order")
            await_deliveries(repeated, 2)
            wait_for(lambda: order_status(repeated)["sent"] == 1, "republished event marked sent")
            row = report("publisher confirmation before marking sent", repeated)
            assert row["orders"] == 1 and row["deliveries"] == 2
            assert row["reservations"] == 1 and row["pending"] == 0

    finally:
        compose("logs", "--no-color", check=False)
        compose("down", "-v", "--remove-orphans", check=False)


if __name__ == "__main__":
    experiment("direct")
    experiment("reliable")
