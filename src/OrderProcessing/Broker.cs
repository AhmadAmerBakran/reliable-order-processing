using System.Text.Json;
using RabbitMQ.Client;

namespace OrderProcessing;

public sealed record OrderPlaced(Guid EventId, Guid OrderId);

public sealed class Broker
{
    private const string QueueName = "orders";
    private readonly ConnectionFactory factory = new()
    {
        HostName = Environment.GetEnvironmentVariable("RABBIT_HOST") ?? "rabbitmq",
        UserName = "demo",
        Password = "demo",
        AutomaticRecoveryEnabled = false,
        RequestedConnectionTimeout = TimeSpan.FromSeconds(5)
    };

    public IConnection Connect() => factory.CreateConnection();

    public IModel OpenChannel(IConnection connection)
    {
        var channel = connection.CreateModel();
        channel.QueueDeclare(QueueName, durable: true, exclusive: false,
            autoDelete: false, arguments: null);
        return channel;
    }

    public void Publish(OrderPlaced message)
    {
        using var connection = Connect();
        using var channel = OpenChannel(connection);
        channel.ConfirmSelect();

        var returned = 0;
        channel.BasicReturn += (_, _) => Interlocked.Exchange(ref returned, 1);
        var properties = channel.CreateBasicProperties();
        properties.Persistent = true;
        properties.MessageId = message.EventId.ToString();
        properties.ContentType = "application/json";
        channel.BasicPublish("", QueueName, mandatory: true, basicProperties: properties,
            body: JsonSerializer.SerializeToUtf8Bytes(message));
        channel.WaitForConfirmsOrDie(TimeSpan.FromSeconds(5));
        if (Volatile.Read(ref returned) != 0)
            throw new InvalidOperationException("The broker returned an unroutable event.");
    }

    public BasicGetResult? Receive(IModel channel) => channel.BasicGet(QueueName, autoAck: false);
}

public sealed class Fault
{
    private int armed;

    public void Arm() => Interlocked.Exchange(ref armed, 1);

    public void ExitIfArmed(string point)
    {
        if (Interlocked.Exchange(ref armed, 0) == 1)
            Crash(point);
    }

    public static void Crash(string point)
    {
        Console.WriteLine($"Process exit at {point}");
        Console.Out.Flush();
        Environment.Exit(73);
    }
}
