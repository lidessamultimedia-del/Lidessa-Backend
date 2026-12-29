using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace Lidessa.Api.Services.Notifications;

// Envía el aviso como correo real a través de la API de Resend. Mismo
// contrato que ConsoleNotificationService (ver INotificationService) — quien
// dispara el aviso no sabe ni le importa cuál de las dos está registrada.
public class ResendNotificationService : INotificationService
{
    private readonly HttpClient _http;
    private readonly ResendOptions _options;
    private readonly ILogger<ResendNotificationService> _logger;

    public ResendNotificationService(HttpClient http, IOptions<ResendOptions> options, ILogger<ResendNotificationService> logger)
    {
        _http = http;
        _options = options.Value;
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

    // Mismo envoltorio de marca para todos los avisos (header con los colores
    // de Lidessa, tarjeta blanca, pie de página) — el código de recuperar
    // contraseña además se resalta en una caja aparte, en vez de ir mezclado
    // en el párrafo, para que sea lo primero que salte a la vista.
    private static string BuildHtml(NotificationMessage message)
    {
        var bodyHtml = System.Net.WebUtility.HtmlEncode(message.Body).Replace("\n", "<br/>");
        var codeBox = "";

        if (message.Category == NotificationCategories.PasswordReset)
        {
            var match = Regex.Match(message.Body, @"\b(\d{6})\b");
            if (match.Success)
            {
                var code = match.Value;
                bodyHtml = System.Net.WebUtility.HtmlEncode(message.Body.Replace(code, "").Trim())
                    .Replace("  ", " ").Replace("\n", "<br/>");
                codeBox = $@"
                <div style=""margin:24px 0;text-align:center;"">
                  <span style=""display:inline-block;padding:14px 28px;border-radius:10px;
                    background:#f0f4fa;border:1px solid #c4dafa;color:#005187;
                    font-size:32px;font-weight:700;letter-spacing:8px;font-family:Arial,sans-serif;"">
                    {code}
                  </span>
                </div>";
            }
        }

        return $@"
<div style=""font-family:Arial,Helvetica,sans-serif;background:#f4f6f9;padding:32px 0;"">
  <style>
    @import url('https://fonts.googleapis.com/css2?family=Cinzel:wght@700&display=swap');
  </style>
  <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"">
    <tr><td align=""center"">
      <table role=""presentation"" width=""480"" cellpadding=""0"" cellspacing=""0""
        style=""background:#ffffff;border-radius:12px;overflow:hidden;border:1px solid #e2e8f0;"">
        <tr>
          <td style=""background:linear-gradient(135deg,#005187 0%,#003a61 100%);padding:24px 32px;"">
            <span style=""font-family:'Cinzel',Georgia,'Times New Roman',serif;color:#ffffff;
              font-size:22px;font-weight:700;letter-spacing:1px;"">Lide<span style=""color:#e8c766;"">ssa</span></span>
          </td>
        </tr>
        <tr>
          <td style=""padding:32px;color:#1f2937;font-size:15px;line-height:1.6;"">
            {bodyHtml}
            {codeBox}
          </td>
        </tr>
        <tr>
          <td style=""padding:16px 32px;background:#f8fafc;border-top:1px solid #e2e8f0;
            color:#94a3b8;font-size:12px;"">
            Lidessa · Este es un correo automático, no responda a esta dirección.
          </td>
        </tr>
      </table>
    </td></tr>
  </table>
</div>";
    }
}
