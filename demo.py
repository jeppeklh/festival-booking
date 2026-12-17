"""Send purchases to the running APIs and pause BookingService during payment."""

from collections import Counter
import json
from pathlib import Path
import signal
import subprocess
import sys
import time
from urllib.error import HTTPError, URLError
from urllib.request import Request, urlopen


BOOKING = "http://localhost:5181"
PAYMENT = "http://localhost:5182"
QUEUE = "http://localhost:15672/#/queues/%2F/festival.booking.payment-succeeded"
BATCH_SIZE = 5
PAUSE_SECONDS = 10


def compose(*args):
    # Ctrl+C must not interrupt Docker while it pauses or resumes the container.
    result = subprocess.run(
        ["docker", "compose", "--progress", "quiet", *args],
        cwd=Path(__file__).resolve().parent, start_new_session=True,
        text=True, capture_output=True,
    )
    if result.returncode:
        raise RuntimeError(result.stderr.strip() or f"docker compose {args[0]} failed")
    return result.stdout.splitlines()


def request(url, body=None, timeout=5):
    data = json.dumps(body).encode() if body is not None else None
    req = Request(url, data, {"Content-Type": "application/json"})
    with urlopen(req, timeout=timeout) as response:
        return json.load(response)


def refresh(pending, totals):
    for reservation_id, payment_id in list(pending.items()):
        status = request(f"{BOOKING}/reservations/{reservation_id}")
        if status["state"] not in ("Confirmed", "Refunded"):
            continue
        if status["paymentId"] != payment_id:
            raise RuntimeError("The reservation references a different payment.")
        totals[status["state"]] += 1
        del pending[reservation_id]


def display(totals, pending, service, *, first=False):
    rows = [
        ("BookingService", service),
        ("Reservations created", totals["reservations"]),
        ("Payments completed", totals["payments"]),
        ("Paid, awaiting confirmation", len(pending)),
        ("Tickets confirmed", totals["Confirmed"]),
        ("Payments refunded", totals["Refunded"]),
    ]
    if sys.stdout.isatty() and not first:
        print(f"\033[{len(rows)}A", end="")
    print("\n".join(f"  {name:<30}{value:>12}" for name, value in rows), flush=True)


def run():
    stopping = False

    def stop(signum, frame):
        nonlocal stopping
        stopping = True

    signal.signal(signal.SIGINT, stop)
    signal.signal(signal.SIGTERM, stop)
    if hasattr(signal, "SIGHUP"):
        signal.signal(signal.SIGHUP, stop)
    running = compose("ps", "--status", "running", "--services")
    if not {"booking", "payment", "rabbitmq"}.issubset(running):
        raise SystemExit("Start the project first: docker compose up --build -d")

    print(f"""FestivalBooking — Delayed payment confirmations

BookingService pauses for {PAUSE_SECONDS} seconds. Customers pay during the pause,
but their tickets stay unconfirmed until BookingService resumes.

{QUEUE}

  Ready         Confirmations waiting in the queue
  Unacked       Delivered but not yet acknowledged
  Consumer ack  BookingService acknowledges processed messages

Ctrl+C to stop
────────────────────────────────────────────""")

    totals = Counter()
    pending = {}
    display(totals, pending, "Running", first=True)
    while not stopping:
        reservations = []
        for _ in range(BATCH_SIZE):
            if stopping:
                return
            reservations.append(request(f"{BOOKING}/demo/reservations", {})["id"])
            totals["reservations"] += 1

        if stopping:
            return
        compose("pause", "booking")
        try:
            resume_at = time.monotonic() + PAUSE_SECONDS
            display(totals, pending, "Paused")
            for reservation_id in reservations:
                remaining = resume_at - time.monotonic()
                if stopping or remaining <= 0:
                    break
                receipt = request(f"{PAYMENT}/payments", {"reservationId": reservation_id},
                                  timeout=min(remaining, 5))
                totals["payments"] += 1
                pending[reservation_id] = receipt["id"]
                display(totals, pending, "Paused")
            while not stopping and time.monotonic() < resume_at:
                time.sleep(0.2)
        finally:
            try:
                compose("unpause", "booking")
            except RuntimeError as error:
                raise RuntimeError("Could not resume BookingService. Run docker compose unpause booking.") from error

        display(totals, pending, "Running")
        # Leave time to see the queue drain before starting the next batch.
        resumed = time.monotonic()
        while pending:
            elapsed = time.monotonic() - resumed
            if stopping and elapsed > 2:
                return
            if elapsed > 30:
                raise TimeoutError("Still waiting for ticket confirmations.")
            previous = len(pending)
            refresh(pending, totals)
            if len(pending) != previous:
                display(totals, pending, "Running")
            time.sleep(0.25)
        while not stopping and time.monotonic() - resumed < 10:
            time.sleep(0.25)


if __name__ == "__main__":
    try:
        run()
    except HTTPError as error:
        raise SystemExit(f"HTTP {error.code} at {error.url}. Run docker compose up --build -d.")
    except FileNotFoundError:
        raise SystemExit("Docker Compose is required.")
    except (URLError, ConnectionError):
        raise SystemExit("API unavailable. Start the project with docker compose up --build -d.")
    except (TimeoutError, RuntimeError) as error:
        raise SystemExit(str(error))
