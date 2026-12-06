# Reliable order processing

This experiment compares direct event publication with a transactional outbox and an idempotent consumer. An order service stores an order and publishes an OrderPlaced event to RabbitMQ. A reservation service consumes the event and stores a reservation in its own database.

## Design

Both services run as separate processes. Each owns a SQLite database on a separate Docker volume. In direct mode the order is committed before the event is published. In reliable mode the order and its outbox entry are committed in the same transaction. A background publisher sends pending entries and marks them as sent after broker confirmation. The reservation service records processed event IDs in the same transaction as the reservation.

The example has one queue, one publisher and one consumer. It does not model stock levels, payments, authentication or multiple publishers. The fault endpoints are intended only for the local experiment.

## Running

Requirements: Docker with Compose v2 and Python 3 for the experiment runner.

The default mode is reliable.

```sh
docker compose up --build -d
curl -X POST http://localhost:8080/orders/11111111-1111-1111-1111-111111111111
curl http://localhost:8080/orders/11111111-1111-1111-1111-111111111111
curl http://localhost:8081/reservations/11111111-1111-1111-1111-111111111111
docker compose down
```

The two GET endpoints report the stored order, pending outbox entries, committed deliveries and reservations. Reservation processing is asynchronous, so the first GET may precede delivery.

## Experiments

```sh
python3 experiments/run.py
```

The runner uses fresh databases for each mode, starts the services, submits orders, stops the relevant process through a fault endpoint and restarts it. It checks normal delivery, an order commit followed by a process exit, a consumer commit followed by a process exit before acknowledgement, and a publisher exit after confirmation but before marking its outbox entry as sent.

The runner prints the observed counts and exits with a nonzero status if an assertion fails. GitHub Actions runs the same script. Ports 8080 and 8081 need to be free. The runner removes only the containers and volumes belonging to its randomly named Compose project.

The direct mode is selected with DELIVERY_MODE=direct. A separate set of volumes is necessary when comparing modes.

## Recorded results

The [December 6 experiment run](https://github.com/AhmadAmerBakran/reliable-order-processing/actions/runs/47689949362) passed all seven cases. The observed counts and the tested commit are recorded in [results.json](experiments/results.json).

| Scenario | Direct deliveries / reservations | Reliable deliveries / reservations |
| --- | --- | --- |
| Normal | 1 / 1 | 1 / 1 |
| Exit after order commit | 0 / 0 | 1 / 1 |
| Exit after consumer commit | 2 / 2 | 2 / 1 |
| Exit after publisher confirmation | Not applicable | 2 / 1 |

Every case retained one order. The direct mode was observed for five seconds after the order service restarted. All reliable cases ended with no pending outbox entry.

## Limitations

Broker confirmation establishes broker acceptance, not completion of the reservation. Outbox publication can repeat. The idempotency key limits the effect of repeated delivery of the same event, not of distinct events or external side effects. Recovery assumes the service restarts, persisted data remains available and the broker can accept messages. The experiment is not a throughput or high availability benchmark.
