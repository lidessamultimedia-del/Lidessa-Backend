using System.ComponentModel.DataAnnotations;

namespace Lidessa.Api.Dtos.Auth;

public class UpdateMeRequest
{
    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [Required, EmailAddress, MaxLength(256)]
    public string Email { get; set; } = string.Empty;

    public string Phone { get; set; } = string.Empty;
    public string? DocumentNumber { get; set; }
    public string? Address { get; set; }
}
