using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lidessa.Api.Services;
using Microsoft.Extensions.Options;

namespace Lidessa.Api.Services.Notifications;

// Envía el aviso como correo real a través de la API de Resend. Mismo
// contrato que ConsoleNotificationService (ver INotificationService) — quien
// dispara el aviso no sabe ni le importa cuál de las dos está registrada.
public class ResendNotificationService : INotificationService
{
    private static readonly HashSet<string> WelcomeCategories = new()
    {
        NotificationCategories.SuppliesAccountCreated,
        NotificationCategories.StudentAccountCreated,
    };

    private readonly HttpClient _http;
    private readonly ResendOptions _options;
    private readonly FrontendOptions _frontendOptions;
    private readonly ILogger<ResendNotificationService> _logger;

    public ResendNotificationService(HttpClient http, IOptions<ResendOptions> options, IOptions<FrontendOptions> frontendOptions, ILogger<ResendNotificationService> logger)
    {
        _http = http;
        _options = options.Value;
        _frontendOptions = frontendOptions.Value;
        _logger = logger;
    }

    public async Task<bool> SendAsync(NotificationMessage message, CancellationToken cancellationToken = default)
    {
        if (!message.HasRecipient || string.IsNullOrWhiteSpace(message.RecipientEmail))
        {
            _logger.LogWarning(
                "[Notificación:{Category}] Descartada: no tiene correo de destinatario (asunto: {Subject})",
                message.Category, message.Subject);
            return false;
        }

        var payload = new
        {
            from = $"{_options.FromName} <{_options.FromEmail}>",
            to = new[] { message.RecipientEmail },
            subject = message.Subject,
            html = BuildHtml(message),
        };

        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "emails") { Content = JsonContent.Create(payload) };
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _options.ApiKey);
            var response = await _http.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogWarning(
                    "[Notificación:{Category}] Resend respondió {Status} para {Email}: {Body}",
                    message.Category, response.StatusCode, message.RecipientEmail, body);
                return false;
            }

            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            _logger.LogWarning(ex,
                "[Notificación:{Category}] No se pudo entregar el correo a {Email}",
                message.Category, message.RecipientEmail);
            return false;
        }
    }

    // Mismo envoltorio de marca para todos los avisos (header con el
    // degradado azul-dorado que ya usan los botones principales del sitio,
    // tarjeta blanca, pie de página) — el código de recuperar contraseña se
    // resalta en una caja aparte, y los avisos de bienvenida llevan un botón
    // directo al sitio, en vez de dejar todo como texto plano.
    private string BuildHtml(NotificationMessage message)
    {
        var bodyHtml = System.Net.WebUtility.HtmlEncode(message.Body).Replace("\n", "<br/>");
        var codeBox = "";
        var ctaButton = "";

        if (message.Category == NotificationCategories.PasswordReset)
        {
            var match = Regex.Match(message.Body, @"\b(\d{6})\b");
            if (match.Success)
            {
                var code = match.Value;
                bodyHtml = System.Net.WebUtility.HtmlEncode(message.Body.Replace(code, "").Trim())
                    .Replace("  ", " ").Replace("\n", "<br/>");
                codeBox = $@"
                <div style=""margin:28px 0;text-align:center;"">
                  <span style=""display:inline-block;padding:16px 32px;border-radius:12px;
                    background:#f0f4fa;border:1px solid #c4dafa;color:#005187;
                    font-size:32px;font-weight:700;letter-spacing:8px;font-family:Arial,sans-serif;"">
                    {code}
                  </span>
                </div>";
            }
        }
        else if (!string.IsNullOrWhiteSpace(message.ActionUrl))
        {
            ctaButton = $@"
                <div style=""margin:28px 0 8px;text-align:center;"">
                  <a href=""{message.ActionUrl}"" target=""_blank""
                    style=""display:inline-block;padding:13px 32px;border-radius:999px;
                    background:linear-gradient(135deg,#005187 0%,#4d82bc 55%,#b8860b 100%);
                    color:#ffffff;font-family:Arial,sans-serif;font-size:14px;font-weight:700;
                    text-decoration:none;letter-spacing:0.3px;"">
                    {System.Net.WebUtility.HtmlEncode(message.ActionLabel ?? "Ir a Lidessa →")}
                  </a>
                </div>";
        }
        else if (WelcomeCategories.Contains(message.Category))
        {
            ctaButton = $@"
                <div style=""margin:28px 0 8px;text-align:center;"">
                  <a href=""{_frontendOptions.BaseUrl}"" target=""_blank""
                    style=""display:inline-block;padding:13px 32px;border-radius:999px;
                    background:linear-gradient(135deg,#005187 0%,#4d82bc 55%,#b8860b 100%);
                    color:#ffffff;font-family:Arial,sans-serif;font-size:14px;font-weight:700;
                    text-decoration:none;letter-spacing:0.3px;"">
                    Ir a Lidessa →
                  </a>
                </div>";
        }

        return $@"
<div style=""font-family:Georgia,'Times New Roman',serif;background:#eef2f7;padding:40px 16px;"">
  <style>
    @import url('https://fonts.googleapis.com/css2?family=Cinzel:wght@700&display=swap');
  </style>
  <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"">
    <tr><td align=""center"">
      <table role=""presentation"" width=""480"" cellpadding=""0"" cellspacing=""0""
        style=""background:#ffffff;border-radius:14px;overflow:hidden;border:1px solid #e2e8f0;
        box-shadow:0 4px 24px rgba(0,30,60,0.08);"">
        <tr>
          <td style=""background:linear-gradient(135deg,#00345c 0%,#005187 45%,#4d82bc 80%,#b8860b 100%);
            padding:30px 32px;text-align:center;"">
            <span style=""font-family:'Cinzel',Georgia,'Times New Roman',serif;color:#ffffff;
              font-size:26px;font-weight:700;letter-spacing:1.5px;"">Lide<span style=""color:#f4d58d;"">ssa</span></span>
          </td>
        </tr>
        <tr><td style=""height:4px;background:linear-gradient(90deg,#b8860b,#f4d58d,#b8860b);""></td></tr>
        <tr>
          <td style=""padding:36px 32px;color:#1f2937;font-size:15px;line-height:1.7;font-family:Arial,Helvetica,sans-serif;"">
            {bodyHtml}
            {codeBox}
            {ctaButton}
          </td>
        </tr>
        <tr>
          <td style=""padding:18px 32px;background:#f8fafc;border-top:1px solid #e2e8f0;
            color:#94a3b8;font-size:12px;font-family:Arial,Helvetica,sans-serif;text-align:center;"">
            Lidessa · Este es un correo automático, no responda a esta dirección.
          </td>
        </tr>
      </table>
    </td></tr>
  </table>
</div>";
    }
}
