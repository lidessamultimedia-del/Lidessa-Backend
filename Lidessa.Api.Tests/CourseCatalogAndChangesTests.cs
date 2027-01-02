using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Lidessa.Api.Dtos.Courses;
using Lidessa.Api.Models;
using Lidessa.Api.Tests.Infrastructure;

namespace Lidessa.Api.Tests;

public class CourseCatalogAndChangesTests : IAsyncLifetime
{
    private readonly LmsApiFactory _api = new();
    private static readonly AppUser Admin = new() { Id = 1, Name = "Admin", Email = "admin@lidessa.test", Role = "admin" };

    public Task InitializeAsync() => _api.SeedAsync(db =>
    {
        db.Users.Add(Admin);
        return Task.CompletedTask;
    });

    public async Task DisposeAsync() => await _api.DisposeAsync();

    private static object Course(object? visible = null) => new
    {
        name = "Curso", format = "topics", capacity = 10, listed = true, visible,
        startDate = "2027-02-01", completionTrackingEnabled = false,
        duration = "20 horas", modality = "Virtual", certified = true, intro = "Intro", objectives = new[] { "Uno" },
    };

    [Fact]
    public async Task Mine_returns_every_field_the_panel_sends_back_when_saving()
    {
        var created = await _api.ClientFor(Admin).PostAsJsonAsync("/api/courses", Course(false));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var course = Assert.Single((await _api.ClientFor(Admin).GetFromJsonAsync<List<MyCourseResponse>>("/api/courses/mine"))!);

        Assert.True(course.Listed);
        Assert.False(course.Visible);
        Assert.Equal(new DateOnly(2027, 2, 1), course.StartDate);
        Assert.False(course.CompletionTrackingEnabled);
        Assert.Equal("20 horas", course.Duration);
        Assert.Equal("Virtual", course.Modality);
        Assert.True(course.Certified);
        Assert.Equal("Intro", course.Intro);
        Assert.Equal(new[] { "Uno" }, course.Objectives);
    }

    [Fact]
    public async Task Changes_counter_moves_only_for_the_area_that_changed()
    {
        var before = await Changes();
        await _api.ClientFor(Admin).PostAsJsonAsync("/api/courses", Course());
        var after = await Changes();
        Assert.NotEqual(before.GetProperty("lms").ToString(), after.GetProperty("lms").ToString());
        Assert.Equal(before.GetProperty("supplies").ToString(), after.GetProperty("supplies").ToString());

        // Una petición rechazada no cambia nada.
        await _api.CreateClient().PostAsJsonAsync("/api/courses", Course());
        Assert.Equal(after.GetProperty("lms").ToString(), (await Changes()).GetProperty("lms").ToString());
    }

    private async Task<JsonElement> Changes() => await _api.CreateClient().GetFromJsonAsync<JsonElement>("/api/changes");
}
