using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace FestivalBooking.Tests;

public sealed class LiveApiTests
{
    [Fact]
    public async Task PaymentWorkerConfirmsPurchaseAcrossTwoLocalHttpServers()
    {
        var directory = Directory.CreateTempSubdirectory("festival-http-");
        try
        {
            await using var booking = BookingService.Program.Build([], b =>
            {
                b.WebHost.UseUrls("http://127.0.0.1:0");
                b.Logging.ClearProviders();
                b.Configuration["DatabasePath"] = Path.Combine(directory.FullName, "BookingDatabase.db");
            });
            await booking.StartAsync();

            await using var payment = PaymentService.Program.Build([], b =>
            {
                b.WebHost.UseUrls("http://127.0.0.1:0");
                b.Logging.ClearProviders();
                b.Configuration["DatabasePath"] = Path.Combine(directory.FullName, "PaymentDatabase.db");
                b.Configuration["BookingServiceUrl"] = booking.Urls.Single();
                b.Configuration["AutomaticDelivery"] = "true";
            });
            await payment.StartAsync();
            booking.Configuration["PaymentServiceUrl"] = payment.Urls.Single();

            using var client = new HttpClient();
            var id = Guid.NewGuid();
            var bookingUrl = booking.Urls.Single() + "/reservations";
            using var reserve = await client.PostAsJsonAsync(bookingUrl, new { reservationId = id, customer = "Køber" });
            Assert.Equal(HttpStatusCode.Created, reserve.StatusCode);
            var paymentsUrl = payment.Urls.Single() + "/payments";
            using var charge = await client.PostAsJsonAsync(paymentsUrl, new { reservationId = id });
            charge.EnsureSuccessStatusCode();
            var receipt = await charge.Content.ReadFromJsonAsync<PaymentView>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!(await client.GetFromJsonAsync<PaymentView>($"{paymentsUrl}/{receipt!.Id}", timeout.Token))!.ConfirmationDelivered)
                await Task.Delay(50, timeout.Token);
            var final = await client.GetFromJsonAsync<BookingView>($"{bookingUrl}/{id}");
            Assert.Equal("Confirmed", final!.State);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
