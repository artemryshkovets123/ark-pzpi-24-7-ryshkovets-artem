using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RoboStand.Api;
using RoboStand.Core;
using RoboStand.Infrastructure;

namespace RoboStand.Tests;

public sealed class ApiIntegrationTests(TestApiFactory factory) : IClassFixture<TestApiFactory>
{
    [Fact]
    public async Task Health_catalog_and_openapi_are_available()
    {
        using HttpClient client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/db")).StatusCode);
        StandResponse[] stands = (await client.GetFromJsonAsync<StandResponse[]>("/api/stands"))!;
        Assert.Contains(stands, stand => stand.Name == "RoboStand A");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/exercises")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/swagger/v1/swagger.json")).StatusCode);
    }

    [Fact]
    public async Task Registration_authentication_and_roles_are_enforced()
    {
        using HttpClient client = factory.CreateClient();
        string email = $"lab2-{Guid.NewGuid():N}@example.test";
        string password = $"A1!{Guid.NewGuid():N}";

        HttpResponseMessage registered = await client.PostAsJsonAsync("/api/auth/register",
            new { email, password, role = RoleNames.Administrator });
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        UserResponse user = (await registered.Content.ReadFromJsonAsync<UserResponse>())!;
        Assert.Equal(RoleNames.Developer, user.Role);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/users/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/auth/login",
                new LoginRequest(email, "wrong-password"))).StatusCode);

        AuthResponse login = (await (await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest(email, password))).Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/users/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/audit")).StatusCode);
    }

    [Fact]
    public async Task Reservations_enforce_ownership_conflicts_validation_and_persistence()
    {
        using HttpClient first = await RegisterClientAsync();
        using HttpClient second = await RegisterClientAsync();
        Guid standId = await CreateTestStandAsync();
        DateTime start = DateTime.UtcNow.AddDays(4).Date.AddHours(12);

        var request = new ReservationRequest(standId, start, start.AddMinutes(30));
        HttpResponseMessage created = await first.PostAsJsonAsync("/api/reservations", request);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        ReservationResponse booking = (await created.Content.ReadFromJsonAsync<ReservationResponse>())!;

        Assert.Equal(HttpStatusCode.NotFound,
            (await second.GetAsync($"/api/reservations/{booking.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await second.DeleteAsync($"/api/reservations/{booking.Id}")).StatusCode);
        string scheduleUrl = $"/api/stands/{standId}/schedule?from={Uri.EscapeDataString(start.ToString("o"))}"
            + $"&to={Uri.EscapeDataString(start.AddHours(1).ToString("o"))}";
        ScheduleEntry[] schedule = (await first.GetFromJsonAsync<ScheduleEntry[]>(scheduleUrl))!;
        Assert.Contains(schedule, entry => entry.ReservationId == booking.Id);
        Assert.Equal(HttpStatusCode.Conflict,
            (await second.PostAsJsonAsync("/api/reservations",
                new ReservationRequest(standId, start.AddMinutes(10), start.AddMinutes(40)))).StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await second.PostAsJsonAsync("/api/reservations",
                new ReservationRequest(standId, start.AddMinutes(30), start.AddMinutes(60)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await first.PostAsJsonAsync("/api/reservations",
                new ReservationRequest(standId, start, start))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await first.PostAsJsonAsync("/api/reservations",
                new ReservationRequest(standId, start, start.AddMinutes(61)))).StatusCode);

        DateTime concurrentStart = start.AddHours(2);
        Task<HttpResponseMessage> firstRequest = first.PostAsJsonAsync("/api/reservations",
            new ReservationRequest(standId, concurrentStart, concurrentStart.AddMinutes(30)));
        Task<HttpResponseMessage> secondRequest = second.PostAsJsonAsync("/api/reservations",
            new ReservationRequest(standId, concurrentStart, concurrentStart.AddMinutes(30)));
        HttpResponseMessage[] responses = await Task.WhenAll(firstRequest, secondRequest);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);

        Assert.Equal(HttpStatusCode.NoContent,
            (await first.DeleteAsync($"/api/reservations/{booking.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await second.PostAsJsonAsync("/api/reservations", request)).StatusCode);

        using IServiceScope scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RoboStandDbContext>();
        Reservation saved = (await db.Reservations.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == booking.Id))!;
        Assert.Equal(ReservationStatuses.Cancelled, saved.Status);
    }

    [Fact]
    public async Task Runs_telemetry_and_device_scope_are_enforced()
    {
        using HttpClient owner = await RegisterClientAsync();
        using HttpClient stranger = await RegisterClientAsync();
        Guid standId = await CreateTestStandAsync();
        Guid otherStandId = Guid.Parse("10000000-0000-0000-0000-000000000002");
        DateTime start = DateTime.UtcNow.AddDays(5).Date.AddHours(12);
        HttpResponseMessage created = await owner.PostAsJsonAsync("/api/reservations",
            new ReservationRequest(standId, start, start.AddMinutes(30)));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        ReservationResponse reservation = (await created.Content.ReadFromJsonAsync<ReservationResponse>())!;
        string deviceKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var run = new ExerciseRun
        {
            Id = Guid.NewGuid(),
            ReservationId = reservation.Id,
            ExerciseVersionId = Guid.Parse("30000000-0000-0000-0000-000000000001"),
            Status = "Completed",
            ResultJson = "{}",
            CreatedAtUtc = DateTime.UtcNow
        };
        var device = new IoTDevice
        {
            Id = Guid.NewGuid(),
            StandId = standId,
            Name = "test-device",
            KeyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(deviceKey))),
            CreatedAtUtc = DateTime.UtcNow
        };

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RoboStandDbContext>();
            db.ExerciseRuns.Add(run);
            db.IoTDevices.Add(device);
            db.TelemetryEvents.Add(new TelemetryEvent
            {
                Id = Guid.NewGuid(),
                ExerciseRunId = run.Id,
                StandId = standId,
                IoTDeviceId = device.Id,
                SequenceNumber = 1,
                CapturedAtUtc = DateTime.UtcNow,
                Metric = "temperature",
                Value = 21.5m,
                Unit = "C"
            });
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/api/runs/{run.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await owner.GetAsync($"/api/runs/{run.Id}/telemetry")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await stranger.GetAsync($"/api/runs/{run.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await stranger.GetAsync($"/api/runs/{run.Id}/telemetry")).StatusCode);

        using HttpClient deviceClient = factory.CreateClient();
        deviceClient.DefaultRequestHeaders.Add("X-Device-Id", device.Id.ToString());
        deviceClient.DefaultRequestHeaders.Add("X-Device-Key", deviceKey);
        Assert.Equal(HttpStatusCode.OK,
            (await deviceClient.GetAsync($"/api/iot/stands/{standId}/status")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await deviceClient.GetAsync($"/api/iot/stands/{otherStandId}/status")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await owner.GetAsync($"/api/iot/stands/{standId}/status")).StatusCode);
    }

    private async Task<HttpClient> RegisterClientAsync()
    {
        HttpClient client = factory.CreateClient();
        string email = $"lab2-{Guid.NewGuid():N}@example.test";
        string password = $"A1!{Guid.NewGuid():N}";
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(email, password));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        AuthResponse login = (await (await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest(email, password))).Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);
        return client;
    }

    private async Task<Guid> CreateTestStandAsync()
    {
        var stand = new Stand { Id = Guid.NewGuid(), Name = $"Test stand {Guid.NewGuid():N}" };
        using IServiceScope scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RoboStandDbContext>();
        db.Stands.Add(stand);
        await db.SaveChangesAsync();
        return stand.Id;
    }
}
