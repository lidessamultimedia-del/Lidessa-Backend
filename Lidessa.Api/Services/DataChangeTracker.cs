using System.Collections.Concurrent;

namespace Lidessa.Api.Services;

// Lleva un contador por área del sitio que sube cada vez que una petición
// modifica datos. El frontend lo consulta cada pocos segundos (GET
// /api/changes, sin tocar la base) y solo vuelve a pedir las listas del área
// que cambió: así lo que edita el admin aparece en las demás vistas sin
// recargar la página.
//
// Vive en memoria: al reiniciar el servidor cambia el prefijo y todos los
// navegadores abiertos refrescan una vez.
public class DataChangeTracker
{
    private static readonly string[] Areas = { "supplies", "services", "blog", "settings", "pqrsf", "users", "lms" };

    private readonly string _bootId = Guid.NewGuid().ToString("N")[..8];
    private readonly ConcurrentDictionary<string, long> _versions = new();

    public IReadOnlyDictionary<string, string> Snapshot() =>
        Areas.ToDictionary(area => area, area => $"{_bootId}-{_versions.GetValueOrDefault(area)}");

    public void Track(string method, PathString path)
    {
        var area = AreaOf(method, path.Value ?? "");
        if (area is not null)
        {
            _versions.AddOrUpdate(area, 1, (_, version) => version + 1);
        }
    }

    private static string? AreaOf(string method, string path)
    {
        var parts = path.ToLowerInvariant().Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[0] != "api") return null;

        // El enlace "Ya me llegó" del correo es un GET, pero cierra el pedido.
        var isDeliveryLink = path.Contains("/confirm-delivery/", StringComparison.OrdinalIgnoreCase);
        if (!isDeliveryLink && (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method)))
        {
            return null;
        }

        return parts[1] switch
        {
            "supplies" => "supplies",
            "services" or "service-categories" => "services",
            "blog-posts" => "blog",
            "site-settings" => "settings",
            "pqrsf-tickets" => "pqrsf",
            "person-profiles" => "users",
            // Entrar, salir o renovar la sesión no cambia nada visible para otros.
            "auth" => parts.Length > 2 && parts[2] is "login" or "refresh" or "logout" or "forgot-password" or "reset-password"
                ? null
                : "users",
            "files" => null,
            _ => "lms",
        };
    }
}
