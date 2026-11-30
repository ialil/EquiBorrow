using System.Net;
using System.Net.Http.Json;
using EquiBorrow.Application;
using EquiBorrow.Domain;
using EquiBorrow.UI.Api;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EquiBorrow.Tests;

public sealed class TransportOutcomeTests
{
    [Fact]
    [Trait("TC6", "TC6-E07a")]
    [Trait("API", "API-01")]
    public async Task Api_client_reports_transport_failure_without_http_status()
    {
        using var http = new HttpClient(new ControlledHandler((_, _) => throw new HttpRequestException("private transport detail")))
        {
            BaseAddress = new Uri("https://equiborrow.invalid/")
        };
        var api = new ApiClient(http);
        var response = await api.SendAsync(HttpMethod.Get, "api/v1/equipment", null, default);
        Assert.Equal(0, response.Status);
        Assert.True(response.NoResponse);
        Assert.False(response.OutcomeUnknown);

        var result = await new ViewEquipmentCatalogService(api).ExecuteAsync();
        Assert.False(result.Success);
        Assert.Equal(OperationOutcome.Failed, result.Outcome);
        Assert.Contains("Cannot reach the EquiBorrow API", result.Message);
        Assert.DoesNotContain("private transport detail", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    [Trait("TC6", "TC6-E07b")]
    [Trait("API", "API-01")]
    public async Task Api_client_distinguishes_a_received_500_from_transport_failure()
    {
        using var http = new HttpClient(new ControlledHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("{\"code\":\"server_error\",\"message\":\"The server could not complete the request.\"}")
        })))
        {
            BaseAddress = new Uri("https://equiborrow.invalid/")
        };
        var service = new ViewEquipmentCatalogService(new ApiClient(http));
        var result = await service.ExecuteAsync();

        Assert.False(result.Success);
        Assert.Equal(OperationOutcome.Failed, result.Outcome);
        Assert.Contains("server reported an error (HTTP 500)", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Cannot reach", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class ControlledHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}

[Collection(PostgreSqlTestCollection.Name)]
public sealed class TransportAndPersistenceTests(TestDatabaseFixture fixture)
{
    [Fact]
    [Trait("TC6", "TC6-E07c")]
    [Trait("API", "API-11")]
    public async Task Lost_checkout_acknowledgement_is_unknown_without_retry_and_commit_state_is_verified()
    {
        await fixture.ResetAsync();
        using var factory = fixture.CreateFactory();
        using var handler = new LoseCheckoutAcknowledgementHandler(factory.Server.CreateHandler());
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") };
        var service = new CheckOutMultipleEquipmentService(new ApiClient(http));

        var result = await service.ExecuteAsync(4, new[] { 2, 6 }, TestDatabaseFixture.Today.AddDays(2));

        Assert.False(result.Success);
        Assert.Equal(OperationOutcome.UnknownOutcome, result.Outcome);
        Assert.Contains("Refresh and verify the result before retrying", result.Message);
        Assert.Equal(1, handler.CheckoutCalls);
        await using var db = await fixture.CreateFreshContextAsync();
        var rows = await db.Borrowings.AsNoTracking().Where(row => row.StudentId == 4 && row.Status == BorrowingStatus.Active).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(await db.Equipment.AsNoTracking().Where(item => item.Id == 2 || item.Id == 6).ToListAsync(), item => Assert.False(item.IsAvailable));
    }

    [Fact]
    [Trait("TC6", "TC6-E08")]
    [Trait("API", "API-10")]
    public async Task Created_and_returned_data_survives_fresh_contexts_and_host_restart()
    {
        await fixture.ResetAsync();
        int studentId;
        int equipmentId;
        int borrowingId;
        using (var firstFactory = fixture.CreateFactory())
        using (var firstClient = firstFactory.CreateClient())
        {
            using var studentResponse = await TestAssertions.PostAsync(firstClient, "/api/v1/students", new
            {
                studentNumber = "ST-900", fullName = "Restart Test", contact = (string?)null
            });
            Assert.Equal(HttpStatusCode.Created, studentResponse.StatusCode);
            using var studentBody = await TestAssertions.ReadJsonAsync(studentResponse);
            studentId = studentBody.RootElement.GetProperty("id").GetInt32();

            using var equipmentResponse = await TestAssertions.PostAsync(firstClient, "/api/v1/equipment", new
            {
                equipmentCode = "EQ-900", name = "Restart Item", description = (string?)null
            });
            Assert.Equal(HttpStatusCode.Created, equipmentResponse.StatusCode);
            using var equipmentBody = await TestAssertions.ReadJsonAsync(equipmentResponse);
            equipmentId = equipmentBody.RootElement.GetProperty("id").GetInt32();

            using var borrowingResponse = await TestAssertions.PostAsync(firstClient, "/api/v1/borrowings", new
            {
                studentId, equipmentId, expectedReturnDate = TestDatabaseFixture.Today.AddDays(1)
            });
            Assert.Equal(HttpStatusCode.Created, borrowingResponse.StatusCode);
            using var borrowingBody = await TestAssertions.ReadJsonAsync(borrowingResponse);
            borrowingId = borrowingBody.RootElement.GetProperty("id").GetInt32();
        }

        using (var restartedFactory = fixture.CreateFactory())
        using (var restartedClient = restartedFactory.CreateClient())
        {
            using var student = await restartedClient.GetAsync($"/api/v1/students/{studentId}");
            Assert.Equal(HttpStatusCode.OK, student.StatusCode);
            using var equipment = await restartedClient.GetAsync($"/api/v1/equipment/{equipmentId}");
            Assert.Equal(HttpStatusCode.OK, equipment.StatusCode);
            using var borrowing = await restartedClient.GetAsync($"/api/v1/borrowings/{borrowingId}");
            Assert.Equal(HttpStatusCode.OK, borrowing.StatusCode);
            using var borrowingBody = await TestAssertions.ReadJsonAsync(borrowing);
            Assert.Equal("Active", TestAssertions.ReadString(borrowingBody.RootElement, "status"));

            await using (var db = await fixture.CreateFreshContextAsync())
            {
                Assert.True(await db.Borrowings.AsNoTracking().AnyAsync(row => row.Id == borrowingId && row.StudentId == studentId && row.EquipmentId == equipmentId));
                Assert.False(await db.Equipment.AsNoTracking().Where(row => row.Id == equipmentId).Select(row => row.IsAvailable).SingleAsync());
            }

            using var returned = await restartedClient.PostAsJsonAsync($"/api/v1/borrowings/{borrowingId}/return", new { }, TestAssertions.Json);
            Assert.Equal(HttpStatusCode.OK, returned.StatusCode);
        }

        await using var afterReturn = await fixture.CreateFreshContextAsync();
        var retained = await afterReturn.Borrowings.AsNoTracking().SingleAsync(row => row.Id == borrowingId);
        Assert.Equal(BorrowingStatus.Returned, retained.Status);
        Assert.Equal(TestDatabaseFixture.Today, retained.ReturnDate);
        Assert.True(await afterReturn.Equipment.AsNoTracking().Where(row => row.Id == equipmentId).Select(row => row.IsAvailable).SingleAsync());
    }

    private sealed class LoseCheckoutAcknowledgementHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public int CheckoutCalls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (request.Method == HttpMethod.Post && request.RequestUri?.AbsolutePath.EndsWith("/api/v1/checkout-requests", StringComparison.Ordinal) == true)
            {
                CheckoutCalls++;
                response.Dispose();
                throw new TaskCanceledException("Acknowledgement lost after server response.");
            }
            return response;
        }
    }
}
