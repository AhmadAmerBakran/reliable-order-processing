namespace OrderProcessing;

public sealed class OutboxPublisher(Database database, Broker broker, Fault fault) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                OrderPlaced? message;
                lock (fault)
                    message = ReadPending();
                if (message is not null)
                {
                    broker.Publish(message);
                    fault.ExitIfArmed("broker confirmation");
                    MarkSent(message.EventId);
                }
            }
            catch (Exception exception)
            {
                Console.WriteLine($"Publisher: {exception.Message}");
            }

            await Task.Delay(400, stoppingToken);
        }
    }

    private OrderPlaced? ReadPending()
    {
        using var connection = database.Open();
        using var command = Database.Command(connection, null,
            "SELECT EventId, OrderId FROM Outbox WHERE Sent = 0 ORDER BY rowid LIMIT 1");
        using var reader = command.ExecuteReader();
        return reader.Read()
            ? new OrderPlaced(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)))
            : null;
    }

    private void MarkSent(Guid eventId)
    {
        using var connection = database.Open();
        using var command = Database.Command(connection, null,
            "UPDATE Outbox SET Sent = 1 WHERE EventId = $id", ("$id", eventId.ToString()));
        command.ExecuteNonQuery();
    }
}
