using Lidessa.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Lidessa.Api.Controllers;

// Público a propósito: solo devuelve contadores por área, ningún dato.
[ApiController]
[Route("api/changes")]
public class ChangesController : ControllerBase
{
    private readonly DataChangeTracker _changes;

    public ChangesController(DataChangeTracker changes)
    {
        _changes = changes;
    }

    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult Get() => Ok(_changes.Snapshot());
}
