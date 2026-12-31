using System.ComponentModel.DataAnnotations;

namespace Lidessa.Api.Dtos.Supplies;

public class ResubmitProofRequest
{
    [Required(ErrorMessage = "Adjunte el nuevo comprobante")]
    public string ProofImageUrl { get; set; } = string.Empty;
}
