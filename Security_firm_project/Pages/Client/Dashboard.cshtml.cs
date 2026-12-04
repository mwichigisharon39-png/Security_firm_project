using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using System.Security.Claims;

namespace Security_firm_project.Pages.Client
{
    [Authorize(Roles = "Client,Admin")]
    public class DashboardModel : PageModel
    {
        private readonly Security_firm_projectContext _context;

        public DashboardModel(Security_firm_projectContext context)
        {
            _context = context;
        }

        // ── Complaint form ──────────────────────────────────────────
        [BindProperty] public ClientComplaints ComplaintForm { get; set; } = default!;

        public SelectList PropertyList { get; set; } = default!;

        // ── Assigned property (auto-picked) ─────────────────────────────
        public int?    AssignedPropertyId   { get; set; }
        public string? AssignedPropertyName { get; set; }

        // ── Display data ────────────────────────────────────────────
        public List<Property>             Properties            { get; set; } = new();
        public List<Attendance>       ActiveGuards     { get; set; } = new();
        public List<ClientComplaints> MyComplaints     { get; set; } = new();
        public List<PropertyChangeRequest> MyPropertyChangeRequests { get; set; } = new();
        public bool PropertyChangeAwaitingSelection => MyPropertyChangeRequests.Any(r => r.Status == "Approved");

        public string DisplayName { get; set; } = "";
        public string? OrgName { get; set; }
        public int OnDutyCount { get; set; }
        public int RosteredToday { get; set; }
        public bool ShowAttendance => RosteredToday > 0;
        public int OpenIncidentCount { get; set; }
        public int OpenComplaintCount { get; set; }
        public List<string> OnDutyGuardNames { get; set; } = new();
        public List<string> SupervisorNames { get; set; } = new();
        public List<ClientPropertyRow> PropertyRows { get; set; } = new();
        /// <summary>NAN-26: every property this client owns (the "Viewing" switcher narrows <see cref="Properties"/>).</summary>
        public List<Property> AllProperties { get; set; } = new();

        public sealed class ClientPropertyRow
        {
            public Property Property { get; set; } = null!;
            public string? Location { get; set; }
            public int OnDuty { get; set; }
            public int Required { get; set; }
            public int CheckinsToday { get; set; }
            public int ComplaintsOpen { get; set; }
            public string LastPatrol { get; set; } = "None yet";
            public bool LastPatrolWarn { get; set; }
            public string Color { get; set; } = "";
            public string? Status { get; set; }
            /// <summary>This client's own property portal, or null when they cannot open that page.</summary>
            public string? Href { get; set; }
        }

        private int ClientUserPk { get; set; }

        // ── Feedback ────────────────────────────────────────────────
        [TempData] public string  StatusMessage { get; set; } = string.Empty;
        [TempData] public bool    IsSuccess     { get; set; }

        public string ClientUserId => User.FindFirstValue(ClaimTypes.Name) ?? "Unknown";

        public async Task<IActionResult> OnGetAsync()
        {
            // NAN-26: a main-login client with more than one property picks one (or All properties) first after signing in.
            if (PropertyPortal.PortalSessionSlug(User) == null && !ClientView.HasChoice(HttpContext)
                && (await ClientView.ForRequestAsync(_context, HttpContext)).Allowed.Count > 1)
                return RedirectToPage("/Client/PickProperty");
            await LoadDataAsync();
            return Page();
        }

        // POST: Submit complaint (main form OR alternate-site form)
        public async Task<IActionResult> OnPostComplaintAsync()
        {
            await LoadDataAsync();

            if (ComplaintForm == null)
            {
                IsSuccess = false;
                StatusMessage = "Invalid complaint submission.";
                return Page();
            }

            // Property change requests have their own page (/Client/PropertyChange). Complaints are only for the client's own properties.
            ComplaintForm.PropertyChangeReason = null;
            if ((!ComplaintForm.PropertyId.HasValue || ComplaintForm.PropertyId <= 0) && AssignedPropertyId.HasValue)
                ComplaintForm.PropertyId = AssignedPropertyId.Value;
            if ((!ComplaintForm.PropertyId.HasValue || ComplaintForm.PropertyId <= 0) && Properties.Count == 1)
                ComplaintForm.PropertyId = Properties[0].Id;
            if (!ComplaintForm.PropertyId.HasValue || !Properties.Any(s => s.Id == ComplaintForm.PropertyId.Value))
            {
                IsSuccess = false;
                StatusMessage = "You can only file complaints for your own properties.";
                return Page();
            }

            if (string.IsNullOrWhiteSpace(ComplaintForm.Subject) || string.IsNullOrWhiteSpace(ComplaintForm.Description))
            {
                IsSuccess = false;
                StatusMessage = "Subject and description are required.";
                return Page();
            }

            ComplaintForm.ClientUserId = ClientUserId;
            ComplaintForm.CreatedAt    = DateTime.UtcNow;
            ComplaintForm.Status       = "Open";

            _context.ClientComplaints.Add(ComplaintForm);
            await ClientComplaintAlerts.AddAsync(_context, ComplaintForm.PropertyId!.Value, ComplaintForm.Subject, ClientUserId);
            await _context.SaveChangesAsync();

            IsSuccess     = true;
            StatusMessage = "Your complaint has been submitted and is under review.";
            return RedirectToPage();
        }

        private async Task LoadDataAsync()
        {
            // ── Resolve client user first ─────────────────────────────
            var cId    = ClientUserId.ToLower();
            var cEmail = cId.Contains("@") ? cId : cId + "@security.com";

            var clientUser = await _context.Users.FirstOrDefaultAsync(u =>
                u.Role == "Client" && (
                    (u.Username != null && u.Username.ToLower() == cId) ||
                    (u.Email    != null && u.Email.ToLower()    == cId) ||
                    (u.Email    != null && u.Email.ToLower()    == cEmail)
                )
            );

            string? assignedPropertyName = clientUser?.AssignedProperty;

            // Fallback to in-memory store if not in DB
            if (string.IsNullOrWhiteSpace(assignedPropertyName))
            {
                if (Security_firm_project.Controllers.AccountController.Users.TryGetValue(ClientUserId, out var memUser) && !string.IsNullOrWhiteSpace(memUser.AssignedProperty))
                {
                    assignedPropertyName = memUser.AssignedProperty;
                }
                else if (Security_firm_project.Controllers.AccountController.Users.TryGetValue(cEmail, out var memUser2) && !string.IsNullOrWhiteSpace(memUser2.AssignedProperty))
                {
                    assignedPropertyName = memUser2.AssignedProperty;
                }
                else if (Security_firm_project.Services.AccountData.Users.TryGetValue(ClientUserId, out var dataUser) && !string.IsNullOrWhiteSpace(dataUser.AssignedProperty))
                {
                    assignedPropertyName = dataUser.AssignedProperty;
                }
                else if (Security_firm_project.Services.AccountData.Users.TryGetValue(cEmail, out var dataUser2) && !string.IsNullOrWhiteSpace(dataUser2.AssignedProperty))
                {
                    assignedPropertyName = dataUser2.AssignedProperty;
                }
            }

            // Show ONLY this client's properties (by ClientUserId and/or AssignedProperty name).
            // Never dump Property.ToListAsync() for every client.
            var clientPk = clientUser?.Id ?? -1;
            ClientUserPk = clientPk > 0 ? clientPk : 0;
            var allTenantProperties = await _context.Properties
                .Include(s => s.Organization)
                .Include(s => s.PropertyType)
                .Include(s => s.Region)
                .Include(s => s.Zone)!.ThenInclude(z => z!.Region)
                .ToListAsync();
            Properties = allTenantProperties.Where(s =>
                    (clientPk > 0 && s.ClientUserId == clientPk) ||
                    (!string.IsNullOrWhiteSpace(assignedPropertyName) &&
                     string.Equals(s.Name, assignedPropertyName, StringComparison.OrdinalIgnoreCase))
                ).ToList();

            // If nothing linked yet but AssignedProperty is set, still show that one property from tenant list.
            if (!Properties.Any() && !string.IsNullOrWhiteSpace(assignedPropertyName))
            {
                var match = allTenantProperties.FirstOrDefault(s =>
                    string.Equals(s.Name, assignedPropertyName, StringComparison.OrdinalIgnoreCase));
                if (match != null) Properties = new List<Property> { match };
            }

            if (!string.IsNullOrWhiteSpace(assignedPropertyName))
            {
                var matchedProperty = Properties.FirstOrDefault(s =>
                    string.Equals(s.Name, assignedPropertyName, StringComparison.OrdinalIgnoreCase));

                if (matchedProperty != null)
                {
                    AssignedPropertyId   = matchedProperty.Id;
                    AssignedPropertyName = matchedProperty.Name;

                    // Backfill ClientUserId so future queries scope correctly.
                    if (clientPk > 0 && matchedProperty.ClientUserId != clientPk)
                    {
                        matchedProperty.ClientUserId = clientPk;
                        try { await _context.SaveChangesAsync(); } catch { }
                    }
                }
            }

            // NAN-26: keep every own property for the switcher, then narrow to the "Viewing" choice (validated against this list).
            AllProperties = Properties;
            Properties = ClientView.Apply(Properties, ClientUserId);

            // Property picker for optional site-change: still limited to this client's properties.
            PropertyList = new SelectList(Properties, "Id", "Name", AssignedPropertyId);

            var propertyIds = Properties.Select(s => s.Id).ToList();

            var todayStartUtc = KenyaTime.TodayStartUtc(); // today in Kenya (EAT), as UTC
            ActiveGuards = await _context.Attendance
                .Include(a => a.Property)
                .Where(a => a.Timestamp >= todayStartUtc && a.Timestamp < todayStartUtc.AddDays(1) && a.IsWithinGeofence
                            && a.PropertyId.HasValue && propertyIds.Contains(a.PropertyId.Value))
                .OrderByDescending(a => a.Timestamp)
                .Take(20)
                .ToListAsync();

            MyComplaints = await ObPropertyLocation.WithPlace(_context.ClientComplaints)
                .Where(c => c.ClientUserId == ClientUserId)
                .OrderByDescending(c => c.CreatedAt)
                .ToListAsync();
            // Only complaints for the client's own properties (or with no property).
            MyComplaints = MyComplaints.Where(c => c.PropertyId == null || propertyIds.Contains(c.PropertyId.Value)).ToList();

            MyPropertyChangeRequests = await _context.PropertyChangeRequests
                .Include(r => r.FromProperty).Include(r => r.ToProperty)
                .Where(r => r.ClientUserId == ClientUserId)
                // NAN-27: only requests from the properties in view (all own properties, or the chosen one).
                .Where(r => r.FromPropertyId == null || propertyIds.Contains(r.FromPropertyId.Value))
                .OrderByDescending(r => r.CreatedAt)
                .Take(10)
                .ToListAsync();

            DisplayName = clientUser != null ? GuardIdentity.CanonicalId(clientUser) : ClientUserId;
            OrgName = User.FindFirst("OrganizationName")?.Value;
            OpenComplaintCount = MyComplaints.Count(c => !string.Equals(c.Status, "Resolved", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(c.Status, "Closed", StringComparison.OrdinalIgnoreCase));

            if (propertyIds.Count == 0) return;

            var since = DateTime.UtcNow.AddHours(-18);
            var openAtt = await _context.Attendance.AsNoTracking().Include(a => a.Property)
                .Where(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc() && a.PropertyId != null && propertyIds.Contains(a.PropertyId.Value))
                .ToListAsync();
            OnDutyGuardNames = openAtt.Select(a => a.GuardId).Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(id => id).ToList();
            OnDutyCount = OnDutyGuardNames.Count;

            var today = KenyaTime.Today();
            var from = OpsSupport.TodayUtcStartEat();
            var to = OpsSupport.TodayUtcEndEat();
            RosteredToday = await _context.ShiftAssignments.AsNoTracking()
                .Where(a => propertyIds.Contains(a.PropertyId) && a.Date == today)
                .Select(a => a.GuardUserId).Distinct().CountAsync();

            var openIncidents = await ClientPortal.ClientIncidents(_context.DigitalOB.AsNoTracking()) // client-facing incidents only
                .Where(d => propertyIds.Contains(d.PropertyId) && d.Status != "Resolved")
                .Select(d => d.PropertyId).ToListAsync();
            OpenIncidentCount = openIncidents.Count;
            var incidentProperties = openIncidents.ToHashSet();
            var missedProperties = (await _context.PatrolRounds.AsNoTracking()
                .Where(r => propertyIds.Contains(r.PropertyId) && r.Status == PatrolService.Missed
                    && ((r.ScheduledFor >= from && r.ScheduledFor < to) || (r.FinishedAt >= from && r.FinishedAt < to)))
                .Select(r => r.PropertyId).ToListAsync()).ToHashSet();

            var dayNow = PropertyPortal.IsDayNow();
            var patrolRows = await _context.PatrolRounds.AsNoTracking()
                .Where(r => propertyIds.Contains(r.PropertyId))
                .Select(r => new { r.PropertyId, r.Status, r.FinishedAt, r.ScheduledFor })
                .ToListAsync();
            var lastByProp = patrolRows
                .Select(r => new { r.PropertyId, r.Status, r.FinishedAt, r.ScheduledFor, When = r.FinishedAt ?? r.ScheduledFor })
                .Where(r => r.When != null)
                .GroupBy(r => r.PropertyId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.When).First());
            var openComplaintsByProp = MyComplaints
                .Where(c => c.PropertyId != null
                    && !string.Equals(c.Status, "Resolved", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(c.Status, "Closed", StringComparison.OrdinalIgnoreCase))
                .GroupBy(c => c.PropertyId!.Value)
                .ToDictionary(g => g.Key, g => g.Count());
            var checkinsByProp = ActiveGuards
                .Where(a => a.PropertyId != null)
                .GroupBy(a => a.PropertyId!.Value)
                .ToDictionary(g => g.Key, g => g.Select(a => a.GuardId).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase).Count());

            PropertyRows = Properties.Select((p, i) =>
            {
                var on = openAtt.Where(a => a.PropertyId == p.Id).Select(a => a.GuardId)
                    .Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                string? status = incidentProperties.Contains(p.Id) ? "Open incident"
                    : missedProperties.Contains(p.Id) ? "Missed patrol"
                    : on > 0 ? "On duty" : null;
                lastByProp.TryGetValue(p.Id, out var lp);
                var (label, warn) = lp == null
                    ? ("None yet", false)
                    : ClientPortal.LastPatrolLabel(lp.FinishedAt, lp.ScheduledFor, lp.Status);
                return new ClientPropertyRow
                {
                    Property = p,
                    Location = ObPropertyLocation.Describe(p).Summary,
                    OnDuty = on,
                    Required = dayNow ? p.DayGuardsRequired : p.NightGuardsRequired,
                    CheckinsToday = checkinsByProp.GetValueOrDefault(p.Id),
                    ComplaintsOpen = openComplaintsByProp.GetValueOrDefault(p.Id),
                    LastPatrol = label,
                    LastPatrolWarn = warn,
                    Color = PropertyPortal.CardColor(p, i),
                    Status = status,
                    Href = PortalHref(p)
                };
            }).ToList();

            var supIds = Properties.Where(p => p.SupervisorUserId != null).Select(p => p.SupervisorUserId!.Value).ToList();
            supIds.AddRange(await PropertySupervisorLinks.SupervisorIdsAsync(_context, Properties.Select(p => p.Id).ToList())); // NAN-47: every linked (ticked) supervisor
            supIds = supIds.Distinct().ToList();
            if (supIds.Count > 0)
            {
                var names = await _context.Users.AsNoTracking()
                    .Where(u => supIds.Contains(u.Id) && u.Role == "Supervisor")
                    .Select(u => u.Username ?? u.Email).ToListAsync();
                SupervisorNames = names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim()).Distinct().OrderBy(n => n).ToList();
            }
        }

        /// <summary>
        /// Portal dashboard for a property this client owns in their own company. A property with no open portal,
        /// or one whose company is not the signed-in company, stays unlinked.
        /// </summary>
        private string? PortalHref(Property p)
        {
            if (ClientUserPk <= 0 || p.ClientUserId != ClientUserPk) return null;
            if (!int.TryParse(User.FindFirstValue("OrganizationId"), out var orgId) || orgId <= 0 || p.OrganizationId != orgId)
                return null;
            var company = p.Organization?.Slug;
            if (string.IsNullOrWhiteSpace(company) || !PropertyPortal.IsOpen(p)) return null;
            return PropertyPortal.DashboardUrl(company, p.Slug);
        }
    }
}
