namespace OrderProcessing;

public static class OrderEndpoints
{
    public static void Map(WebApplication app, Database database, Broker broker, Fault fault, bool reliable)
    {
        app.MapPost("/orders/{id:guid}", (Guid id, bool? crashAfterCommit) =>
        {
            var message = new OrderPlaced(Guid.NewGuid(), id);
            lock (fault)
            {
                using (var connection = database.Open())
                using (var transaction = connection.BeginTransaction())
                {
                    using var order = Database.Command(connection, transaction,
                        "INSERT INTO Orders (Id) VALUES ($id) ON CONFLICT(Id) DO NOTHING",
                        ("$id", id.ToString()));
                    if (order.ExecuteNonQuery() == 0)
                        return Results.Conflict();

                    if (reliable)
                    {
                        using var entry = Database.Command(connection, transaction,
                            "INSERT INTO Outbox (EventId, OrderId) VALUES ($event, $order)",
                            ("$event", message.EventId.ToString()), ("$order", id.ToString()));
                        entry.ExecuteNonQuery();
                    }

                    transaction.Commit();
                }

                if (crashAfterCommit == true)
                    Fault.Crash("order commit");
            }

            if (!reliable)
            {
                try { broker.Publish(message); }
                catch (Exception exception)
                {
                    Console.WriteLine(exception.Message);
                    return Results.Json(new { id, saved = true, published = false }, statusCode: 503);
                }
            }

            return Results.Accepted($"/orders/{id}", new { id, eventId = message.EventId });
        });

        app.MapGet("/orders/{id:guid}", (Guid id) =>
        {
            using var connection = database.Open();
            var value = id.ToString();
            return Results.Ok(new
            {
                orders = Database.Count(connection, "SELECT COUNT(*) FROM Orders WHERE Id = $id", value),
                pending = Database.Count(connection,
                    "SELECT COUNT(*) FROM Outbox WHERE OrderId = $id AND Sent = 0", value),
                sent = Database.Count(connection,
                    "SELECT COUNT(*) FROM Outbox WHERE OrderId = $id AND Sent = 1", value)
            });
        });

        app.MapPost("/faults/publisher", () =>
        {
            if (!reliable) return Results.BadRequest();
            fault.Arm();
            return Results.Ok();
        });
    }
}
