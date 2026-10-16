using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using System.Security.Claims;

namespace Security_firm_project.Pages.VisitorPages
{
    [Authorize(Roles = "Admin,Supervisor,Guard")]
    public class IndexModel : PageModel
    {
        private readonly Security_firm_projectContext _context;

        public IndexModel(Security_firm_projectContext context)
        {
            _context = context;
        }

        [BindProperty] public Visitor NewEntry { get; set; } = default!;

        public SelectList SiteList { get; set; } = default!;
        public List<Visitor> Entries { get; set; } = new();

        [BindProperty(SupportsGet = true)] public DateTime? FilterFrom { get; set; }
        [BindProperty(SupportsGet = true)] public DateTime? FilterTo { get; set; }
        [BindProperty(SupportsGet = true)] public string? Search { get; set; }

        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        public string CurrentGuardId => User.FindFirstValue(ClaimTypes.Name) ?? string.Empty;
        public bool IsGuardUser => User.IsInRole("Guard");

        public async Task OnGetAsync()
        {
            await LoadAsync();
            // Pre-fill "Time In" with the guard's local wall-clock time (LoadAsync
            // defaults it to UTC); guards almost always mean "now".
            NewEntry.TimeIn = LocalMinutePrecision();
        }

        // The picker is datetime-local with step="60", so a value carrying seconds is step-invalid
        // and the browser blocks the form with "Please enter a valid value".
        private static DateTime LocalMinutePrecision()
        {
            var now = DateTime.Now;
            return new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);
        }

        public async Task<IActionResult> OnPostAddAsync()
        {
            if (!ModelState.IsValid)
            {
                await LoadAsync();
                IsSuccess = false;
                StatusMessage = "Please fill in all required fields.";
                return Page();
            }

            if (User.IsInRole("Guard"))
            {
                NewEntry.GuardId = await GuardIdentity.ResolveCanonicalGuardIdAsync(_context, CurrentGuardId);
            }
            else
            {
                NewEntry.GuardId = CurrentGuardId;
            }

            NewEntry.LoggedAt = DateTime.UtcNow;
            if (NewEntry.TimeIn == default) NewEntry.TimeIn = LocalMinutePrecision();

            _context.Visitors.Add(NewEntry);
            await _context.SaveChangesAsync();

            IsSuccess = true;
            StatusMessage = "Visitor logged.";
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostCheckOutAsync(int id)
        {
            var entry = await _context.Visitors.FindAsync(id);
            if (entry == null)
            {
                IsSuccess = false;
                StatusMessage = "Visitor record not found.";
                return RedirectToPage();
            }

            entry.TimeOut = DateTime.Now;
            await _context.SaveChangesAsync();

            IsSuccess = true;
            StatusMessage = $"{entry.VisitorName} checked out.";
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            var entry = await _context.Visitors.FindAsync(id);
            if (entry != null)
            {
                _context.Visitors.Remove(entry);
                await _context.SaveChangesAsync();
            }
            IsSuccess = false;
            StatusMessage = "Visitor record deleted.";
            return RedirectToPage();
        }

        private async Task LoadAsync()
        {
            var sites = await _context.Site.ToListAsync();
            SiteList = new SelectList(sites, "Id", "Name");

            NewEntry ??= new Visitor();
            if (string.IsNullOrWhiteSpace(NewEntry.GuardId))
            {
                NewEntry.GuardId = User.IsInRole("Guard")
                    ? await GuardIdentity.ResolveCanonicalGuardIdAsync(_context, CurrentGuardId)
                    : CurrentGuardId;
            }

            var q = _context.Visitors.Include(v => v.Site).AsQueryable();

            if (FilterFrom.HasValue) q = q.Where(v => v.TimeIn >= FilterFrom.Value);
            if (FilterTo.HasValue)
            {
                var to = FilterTo.Value.Date.AddDays(1);
                q = q.Where(v => v.TimeIn < to);
            }
            if (!string.IsNullOrWhiteSpace(Search))
            {
                var s = Search.Trim().ToLower();
                q = q.Where(v => v.VisitorName.ToLower().Contains(s)
                               || v.IdNumber.ToLower().Contains(s)
                               || v.Purpose.ToLower().Contains(s));
            }

            Entries = await q.OrderByDescending(v => v.TimeIn).Take(200).ToListAsync();
        }
    }
}
