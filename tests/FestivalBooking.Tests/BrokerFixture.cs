using Testcontainers.RabbitMq;
using Xunit;

namespace FestivalBooking.Tests;

[CollectionDefinition("RabbitMQ")]
public sealed class BrokerCollection : ICollectionFixture<BrokerFixture>;

public sealed class BrokerFixture : IAsyncLifetime
{
    private readonly RabbitMqContainer broker = new RabbitMqBuilder("rabbitmq:4-management")
        .WithUsername("festival").WithPassword("festival").Build();

    public string Uri => broker.GetConnectionString();
    public Task InitializeAsync() => broker.StartAsync();
    public Task DisposeAsync() => broker.DisposeAsync().AsTask();
}
