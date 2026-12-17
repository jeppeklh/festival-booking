"""Send purchases to the running FestivalBooking APIs."""

import json
import time
from urllib.error import HTTPError, URLError
from urllib.request import Request, urlopen


BOOKING = "http://localhost:5181"
PAYMENT = "http://localhost:5182"
QUEUE = "http://localhost:15672/#/queues/%2F/festival.booking.payment-succeeded"


def request(url, body=None):
    data = json.dumps(body).encode() if body is not None else None
    req = Request(url, data, {"Content-Type": "application/json"})
    with urlopen(req, timeout=5) as response:
        return json.load(response)


def wait_for_result(url, payment_id):
    deadline = time.monotonic() + 30
    while time.monotonic() < deadline:
        status = request(url)
        if status["state"] in ("Confirmed", "Refunded"):
            if status["paymentId"] != payment_id:
                raise RuntimeError("The reservation references a different payment.")
            return status["state"]
        time.sleep(0.25)
    raise TimeoutError(f"Still waiting for confirmation at {url}")


def run():
    print(f"RabbitMQ  {QUEUE}\n")
    print(f" #  {'Reservation ID':36}  Status")
    print("─" * 70)
    for number in range(1, 6):
        reservation_id = request(f"{BOOKING}/demo/reservations", {})["id"]
        url = f"{BOOKING}/reservations/{reservation_id}"
        initial = request(url)["state"]
        print(f"{number:2}  {reservation_id}  {initial} → ", end="", flush=True)
        receipt = request(f"{PAYMENT}/payments", {"reservationId": reservation_id})
        print(wait_for_result(url, receipt["id"]), flush=True)


if __name__ == "__main__":
    try:
        run()
    except HTTPError as error:
        raise SystemExit(f"HTTP {error.code} at {error.url}. Check the running API version.")
    except (URLError, ConnectionError):
        raise SystemExit("API unavailable. Start the project with docker compose up --build -d.")
    except (TimeoutError, RuntimeError) as error:
        raise SystemExit(str(error))
    except KeyboardInterrupt:
        raise SystemExit(130)
