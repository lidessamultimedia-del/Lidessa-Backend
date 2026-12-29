namespace Lidessa.Api.Services.Notifications;

public class ResendOptions
{
    public const string SectionName = "Resend";

    public string ApiKey { get; set; } = "";

    // Mientras no haya un dominio propio verificado en Resend, el remitente
    // tiene que ser la dirección de pruebas de Resend (solo entrega a la
    // cuenta dueña de la API key) — se cambia por un correo @lidessa.com el
    // día que se verifique el dominio ahí, sin tocar código.
    public string FromEmail { get; set; } = "onboarding@resend.dev";

    public string FromName { get; set; } = "Lidessa";
}
