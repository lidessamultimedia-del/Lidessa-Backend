using System.Net;
using System.Net.Http.Json;
using Lidessa.Api.Dtos.Auth;
using Lidessa.Api.Models;
using Lidessa.Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Lidessa.Api.Tests;

public class RegisterEndpointsTests : IAsyncLifetime
{
    private readonly LmsApiFactory _api = new();

    public Task InitializeAsync() => _api.SeedAsync(db =>
    {
        db.Courses.AddRange(
            new Course { Id = 1, Name = "Con clave", Capacity = 1, Published = true, Listed = true, SelfEnrollment = true, RequiresPassword = true, PasswordHash = BCrypt.Net.BCrypt.HashPassword("curso123") },
            new Course { Id = 2, Name = "Cerrado", Capacity = 5, Published = true, Listed = true, SelfEnrollment = false },
            new Course { Id = 3, Name = "Borrador", Capacity = 5, Published = false, Listed = true, SelfEnrollment = true });
        return Task.CompletedTask;
    });

    public async Task DisposeAsync() => await _api.DisposeAsync();

    private Task<HttpResponseMessage> Register(string email, string role = "estudiante", long? courseId = null, string? coursePassword = null) =>
        _api.CreateClient().PostAsJsonAsync("/api/auth/register", new
        {
            name = "Persona", email, password = "clave123", role, courseId, coursePassword,
            documentNumber = "CC 10", address = "Calle 1", courseInterest = role == "estudiante" ? "Con clave" : null,
        });

    [Fact]
    public async Task Keeps_the_details_written_in_the_form()
    {
        Assert.Equal(HttpStatusCode.Created, (await Register("c@x.test", "cliente")).StatusCode);
        await Register("e@x.test");

        var client = await _api.QueryAsync(db => db.Users.SingleAsync(u => u.Email == "c@x.test"));
        Assert.Equal("CC 10", client.DocumentNumber);
        Assert.Equal("Calle 1", client.Address);
        var profile = await _api.QueryAsync(db => db.PersonProfiles.SingleAsync());
        Assert.Equal("Con clave", profile.CourseInterest);
    }

    [Fact]
    public async Task Self_enrollment_checks_the_course_password_before_creating_the_account()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Register("a@x.test", courseId: 1, coursePassword: "mala")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Register("a@x.test", courseId: 1)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Register("a@x.test", courseId: 2)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Register("a@x.test", courseId: 3)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Register("a@x.test", "cliente", 1, "curso123")).StatusCode);
        Assert.False(await _api.QueryAsync(db => db.Users.AnyAsync()));

        var enrolled = await (await Register("a@x.test", courseId: 1, coursePassword: "curso123")).Content.ReadFromJsonAsync<UserResponse>();
        Assert.Equal(1, enrolled!.EnrolledCourseId);

        // Sin cupo: la cuenta se crea, pero sin inscripción.
        var late = await (await Register("b@x.test", courseId: 1, coursePassword: "curso123")).Content.ReadFromJsonAsync<UserResponse>();
        Assert.Null(late!.EnrolledCourseId);
        Assert.Equal(1, await _api.QueryAsync(db => db.CourseEnrollments.CountAsync()));
    }
}
