using System.Net;
using System.Net.Http.Json;
using Lidessa.Api.Models;
using Lidessa.Api.Tests.Infrastructure;

namespace Lidessa.Api.Tests;

public class ChangePasswordEndpointsTests : IAsyncLifetime
{
    private readonly LmsApiFactory _api = new();
    private static readonly AppUser Admin = new() { Id = 1, Name = "Admin", Email = "admin@lidessa.test", Role = "admin" };
    private static readonly AppUser Customer = new()
    {
        Id = 2, Name = "Cliente", Email = "cliente@lidessa.test", Role = "cliente", Active = true,
        PasswordHash = BCrypt.Net.BCrypt.HashPassword("vieja123"),
    };

    public Task InitializeAsync() => _api.SeedAsync(db =>
    {
        db.Users.AddRange(Admin, Customer);
        return Task.CompletedTask;
    });

    public async Task DisposeAsync() => await _api.DisposeAsync();

    private async Task<HttpStatusCode> Login(string password) =>
        (await _api.CreateClient().PostAsJsonAsync("/api/auth/login", new { email = Customer.Email, password })).StatusCode;

    private async Task<HttpStatusCode> Change(HttpClient client, string current, string next) =>
        (await client.PostAsJsonAsync("/api/auth/me/password", new { currentPassword = current, newPassword = next })).StatusCode;

    [Fact]
    public async Task Owner_needs_the_current_password_to_change_it()
    {
        var me = _api.ClientFor(Customer);
        Assert.Equal(HttpStatusCode.Unauthorized, await Change(_api.CreateClient(), "vieja123", "nueva123"));
        Assert.Equal(HttpStatusCode.BadRequest, await Change(me, "otra", "nueva123"));
        Assert.Equal(HttpStatusCode.BadRequest, await Change(me, "vieja123", "corta"));
        Assert.Equal(HttpStatusCode.OK, await Login("vieja123"));

        Assert.Equal(HttpStatusCode.NoContent, await Change(me, "vieja123", "nueva123"));
        Assert.Equal(HttpStatusCode.OK, await Login("nueva123"));
        Assert.NotEqual(HttpStatusCode.OK, await Login("vieja123"));
    }

    [Fact]
    public async Task Only_an_admin_can_set_the_password_of_another_account()
    {
        var url = $"/api/auth/users/{Customer.Id}";
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.ClientFor(Customer).PutAsJsonAsync(url, new { password = "nueva123" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _api.ClientFor(Admin).PutAsJsonAsync(url, new { name = "Otro" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await Login("vieja123"));

        Assert.Equal(HttpStatusCode.OK, (await _api.ClientFor(Admin).PutAsJsonAsync(url, new { password = "nueva123" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await Login("nueva123"));
    }
}
