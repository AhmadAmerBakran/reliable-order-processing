using System.Text.Json;

namespace OrderProcessing;

public sealed class ReservationWorker(Database database, Broker broker, Fault fault, bool reliable)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var connection = broker.Connect();
                using var channel = broker.OpenChannel(connection);
                var delivery = broker.Receive(channel);
                if (delivery is not null)
                {
                    var message = JsonSerializer.Deserialize<OrderPlaced>(delivery.Body.Span)
                        ?? throw new InvalidOperationException("Empty event.");
                    Store(message);
                    fault.ExitIfArmed("reservation commit before acknowledgement");
                    channel.BasicAck(delivery.DeliveryTag, multiple: false);
                }
            }
            catch (Exception exception)
            {
                Console.WriteLine($"Consumer: {exception.Message}");
            }

            await Task.Delay(400, stoppingToken);
        }
    }

    private void Store(OrderPlaced message)
    {
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();

        using var delivery = Database.Command(connection, transaction,
            "INSERT INTO Deliveries (OrderId, EventId) VALUES ($order, $event)",
            ("$order", message.OrderId.ToString()), ("$event", message.EventId.ToString()));
        delivery.ExecuteNonQuery();

        var createReservation = true;
        if (reliable)
        {
            using var processed = Database.Command(connection, transaction,
                "INSERT INTO ProcessedEvents (EventId) VALUES ($event) ON CONFLICT(EventId) DO NOTHING",
                ("$event", message.EventId.ToString()));
            createReservation = processed.ExecuteNonQuery() == 1;
        }

        if (createReservation)
        {
            using var reservation = Database.Command(connection, transaction,
                "INSERT INTO Reservations (OrderId, EventId) VALUES ($order, $event)",
                ("$order", message.OrderId.ToString()), ("$event", message.EventId.ToString()));
            reservation.ExecuteNonQuery();
        }

        transaction.Commit();
    }
}
