using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Messages
{
    /// <summary>Admin: a guard's message & warning history (90-day counts per type, final-warning suggestion text).</summary>
    [Authorize(Roles = "Admin")]
    public class HistoryModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public HistoryModel(Security_firm_projectContext db) { _db = db; }

        public User? Guard { get; set; }
        public int GuardUserId { get; set; }
        public string GuardName { get; set; } = "";
        public bool IsSupervisor { get; set; }
        public GuardMessaging.History Stats { get; set; } = default!;
        public List<GuardMessage> Items { get; set; } = new();

        /// <summary>guard = user id, username, email or canonical id.</summary>
        public async Task<IActionResult> OnGetAsync(string? guard)
        {
            var org = EmergencyExitService.OrgId(User);
            var key = (guard ?? "").Trim();
            if (key.Length == 0) return RedirectToPage("/Messages/Index");
            if (int.TryParse(key, out var uid)) Guard = await _db.Users.FirstOrDefaultAsync(u => u.Id == uid && (u.Role == "Guard" || u.Role == "Supervisor") && u.OrganizationId == org);
            Guard ??= await GuardIdentity.FindGuardAsync(_db, key);
            if (Guard != null && Guard.OrganizationId != org) Guard = null;
            if (Guard != null) { GuardUserId = Guard.Id; GuardName = Guard.Role == "Supervisor" ? $"Supervisor {GuardMessaging.DisplayName(Guard)}" : GuardIdentity.CanonicalId(Guard); IsSupervisor = Guard.Role == "Supervisor"; }
            else if (int.TryParse(key, out uid) && await _db.GuardMessages.AnyAsync(m => m.OrganizationId == org && m.GuardUserId == uid))
            { GuardUserId = uid; GuardName = await _db.GuardMessages.Where(m => m.GuardUserId == uid).Select(m => m.GuardName).FirstAsync() + " (account removed)"; }
            else return NotFound();
            Stats = await GuardMessaging.HistoryAsync(_db, org, GuardUserId);
            Items = await _db.GuardMessages.Where(m => m.OrganizationId == org && m.GuardUserId == GuardUserId).OrderByDescending(m => m.SentAt).Take(200).ToListAsync();
            return Page();
        }
    }
}
