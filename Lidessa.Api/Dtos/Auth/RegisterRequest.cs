using System.ComponentModel.DataAnnotations;

namespace Lidessa.Api.Dtos.Auth;

public class RegisterRequest
{
    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [Required, EmailAddress, MaxLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required, MinLength(6)]
    public string Password { get; set; } = string.Empty;

    [Required]
    public string Role { get; set; } = string.Empty;

    public string Phone { get; set; } = string.Empty;

    [MaxLength(40)]
    public string? DocumentNumber { get; set; }

    [MaxLength(300)]
    public string? Address { get; set; }

    // Registro de estudiante: lo que eligió en "Curso de interés".
    [MaxLength(200)]
    public string? CourseInterest { get; set; }

    // Curso con auto-inscripción: la cuenta queda inscrita al crearse.
    public long? CourseId { get; set; }

    public string? CoursePassword { get; set; }
}
