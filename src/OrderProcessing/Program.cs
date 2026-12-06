using OrderProcessing;

var builder = WebApplication.CreateBuilder(args);
var role = Environment.GetEnvironmentVariable("SERVICE_ROLE") ?? "order";
var mode = Environment.GetEnvironmentVariable("DELIVERY_MODE") ?? "reliable";
if (role is not ("order" or "reservation") || mode is not ("direct" or "reliable"))
    throw new InvalidOperationException("Invalid service role or delivery mode.");

var reliable = mode == "reliable";
var database = new Database("/data/service.db", role);
var broker = new Broker();
var fault = new Fault();
builder.Services.AddSingleton(database);
builder.Services.AddSingleton(broker);
builder.Services.AddSingleton(fault);

if (role == "order" && reliable)
    builder.Services.AddHostedService<OutboxPublisher>();
if (role == "reservation")
    builder.Services.AddHostedService(sp => new ReservationWorker(database, broker, fault, reliable));

var app = builder.Build();
app.MapGet("/health", () =>
{
    try
    {
        using var connection = broker.Connect();
        using var channel = broker.OpenChannel(connection);
        return Results.Ok(new { role, mode });
    }
    catch (Exception exception)
    {
        Console.WriteLine($"Readiness: {exception.Message}");
        return Results.StatusCode(503);
    }
});

if (role == "order")
    OrderEndpoints.Map(app, database, broker, fault, reliable);
else
    ReservationEndpoints.Map(app, database, fault);

app.Run();
