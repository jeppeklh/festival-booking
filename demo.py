"""Generate demo purchases against the running FestivalBooking APIs."""

from collections import Counter
import json
import signal
import sys
import time
from urllib.error import HTTPError, URLError
from urllib.request import Request, urlopen


BOOKING = "http://localhost:5181"
PAYMENT = "http://localhost:5182"
QUEUE = "http://localhost:15672/#/queues/%2F/festival.booking.payment-succeeded"

# Give the queue time to drain between delayed confirmations.
DELAY_EVERY = 16
MAX_PENDING = 15


def request(url, body=None):
    data = json.dumps(body).encode() if body is not None else None
    req = Request(url, data, {"Content-Type": "application/json"})
    with urlopen(req, timeout=5) as response:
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


def display(totals, pending, redraw):
    rows = [
        ("Reservations created", totals["reservations"]),
        ("Payments completed", totals["payments"]),
        ("Paid, awaiting confirmation", len(pending)),
        ("Tickets confirmed", totals["Confirmed"]),
        ("Payments refunded", totals["Refunded"]),
    ]
    if redraw and sys.stdout.isatty():
        print(f"\033[{len(rows)}A", end="")
    print("\n".join(f"  {name:<30}{count:>8}" for name, count in rows), flush=True)


def run():
    print(f"""FestivalBooking — Delayed payment confirmations

Some payment confirmations are delayed. Customers have paid,
but they are still waiting for their tickets.

RabbitMQ
{QUEUE}

Watch Ready rise as confirmations queue up, then fall as tickets are confirmed.

Message rates
  Publish               PaymentService sends confirmations
  Deliver (manual ack)  RabbitMQ delivers them to BookingService
  Consumer ack          BookingService acknowledges each confirmation

Ctrl+C to stop
────────────────────────────────────────""")

    # Finish any HTTP request in progress before stopping.
    stopping = False

    def stop(signum, frame):
        nonlocal stopping
        stopping = True

    signal.signal(signal.SIGINT, stop)
    pending = {}
    totals = Counter()
    next_purchase = 0
    last_display = None
    while not stopping:
        now = time.monotonic()
        if now >= next_purchase and len(pending) < MAX_PENDING:
            delay = totals["reservations"] % DELAY_EVERY == 0
            path = "/demo/reservations" + ("?delayConfirmation=true" if delay else "")
            reservation_id = request(BOOKING + path, {})["id"]
            totals["reservations"] += 1
            receipt = request(f"{PAYMENT}/payments", {"reservationId": reservation_id})
            totals["payments"] += 1
            pending[reservation_id] = receipt["id"]
            next_purchase = now + 1

        refresh(pending, totals)
        if totals != last_display:
            display(totals, pending, last_display is not None)
            last_display = totals.copy()
        time.sleep(0.5)


if __name__ == "__main__":
    try:
        run()
    except HTTPError as error:
        raise SystemExit(f"HTTP {error.code} at {error.url}. Run docker compose up --build -d.")
    except (URLError, ConnectionError):
        raise SystemExit("API unavailable. Start the project with docker compose up --build -d.")
    except (TimeoutError, RuntimeError) as error:
        raise SystemExit(str(error))
