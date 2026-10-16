namespace Security_firm_project.Services
{
    /// <summary>Model for Views/Shared/_PasswordChecklist.cshtml.</summary>
    public sealed record PasswordChecklistModel(string PasswordId, string? ConfirmId = null, bool AddToggles = true);
}
