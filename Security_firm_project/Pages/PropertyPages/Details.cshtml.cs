using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Models;
using Security_firm_project.Data;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.PropertyPages;

[Authorize(Roles = "Admin,Supervisor,Office")]
[HasPermission(PermissionKeys.PropertiesManage)]
public class DetailsModel : PageModel
{
    private readonly Security_firm_projectContext _context;
    private readonly ISecretProvider _secrets;

    public DetailsModel(Security_firm_projectContext context, ISecretProvider secrets)
    {
        _context = context;
        _secrets = secrets;
    }

    public Property Property { get; set; } = default!;
    public List<(string Label, string Key, string Value)> PropertySecrets { get; set; } = new();

    [BindProperty] public string? NewSecretLabel { get; set; }
    [BindProperty] public string? NewSecretValue { get; set; }
    [TempData] public string? StatusMessage { get; set; }

    private static string KeyPrefix(int propertyId) => $"property:{propertyId}:";

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (id is null) return NotFound();
        var property = await _context.Properties.FirstOrDefaultAsync(m => m.Id == id);
        if (property is null || !_context.IsInCurrentTenant(property)) return NotFound();
        if (!await SupervisorScope.CanSeePropertyAsync(_context, User, property.Id)) return Forbid();
        Property = property;
        await LoadSecretsAsync(property.Id);
        return Page();
    }

    public async Task<IActionResult> OnPostAddSecretAsync(int id)
    {
        var property = await _context.Properties.FirstOrDefaultAsync(m => m.Id == id);
        if (property is null || !_context.IsInCurrentTenant(property)) return NotFound();
        if (!await SupervisorScope.CanSeePropertyAsync(_context, User, property.Id)) return Forbid();
        Property = property;

        var label = (NewSecretLabel ?? "").Trim();
        var value = (NewSecretValue ?? "").Trim();
        if (string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(value))
        {
            StatusMessage = "Label and value are required.";
            await LoadSecretsAsync(property.Id);
            return Page();
        }

        var slug = new string(label.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());
        var key = KeyPrefix(property.Id) + slug;
        await _secrets.SetSecretAsync(key, value);
        StatusMessage = $"Saved credential '{label}'.";
        return RedirectToPage(new { id });
    }

    private async Task LoadSecretsAsync(int propertyId)
    {
        var prefix = KeyPrefix(propertyId);
        var rows = await _context.Secrets
            .Where(s => s.Key.StartsWith(prefix))
            .OrderBy(s => s.Key)
            .ToListAsync();
        PropertySecrets = rows.Select(s => (
            Label: s.Key.Substring(prefix.Length).Replace('_', ' '),
            Key: s.Key,
            Value: s.Value
        )).ToList();
    }
}
