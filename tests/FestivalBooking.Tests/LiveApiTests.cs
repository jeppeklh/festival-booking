using System.Net;
using System.Net.Http.Json;
using Festival.Messaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using Xunit;

namespace FestivalBooking.Tests;

[Collection("RabbitMQ")]
public sealed class LiveApiTests(BrokerFixture broker)
{
    [Theory]
    [InlineData(false, "Confirmed", 0)]
    [InlineData(true, "Refunded", 1)]
    public async Task WorkerPublishesAndBookingProcessesPayment(bool stopBooking, string state, int refunds)
    {
        var directory = Directory.CreateTempSubdirectory("festival-http-");
        var queueName = "festival.live." + Guid.NewGuid().ToString("N");
        var clock = new ScenarioClock();
        try
        {
            void Configure(WebApplicationBuilder builder)
            {
                builder.WebHost.UseUrls("http://127.0.0.1:0");
                builder.Logging.ClearProviders();
                builder.Configuration["RabbitMQ:Uri"] = broker.Uri;
                builder.Configuration["RabbitMQ:Queue"] = queueName;
            }

            await using var payment = PaymentService.Program.Build([], b =>
            {
                Configure(b);
                b.Configuration["DatabasePath"] = Path.Combine(directory.FullName, "payment.db");
            });
            await payment.StartAsync();
            var paymentUrl = payment.Urls.Single();
            WebApplication BuildBooking() => BookingService.Program.Build([], b =>
            {
                Configure(b);
                b.Configuration["PaymentServiceUrl"] = paymentUrl;
                b.Configuration["DatabasePath"] = Path.Combine(directory.FullName, "booking.db");
                b.Services.AddSingleton<TimeProvider>(clock);
            });

            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            var id = Guid.NewGuid();
            await using var booking = BuildBooking();
            await booking.StartAsync();
            var url = booking.Urls.Single();
            using var reserved = await client.PostAsJsonAsync(url + "/reservations", new { reservationId = id, customer = "Køber" });
            Assert.Equal(HttpStatusCode.Created, reserved.StatusCode);
            if (stopBooking) await booking.StopAsync();

            clock.At(4);
            using var charge = await client.PostAsJsonAsync(paymentUrl + "/payments", new { reservationId = id });
            charge.EnsureSuccessStatusCode();
            var receipt = await charge.Content.ReadFromJsonAsync<PaymentView>();
            var receiptUrl = paymentUrl + "/payments/" + receipt!.Id;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (!(await client.GetFromJsonAsync<PaymentView>(receiptUrl, timeout.Token))!.ConfirmationDispatched)
                await Task.Delay(50, timeout.Token);

            await using var restartedBooking = stopBooking ? BuildBooking() : null;
            if (restartedBooking is not null)
            {
                var queue = payment.Services.GetRequiredService<PaymentQueue>();
                await using var connection = await queue.Connect(timeout.Token);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: timeout.Token);
                Assert.Equal(1u, await channel.MessageCountAsync(queueName, timeout.Token));
                Assert.Equal(0, (await client.GetFromJsonAsync<PaymentView>(receiptUrl, timeout.Token))!.RefundCount);
                clock.At(6);
                await restartedBooking.StartAsync(timeout.Token);
                url = restartedBooking.Urls.Single();
            }
            while ((await client.GetFromJsonAsync<BookingView>($"{url}/reservations/{id}", timeout.Token))!.State != state)
                await Task.Delay(50, timeout.Token);
            Assert.Equal(refunds, (await client.GetFromJsonAsync<PaymentView>(receiptUrl, timeout.Token))!.RefundCount);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
