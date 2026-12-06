# Reliable order processing

A small integration experiment comparing direct event publication with a transactional outbox and an idempotent consumer. The workflow consists of an order service, RabbitMQ and a reservation service.

The experiment focuses on process failures between database commits, message publication and acknowledgements.
