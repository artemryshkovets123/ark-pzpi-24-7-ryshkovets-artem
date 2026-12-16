using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RoboStand.Api;
using RoboStand.Core;
using RoboStand.Infrastructure;

namespace RoboStand.Tests;

public sealed class Lab3IntegrationTests(TestApiFactory factory) : IClassFixture<TestApiFactory>
{
    [Fact]
    public async Task Admin_controls_quota_and_concurrent_requests()
    {
        var (admin, _) = await CreateClientAsync(RoleNames.Administrator);
        var (user, userId) = await CreateClientAsync(RoleNames.Developer);
        using (admin)
        using (user)
        {
            Guid first = await StandAsync();
            Guid second = await StandAsync();
            Assert.Equal(HttpStatusCode.Forbidden, (await user.PutAsJsonAsync($"/api/admin/users/{userId}/quota", new QuotaChange(60))).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"/api/admin/users/{userId}/quota", new QuotaChange(60))).StatusCode);
            DateTime start = DateTime.UtcNow.Date.AddDays(3).AddHours(10);
            Task<HttpResponseMessage>[] requests =
            [
                user.PostAsJsonAsync("/api/reservations", new ReservationRequest(first, start, start.AddMinutes(40))),
                user.PostAsJsonAsync("/api/reservations", new ReservationRequest(second, start.AddHours(1), start.AddHours(1).AddMinutes(40)))
            ];
            HttpResponseMessage[] responses = await Task.WhenAll(requests);
            Assert.Single(responses, item => item.StatusCode == HttpStatusCode.Created);
            Assert.Single(responses, item => item.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"/api/admin/users/{userId}/role", new RoleChange(RoleNames.Blocked))).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await user.GetAsync("/api/users/me")).StatusCode);
        }
    }

    [Fact]
    public async Task Simulation_requires_confirmation_and_deduplicates_telemetry()
    {
        var (owner, ownerId) = await CreateClientAsync(RoleNames.Developer);
        var (oper, _) = await CreateClientAsync(RoleNames.Operator);
        var (admin, _) = await CreateClientAsync(RoleNames.Administrator);
        using (owner)
        using (oper)
        using (admin)
        {
            Guid standId = await StandAsync();
            Guid reservationId = Guid.NewGuid();
            DateTime now = DateTime.UtcNow;
            using (IServiceScope scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<RoboStandDbContext>();
                db.Reservations.Add(new Reservation
                {
                    Id = reservationId,
                    UserId = ownerId,
                    StandId = standId,
                    StartUtc = now.AddMinutes(-1),
                    EndUtc = now.AddMinutes(20),
                    CreatedAtUtc = now.AddMinutes(-2)
                });
                await db.SaveChangesAsync();
            }

            Guid version = Guid.Parse("30000000-0000-0000-0000-000000000001");
            HttpResponseMessage created = await owner.PostAsJsonAsync("/api/runs", new
            { reservationId, exerciseVersionId = version, parameters = new { } });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            JsonElement response = await created.Content.ReadFromJsonAsync<JsonElement>();
            Guid id = response.GetProperty("id").GetGuid();
            string path = $"/api/operator/runs/{id}";
            Assert.Equal(HttpStatusCode.Conflict, (await oper.PostAsync(path + "/simulate-start", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(path + "/confirm", new ConfirmRunRequest(true))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await oper.PostAsJsonAsync(path + "/confirm", new ConfirmRunRequest(false))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await oper.PostAsJsonAsync(path + "/confirm", new ConfirmRunRequest(true))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await oper.PostAsync(path + "/simulate-start", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await oper.PostAsync(path + "/simulate-start", null)).StatusCode);
            DateTime sample = DateTime.UtcNow;
            sample = sample.AddTicks(-(sample.Ticks % 10));
            var batch = new TelemetryBatch([
                new Measurement(Guid.NewGuid(), 1, sample, "temperature", 20, "C"),
                new Measurement(Guid.NewGuid(), 2, sample, "temperature", 24, "C")]);
            HttpResponseMessage first = await oper.PostAsJsonAsync(path + "/simulate-telemetry", batch);
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Equal(2, (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accepted").GetInt32());
            HttpResponseMessage repeated = await oper.PostAsJsonAsync(path + "/simulate-telemetry", batch);
            Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
            Assert.Equal(2, (await repeated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("duplicates").GetInt32());
            Assert.Equal(HttpStatusCode.OK, (await oper.PostAsJsonAsync(path + "/simulate-finish", new FinishRunRequest(true))).StatusCode);
            JsonElement stats = await owner.GetFromJsonAsync<JsonElement>($"/api/runs/{id}/statistics");
            Assert.Equal("Completed", stats.GetProperty("status").GetString());
            Assert.Equal(22m, stats.GetProperty("measurements")[0].GetProperty("mean").GetDecimal());
            Assert.Equal(HttpStatusCode.NotFound, (await oper.GetAsync($"/api/runs/{id}/statistics")).StatusCode);
            string from = Uri.EscapeDataString(now.AddHours(-1).ToString("o"));
            string to = Uri.EscapeDataString(now.AddHours(1).ToString("o"));
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/admin/statistics/stands/{standId}/csv?from={from}&to={to}")).StatusCode);
        }
    }

    private async Task<(HttpClient Client, Guid Id)> CreateClientAsync(string role)
    {
        HttpClient client = factory.CreateClient();
        string email = $"lab3-{Guid.NewGuid():N}@example.test";
        string password = $"A1!{Guid.NewGuid():N}";
        HttpResponseMessage registration = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, password));
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        UserResponse user = (await registration.Content.ReadFromJsonAsync<UserResponse>())!;
        if (role != RoleNames.Developer)
        {
            using IServiceScope scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<RoboStandDbContext>();
            AppUser entity = await db.Users.SingleAsync(item => item.Id == user.Id);
            entity.RoleName = role;
            await db.SaveChangesAsync();
        }

        HttpResponseMessage login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        AuthResponse auth = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return (client, user.Id);
    }

    private async Task<Guid> StandAsync()
    {
        var stand = new Stand { Id = Guid.NewGuid(), Name = $"Lab3 {Guid.NewGuid():N}" };
        using IServiceScope scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RoboStandDbContext>();
        db.Stands.Add(stand);
        await db.SaveChangesAsync();
        return stand.Id;
    }
}
