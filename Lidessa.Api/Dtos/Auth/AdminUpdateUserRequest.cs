using System.ComponentModel.DataAnnotations;

namespace Lidessa.Api.Dtos.Auth;

// El admin edita nombre/correo/teléfono/documento/dirección de otra cuenta
// (profesor/estudiante/cliente) desde el panel. A diferencia de
// UpdateMeRequest (que siempre exige los 3 campos porque el formulario de
// "Mi perfil" los muestra todos), acá cada campo es opcional porque el panel
// a veces solo cambia uno (ej. renombrar el documento de un cliente).
public class AdminUpdateUserRequest
{
    [MaxLength(150)]
    public string? Name { get; set; }

    [EmailAddress, MaxLength(256)]
    public string? Email { get; set; }

    public string? Phone { get; set; }
    public string? DocumentNumber { get; set; }
    public string? Address { get; set; }

    // Solo si el admin marca "Cambiar contraseña" al editar la cuenta.
    [MinLength(6)]
    public string? Password { get; set; }
}
