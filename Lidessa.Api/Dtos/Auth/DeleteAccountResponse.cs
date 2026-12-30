namespace Lidessa.Api.Dtos.Auth;

public static class AccountDeletionOutcomes
{
    public const string Deleted = "deleted";
    public const string Anonymized = "anonymized";
    public const string Blocked = "blocked";
}

public class DeleteAccountResponse
{
    public string Outcome { get; set; } = string.Empty;
    public string? Reason { get; set; }
}
