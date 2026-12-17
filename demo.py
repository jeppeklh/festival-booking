"""Run one purchase in an isolated Docker Compose project."""

import base64
from datetime import datetime
import json
from pathlib import Path
import subprocess
import sys
import time
from urllib.error import URLError
from urllib.request import Request, urlopen
from uuid import uuid4


PROJECT = "festival-demo-" + uuid4().hex[:10]
QUEUE = "festival.booking.payment-succeeded"


def compose(*args):
    return subprocess.check_output(
        ["docker", "compose", "--progress", "quiet", "-p", PROJECT,
         "-f", "compose.yaml", "-f", "compose.demo.yaml", *args],
        cwd=Path(__file__).resolve().parent, text=True,
    ).strip()


def request(url, body=None, headers=None):
    data = json.dumps(body).encode() if body else None
    req = Request(url, data, headers or {"Content-Type": "application/json"})
    with urlopen(req, timeout=5) as response:
        return json.load(response)


def wait_for(read, expected):
    deadline = time.monotonic() + 30
    while time.monotonic() < deadline:
        try:
            if read() == expected:
                return
        except (URLError, ConnectionError, TimeoutError):
            pass  # The container may be running before the API accepts connections.
        time.sleep(0.5)
    raise TimeoutError(f"Ventede forgæves på {expected!r}")


def pause(prompt):
    if sys.stdin.isatty():
        input(prompt)
    else:
        time.sleep(5)


def run():
    print("Starter BookingService, PaymentService og RabbitMQ…", flush=True)
    compose("up", "-d", "--build", "--quiet-build", "--wait")
    booking = "http://" + compose("port", "booking", "8080")
    payment = "http://" + compose("port", "payment", "8080")
    broker = "http://" + compose("port", "rabbitmq", "15672")
    token = base64.b64encode(b"festival:festival").decode()

    def ready():
        return request(f"{broker}/api/queues/%2F/{QUEUE}",
                       headers={"Authorization": f"Basic {token}"})["messages_ready"]

    for api in (booking, payment):
        wait_for(lambda: bool(request(api + "/swagger/v1/swagger.json")["paths"]), True)

    purchase = {"reservationId": str(uuid4())}
    reservation = request(booking + "/reservations", {**purchase, "customer": "Demo"})
    print(f"1. Billetten er reserveret. BookingService viser {reservation['state']}.")
    compose("stop", "booking")
    receipt = request(payment + "/payments", purchase)
    print("2. BookingService er stoppet. PaymentService har registreret betalingen.")
    wait_for(ready, 1)
    print(f"3. RabbitMQ viser Ready = 1. Betalingsbekræftelsen venter i køen.\n"
          f"   {broker}/#/queues/%2F/{QUEUE}\n"
          "   Log ind med festival som både brugernavn og adgangskode.")
    release = datetime.fromisoformat(reservation["releaseAt"]).astimezone()
    print(f"   Reservationen udløber kl. {release:%H:%M:%S}.")
    pause("Tryk Enter for at starte BookingService igen… ")

    compose("start", "booking")
    booking = "http://" + compose("port", "booking", "8080")
    status = f"{booking}/reservations/{reservation['id']}"
    wait_for(lambda: request(status)["state"] in ("Confirmed", "Refunded"), True)
    wait_for(ready, 0)
    state = request(status)["state"]
    refunds = request(f"{payment}/payments/{receipt['id']}")["refundCount"]
    print(f"4. RabbitMQ viser Ready = 0. BookingService viser {state}. "
          f"Antal tilbagebetalinger: {refunds}.")
    print(f"   {status}")
    pause("Tryk Enter for at afslutte demoen… ")


if __name__ == "__main__":
    try:
        run()
    except KeyboardInterrupt:
        print()
    finally:
        compose("down", "--volumes", "--rmi", "local")
