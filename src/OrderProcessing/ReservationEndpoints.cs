namespace OrderProcessing;

public static class ReservationEndpoints
{
    public static void Map(WebApplication app, Database database, Fault fault)
    {
        app.MapGet("/reservations/{id:guid}", (Guid id) =>
        {
            using var connection = database.Open();
            var value = id.ToString();
            return Results.Ok(new
            {
                deliveries = Database.Count(connection,
                    "SELECT COUNT(*) FROM Deliveries WHERE OrderId = $id", value),
                reservations = Database.Count(connection,
                    "SELECT COUNT(*) FROM Reservations WHERE OrderId = $id", value)
            });
        });

        app.MapPost("/faults/consumer", () =>
        {
            fault.Arm();
            return Results.Ok();
        });
    }
}
