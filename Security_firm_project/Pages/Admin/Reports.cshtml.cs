using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Admin
{
    /// <summary>Customizable admin reports with column picker, CSV export, print view and saved setups (org-scoped).</summary>
    [Authorize(Roles = "Admin,Office")]
[HasPermission(PermissionKeys.ReportsView)]
    public class ReportsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public ReportsModel(Security_firm_projectContext db) { _db = db; }

        public record Col(string Key, string Label, bool Default);
        public class ReportDef
        {
            public string Key = "", Title = "", DateLabel = "Date", KindLabel = "Type";
            public bool HasGuard = true, HasProperty = true, HasZone = true;
            public string[] Statuses = Array.Empty<string>();
            public string[] Kinds = Array.Empty<string>();
            public List<Col> Cols = new();
        }
        public class Filters
        {
            public DateTime? From { get; set; }
            public DateTime? To { get; set; }
            public int? PropertyId { get; set; }
            public int? ZoneId { get; set; }
            public int? RegionId { get; set; }
            public string? Guard { get; set; }
            public string? Status { get; set; }
            public string? Kind { get; set; }
        }

        private static Col C(string k, string l, bool d = true) => new(k, l, d);

        public static readonly Dictionary<string, ReportDef> Defs = new()
        {
            ["incidents"] = new ReportDef
            {
                Key = "incidents", Title = "Incidents", KindLabel = "Category",
                Statuses = new[] { "Open", "Assigned", "Resolved" },
                Cols = new() { C("id","#",false), C("date","Logged (EAT)"), C("property","Property"), C("zone","Zone"), C("guard","Guard"), C("category","Category"), C("priority","Priority"), C("status","Status"), C("shift","Shift",false), C("description","Description"), C("supervisor","Assigned supervisor",false), C("admin","Assigned admin",false), C("guardStatus","Guard task status",false), C("escalated","Escalated (EAT)",false), C("resolvedAt","Resolved (EAT)",false), C("resolvedBy","Resolved by",false), C("resolution","Resolution notes",false), C("verification","Verification",false), C("reopens","Reopen count",false) }
            },
            ["attendance"] = new ReportDef
            {
                Key = "attendance", Title = "Guard attendance / check-ins", DateLabel = "Check-in", KindLabel = "Shift",
                Statuses = new[] { "On shift", "Checked out", "Closed by admin", "Outside geofence" },
                Kinds = new[] { "Day", "Night" },
                Cols = new() { C("id","#",false), C("guard","Guard"), C("workId","Work ID",false), C("property","Property"), C("zone","Zone"), C("shift","Shift"), C("checkIn","Check-in (EAT)"), C("checkOut","Check-out (EAT)"), C("hours","Hours"), C("normalHrs","Normal hrs"), C("extraHrs","Extra hrs"), C("extReason","Extension reason"), C("approvedBy","Extension approved by"), C("inGeo","In geofence (in)"), C("outGeo","In geofence (out)",false), C("byAdmin","Closed by admin",false), C("closedBy","Closed by",false), C("note","Check-out note",false) }
            },
            ["visitors"] = new ReportDef
            {
                Key = "visitors", Title = "Visitor log", DateLabel = "Time in", HasGuard = true,
                Statuses = new[] { "On site", "Signed out" },
                Cols = new() { C("id","#",false), C("name","Visitor"), C("idNo","ID / passport (masked)"), C("phone","Phone",false), C("company","Company",false), C("purpose","Purpose"), C("host","Host"), C("hostPos","Host position",false), C("property","Property"), C("zone","Zone",false), C("guard","Logged by"), C("timeIn","Time in (EAT)"), C("timeOut","Time out (EAT)"), C("vehicle","Vehicle reg",false), C("signedOutBy","Signed out by",false), C("notes","Notes",false) }
            },
            ["ob"] = new ReportDef
            {
                Key = "ob", Title = "OB entries", KindLabel = "Entry type",
                Statuses = new[] { "Open", "Assigned", "Resolved" },
                Kinds = new[] { "Incident", "Complaint" },
                Cols = new() { C("id","#",false), C("date","Logged (EAT)"), C("property","Property"), C("zone","Zone"), C("guard","Guard"), C("entryType","Entry type"), C("category","Category"), C("priority","Priority"), C("status","Status"), C("shift","Shift"), C("description","Description") }
            },
            ["exits"] = new ReportDef
            {
                Key = "exits", Title = "Emergency exits", DateLabel = "Requested",
                Statuses = new[] { "Pending", "Approved", "Rejected", "Cancelled" },
                Kinds = EmergencyExitRequest.Types,
                Cols = new() { C("id","#",false), C("date","Requested (EAT)"), C("guard","Guard"), C("property","Property"), C("zone","Zone"), C("type","Type"), C("medical","Needs medical help"), C("status","Status"), C("description","Description",false), C("reviewedBy","Reviewed by"), C("reviewedAt","Reviewed (EAT)",false), C("note","Reviewer note",false), C("relief","Relief guard"), C("cover","Cover status"), C("timeToCover","Time to cover",false), C("checkedOut","Checked out (EAT)",false) }
            },
            ["requests"] = new ReportDef
            {
                Key = "requests", Title = "Complaints & requests", KindLabel = "Source / type",
                Statuses = new[] { "Open", "Assigned", "Pending", "Approved", "Rejected", "Completed", "Resolved", "Closed" },
                Kinds = new[] { "Guard complaint", "Client complaint", "Property change", "Guard requirement" },
                Cols = new() { C("kind","Source / type"), C("id","#",false), C("date","Submitted (EAT)"), C("client","Raised by"), C("property","Property"), C("zone","Zone"), C("subject","Subject / request"), C("detail","Details / reason"), C("status","Status"), C("reviewedBy","Reviewed by",false), C("reviewedAt","Reviewed (EAT)",false), C("reviewNote","Review note",false) }
            },
        };

        [BindProperty(SupportsGet = true)] public string Type { get; set; } = "incidents";
        [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
        [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
        [BindProperty(SupportsGet = true)] public int? PropertyId { get; set; }
        [BindProperty(SupportsGet = true)] public int? ZoneId { get; set; }
        [BindProperty(SupportsGet = true)] public int? RegionId { get; set; }
        [BindProperty(SupportsGet = true)] public string? Guard { get; set; }
        [BindProperty(SupportsGet = true)] public string? Status { get; set; }
        [BindProperty(SupportsGet = true)] public string? Kind { get; set; }
        [BindProperty(SupportsGet = true)] public List<string> Cols { get; set; } = new();
        [BindProperty(SupportsGet = true)] public int? Saved { get; set; }
        [BindProperty(SupportsGet = true)] public bool Print { get; set; }
        [BindProperty(SupportsGet = true)] public bool Run { get; set; }
        [BindProperty] public string? SaveName { get; set; }

        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        public ReportDef Def => Defs[Type];
        public List<Col> ShownCols { get; set; } = new();
        public List<Dictionary<string, string>> Rows { get; set; } = new();
        public List<(string Label, int Count)> Summary { get; set; } = new();
        public List<Property> Properties { get; set; } = new();
        public List<Zone> Zones { get; set; } = new();
        public List<Region> Regions { get; set; } = new();
        public List<string> Guards { get; set; } = new();
        public List<string> KindOptions { get; set; } = new();
        public List<SavedReport> SavedReports { get; set; } = new();
        public string? SavedName { get; set; }
        public const int MaxRows = 5000;
        public bool Truncated { get; set; }

        private string Me => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "Unknown";
        private int? Org => _db.TenantOrganizationId;

        private IQueryable<SavedReport> ScopedSaved() =>
            _db.SavedReports.Where(r => Org == null || r.OrganizationId == Org);

        public async Task<IActionResult> OnGetAsync()
        {
            if (Saved is int sid)
            {
                var s = await ScopedSaved().FirstOrDefaultAsync(r => r.Id == sid);
                if (s == null) { IsSuccess = false; StatusMessage = "Saved report not found."; return RedirectToPage(); }
                ApplySaved(s);
                Run = true;
            }
            if (!Defs.ContainsKey(Type ?? "")) Type = "incidents";
            // First open (no from/to in query): default to today EAT and run so data shows immediately.
            // Explicit dates, including a saved report's dates, win; only both-null triggers the default.
            if (ApplyDefaultDates()) Run = true;
            await LoadLookupsAsync();
            ShownCols = PickCols();
            if (Run || Print) await BuildAsync();
            return Page();
        }

        public async Task<IActionResult> OnGetCsvAsync()
        {
            if (Saved is int sid)
            {
                var s = await ScopedSaved().FirstOrDefaultAsync(r => r.Id == sid);
                if (s != null) ApplySaved(s);
            }
            if (!Defs.ContainsKey(Type ?? "")) Type = "incidents";
            ApplyDefaultDates();
            ShownCols = PickCols();
            await BuildAsync();
            var sb = new StringBuilder();
            sb.AppendLine(string.Join(",", ShownCols.Select(c => Csv(c.Label))));
            foreach (var r in Rows)
                sb.AppendLine(string.Join(",", ShownCols.Select(c => Csv(r.GetValueOrDefault(c.Key, "")))));
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
            _db.AuditLogs.Add(new AuditLog { Actor = Me, Category = "Reports", Action = "Export report CSV", Detail = $"{Def.Title}: {Rows.Count} row(s)", Status = "Success", Timestamp = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            return File(bytes, "text/csv", $"{Type}-report-{KenyaTime.Now():yyyyMMdd-HHmm}.csv");
        }

        /// <summary>NAN7: same rows, columns and filters as the CSV, as a PDF.</summary>
        public async Task<IActionResult> OnGetPdfAsync()
        {
            var csv = await OnGetCsvAsync();
            return ReportPdf.FromCsvResult(csv, await ReportPdf.OrgNameAsync(_db, User), Def.Title + " report", ReportPdf.Range(From, To));
        }

        public async Task<IActionResult> OnPostSaveAsync()
        {
            if (!Defs.ContainsKey(Type ?? "")) Type = "incidents";
            var name = (SaveName ?? "").Trim();
            if (name.Length == 0 || name.Length > 120) { IsSuccess = false; StatusMessage = "Enter a report name (1-120 characters)."; return RedirectToPage(RouteValues()); }
            if (Org is not int org || org <= 0) { IsSuccess = false; StatusMessage = "Your account has no organization; cannot save."; return RedirectToPage(RouteValues()); }
            var cols = PickCols().Select(c => c.Key);
            var filters = JsonSerializer.Serialize(new Filters { From = From, To = To, PropertyId = PropertyId, ZoneId = ZoneId, RegionId = RegionId, Guard = Guard, Status = Status, Kind = Kind });
            var existing = await ScopedSaved().FirstOrDefaultAsync(r => r.Name == name);
            if (existing == null) { existing = new SavedReport { OrganizationId = org, Name = name, CreatedBy = Me, CreatedAt = DateTime.UtcNow }; _db.SavedReports.Add(existing); }
            existing.ReportType = Type!; existing.FiltersJson = filters; existing.Columns = string.Join(",", cols);
            _db.AuditLogs.Add(new AuditLog { Actor = Me, Category = "Reports", Action = "Save report", Detail = $"{name} ({Def.Title})", Status = "Success", Timestamp = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            IsSuccess = true; StatusMessage = $"Saved report \"{name}\".";
            return RedirectToPage(new { saved = existing.Id });
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            var s = await ScopedSaved().FirstOrDefaultAsync(r => r.Id == id);
            if (s == null) { IsSuccess = false; StatusMessage = "Saved report not found."; return RedirectToPage(); }
            _db.SavedReports.Remove(s);
            _db.AuditLogs.Add(new AuditLog { Actor = Me, Category = "Reports", Action = "Delete saved report", Detail = s.Name, Status = "Warning", Timestamp = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            IsSuccess = true; StatusMessage = $"Deleted \"{s.Name}\".";
            return RedirectToPage();
        }

        public object RouteValues() => new { type = Type, from = From?.ToString("yyyy-MM-dd"), to = To?.ToString("yyyy-MM-dd"), propertyId = PropertyId, zoneId = ZoneId, regionId = RegionId, guard = Guard, status = Status, kind = Kind, run = true };

        /// <summary>Query string for the current setup (used by CSV / print links).</summary>
        public string QueryString(string? extra = null)
        {
            var p = new List<string> { "type=" + Uri.EscapeDataString(Type) };
            void Add(string k, string? v) { if (!string.IsNullOrEmpty(v)) p.Add(k + "=" + Uri.EscapeDataString(v)); }
            Add("from", From?.ToString("yyyy-MM-dd")); Add("to", To?.ToString("yyyy-MM-dd"));
            Add("propertyId", PropertyId?.ToString()); Add("zoneId", ZoneId?.ToString()); Add("regionId", RegionId?.ToString());
            Add("guard", Guard); Add("status", Status); Add("kind", Kind);
            foreach (var c in ShownCols) Add("cols", c.Key);
            p.Add("run=true");
            if (extra != null) p.Add(extra);
            return string.Join("&", p);
        }

        /// <summary>When neither from nor to was supplied, use today (EAT). Returns true if defaults were applied.</summary>
        private bool ApplyDefaultDates()
        {
            if (From.HasValue || To.HasValue) return false;
            var today = KenyaTime.Today();
            From = today;
            To = today;
            return true;
        }

        private void ApplySaved(SavedReport s)
        {
            SavedName = s.Name;
            Type = Defs.ContainsKey(s.ReportType) ? s.ReportType : "incidents";
            Filters f;
            try { f = JsonSerializer.Deserialize<Filters>(s.FiltersJson) ?? new Filters(); } catch { f = new Filters(); }
            From = f.From; To = f.To; PropertyId = f.PropertyId; ZoneId = f.ZoneId; RegionId = f.RegionId; Guard = f.Guard; Status = f.Status; Kind = f.Kind;
            Cols = s.Columns.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        }

        private List<Col> PickCols()
        {
            var picked = Def.Cols.Where(c => Cols.Contains(c.Key)).ToList();
            return picked.Count > 0 ? picked : Def.Cols.Where(c => c.Default).ToList();
        }

        private Dictionary<string, string>? _workIdMap;
        /// <summary>Guard Work ID for a check-in's GuardId (username or email), scoped to the report's org.</summary>
        private string WorkIdOf(string? guardId)
        {
            if (_workIdMap == null)
            {
                _workIdMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var u in _db.Users.Where(u => u.Role == "Guard" && u.WorkId != null && (Org == null || u.OrganizationId == Org)).Select(u => new { u.Username, u.Email, u.WorkId }).ToList())
                {
                    if (!string.IsNullOrEmpty(u.Username)) _workIdMap[u.Username] = u.WorkId!;
                    if (!string.IsNullOrEmpty(u.Email)) _workIdMap[u.Email] = u.WorkId!;
                }
            }
            return guardId != null && _workIdMap.TryGetValue(guardId, out var w) ? w : "";
        }

        private async Task LoadLookupsAsync()
        {
            Properties = await _db.Properties.Include(s => s.Zone).OrderBy(s => s.Name).ToListAsync();
            Zones = await _db.Zones.OrderBy(z => z.Name).ToListAsync();
            Regions = await _db.Regions.Where(r => r.IsActive).OrderBy(r => r.Name).ToListAsync();
            var guards = await _db.Users.Where(u => u.Role == "Guard" && (Org == null || u.OrganizationId == Org)).ToListAsync();
            Guards = guards.Select(GuardIdentity.CanonicalId).Distinct().OrderBy(g => g).ToList();
            SavedReports = await ScopedSaved().OrderBy(r => r.Name).ToListAsync();
            KindOptions = Def.Kinds.ToList();
            if (Type == "incidents")
                KindOptions = await _db.DigitalOB.Where(o => o.EntryType == "Incident").Select(o => o.IncidentType).Distinct().OrderBy(x => x).ToListAsync();
        }

        // ---- building ----
        private static string T(DateTime? utc) => utc.HasValue ? utc.Value.AddHours(3).ToString("yyyy-MM-dd HH:mm") : "";
        private static string W(DateTime? eat) => eat.HasValue ? eat.Value.ToString("yyyy-MM-dd HH:mm") : "";
        private static string YN(bool? b) => b == null ? "" : b.Value ? "Yes" : "No";
        private DateTime? FromUtc => From?.Date.AddHours(-3);
        private DateTime? ToUtc => To?.Date.AddDays(1).AddHours(-3);
        private DateTime? FromEat => From?.Date;
        private DateTime? ToEat => To?.Date.AddDays(1);

        private async Task<HashSet<int>?> ZonePropertiesAsync()
        {
            if (ZoneId is int z)
                return (await _db.Properties.Where(s => s.ZoneId == z).Select(s => s.Id).ToListAsync()).ToHashSet();
            if (RegionId is int rid)
            {
                if (rid == 0)
                    return (await _db.Properties.Where(s => s.ZoneId == null || s.Zone == null || s.Zone.RegionId == null).Select(s => s.Id).ToListAsync()).ToHashSet();
                return (await _db.Properties.Where(s => s.Zone != null && s.Zone.RegionId == rid).Select(s => s.Id).ToListAsync()).ToHashSet();
            }
            return null;
        }

        private async Task<Dictionary<int, (string Property, string Zone)>> PropertyNamesAsync() =>
            (await _db.Properties.Include(s => s.Zone)!.ThenInclude(z => z!.Region).ToListAsync()).ToDictionary(s => s.Id, s => (s.Name, s.Zone == null ? "" : (string.IsNullOrEmpty(s.Zone.Region?.Name) ? s.Zone.Name : s.Zone.Region!.Name + " › " + s.Zone.Name)));

        private async Task BuildAsync()
        {
            var zoneProperties = await ZonePropertiesAsync();
            var names = await PropertyNamesAsync();
            string SN(int? id) => id is int i && names.TryGetValue(i, out var n) ? n.Property : "";
            string ZN(int? id) => id is int i && names.TryGetValue(i, out var n) ? n.Zone : "";
            var org = Org;
            var rows = new List<Dictionary<string, string>>();

            switch (Type)
            {
                case "incidents":
                case "ob":
                {
                    var q = _db.DigitalOB.AsQueryable();
                    if (Type == "incidents") q = q.Where(o => o.EntryType == "Incident");
                    if (FromUtc is DateTime f) q = q.Where(o => o.Timestamp >= f);
                    if (ToUtc is DateTime t) q = q.Where(o => o.Timestamp < t);
                    if (PropertyId is int s) q = q.Where(o => o.PropertyId == s);
                    if (zoneProperties != null) q = q.Where(o => zoneProperties.Contains(o.PropertyId));
                    if (!string.IsNullOrEmpty(Guard)) q = q.Where(o => o.GuardId == Guard);
                    if (!string.IsNullOrEmpty(Status)) q = q.Where(o => o.Status == Status);
                    if (!string.IsNullOrEmpty(Kind)) q = Type == "incidents" ? q.Where(o => o.IncidentType == Kind) : q.Where(o => o.EntryType == Kind);
                    var list = await q.OrderByDescending(o => o.Timestamp).Take(MaxRows + 1).ToListAsync();
                    foreach (var o in list)
                        rows.Add(new()
                        {
                            ["id"] = o.Id.ToString(), ["date"] = T(o.Timestamp), ["property"] = SN(o.PropertyId), ["zone"] = ZN(o.PropertyId), ["guard"] = o.GuardId,
                            ["category"] = o.IncidentType, ["entryType"] = o.EntryType, ["priority"] = o.Priority, ["status"] = o.Status, ["shift"] = o.Shift,
                            ["description"] = o.Description, ["supervisor"] = o.AssignedSupervisor ?? "", ["admin"] = o.AssignedAdmin ?? "", ["guardStatus"] = o.GuardStatus ?? "",
                            ["escalated"] = T(o.EscalatedToAdminAt), ["resolvedAt"] = T(o.ResolvedAt), ["resolvedBy"] = o.ResolvedBy ?? "", ["resolution"] = o.ResolutionNotes ?? "",
                            ["verification"] = o.VerificationStatus ?? "", ["reopens"] = o.ReopenCount.ToString(), ["_status"] = o.Status, ["_kind"] = Type == "incidents" ? o.Priority : o.EntryType
                        });
                    break;
                }
                case "attendance":
                {
                    var q = _db.Attendance.Where(a => org == null || (a.Property != null && a.Property.OrganizationId == org));
                    if (FromUtc is DateTime f) q = q.Where(a => a.Timestamp >= f);
                    if (ToUtc is DateTime t) q = q.Where(a => a.Timestamp < t);
                    if (PropertyId is int s) q = q.Where(a => a.PropertyId == s);
                    if (zoneProperties != null) q = q.Where(a => a.PropertyId != null && zoneProperties.Contains(a.PropertyId.Value));
                    if (!string.IsNullOrEmpty(Guard)) q = q.Where(a => a.GuardId == Guard);
                    if (!string.IsNullOrEmpty(Kind)) q = q.Where(a => a.Shift == Kind);
                    q = Status switch
                    {
                        "On shift" => q.Where(a => a.CheckOutTimestamp == null),
                        "Checked out" => q.Where(a => a.CheckOutTimestamp != null),
                        "Closed by admin" => q.Where(a => a.CheckOutByAdmin),
                        "Outside geofence" => q.Where(a => !a.IsWithinGeofence || a.CheckOutWithinGeofence == false),
                        _ => q
                    };
                    var list = await q.OrderByDescending(a => a.Timestamp).Take(MaxRows + 1).ToListAsync();
                    foreach (var a in list)
                    {
                        var xc = OnDuty.ReportCells(a); // NAN-43
                        rows.Add(new()
                        {
                            ["id"] = a.Id.ToString(), ["guard"] = a.GuardId, ["workId"] = WorkIdOf(a.GuardId), ["property"] = SN(a.PropertyId), ["zone"] = ZN(a.PropertyId), ["shift"] = a.Shift,
                            ["checkIn"] = T(a.Timestamp), ["checkOut"] = T(a.CheckOutTimestamp),
                            ["hours"] = a.WorkedDuration is TimeSpan d ? d.TotalHours.ToString("0.00", CultureInfo.InvariantCulture) : "",
                            ["normalHrs"] = xc.Normal, ["extraHrs"] = xc.Extra, ["extReason"] = xc.Reason, ["approvedBy"] = xc.ApprovedBy,
                            ["inGeo"] = YN(a.IsWithinGeofence), ["outGeo"] = YN(a.CheckOutWithinGeofence), ["byAdmin"] = YN(a.CheckOutByAdmin),
                            ["closedBy"] = a.CheckOutClosedBy ?? "", ["note"] = a.CheckOutNote ?? "",
                            ["_status"] = a.CheckOutTimestamp == null ? "On shift" : "Checked out", ["_kind"] = a.Shift
                        });
                    }
                    break;
                }
                case "visitors":
                {
                    var q = _db.Visitors.AsQueryable();
                    if (FromEat is DateTime f) q = q.Where(v => v.TimeIn >= f);
                    if (ToEat is DateTime t) q = q.Where(v => v.TimeIn < t);
                    if (PropertyId is int s) q = q.Where(v => v.PropertyId == s);
                    if (zoneProperties != null) q = q.Where(v => zoneProperties.Contains(v.PropertyId));
                    if (!string.IsNullOrEmpty(Guard)) q = q.Where(v => v.GuardId == Guard);
                    if (Status == "On site") q = q.Where(v => v.TimeOut == null);
                    if (Status == "Signed out") q = q.Where(v => v.TimeOut != null);
                    var list = await q.OrderByDescending(v => v.TimeIn).Take(MaxRows + 1).ToListAsync();
                    foreach (var v in list)
                        rows.Add(new()
                        {
                            ["id"] = v.Id.ToString(), ["name"] = v.VisitorName, ["idNo"] = IdMasking.Mask(v.IdNumber), ["phone"] = v.Phone ?? "", ["company"] = v.Company ?? "",
                            ["purpose"] = v.Purpose, ["host"] = v.HostName ?? "", ["hostPos"] = v.HostPosition ?? "", ["property"] = SN(v.PropertyId), ["zone"] = ZN(v.PropertyId),
                            ["guard"] = v.GuardId, ["timeIn"] = W(v.TimeIn), ["timeOut"] = W(v.TimeOut), ["vehicle"] = v.VehicleReg ?? "",
                            ["signedOutBy"] = v.SignedOutBy ?? "", ["notes"] = v.Notes ?? "", ["_status"] = v.TimeOut == null ? "On site" : "Signed out"
                        });
                    break;
                }
                case "exits":
                {
                    var q = _db.EmergencyExitRequests.AsQueryable();
                    if (FromUtc is DateTime f) q = q.Where(r => r.RequestedAt >= f);
                    if (ToUtc is DateTime t) q = q.Where(r => r.RequestedAt < t);
                    if (PropertyId is int s) q = q.Where(r => r.PropertyId == s);
                    if (zoneProperties != null) q = q.Where(r => r.PropertyId != null && zoneProperties.Contains(r.PropertyId.Value));
                    if (!string.IsNullOrEmpty(Guard)) q = q.Where(r => r.GuardId == Guard);
                    if (!string.IsNullOrEmpty(Status)) q = q.Where(r => r.Status == Status);
                    if (!string.IsNullOrEmpty(Kind)) q = q.Where(r => r.Type == Kind);
                    var list = await q.OrderByDescending(r => r.RequestedAt).Take(MaxRows + 1).ToListAsync();
                    foreach (var r in list)
                        rows.Add(new()
                        {
                            ["id"] = r.Id.ToString(), ["date"] = T(r.RequestedAt), ["guard"] = r.GuardId, ["property"] = SN(r.PropertyId), ["zone"] = ZN(r.PropertyId),
                            ["type"] = r.Type, ["medical"] = YN(r.NeedsMedicalHelp), ["status"] = r.Status, ["description"] = r.Description,
                            ["reviewedBy"] = r.ReviewedBy ?? "", ["reviewedAt"] = T(r.ReviewedAt), ["note"] = r.ReviewerNote ?? "", ["relief"] = r.ReliefGuardId ?? "",
                            ["cover"] = r.CoverStatus ?? "", ["timeToCover"] = r.TimeToCover is TimeSpan c ? $"{(int)c.TotalHours}h {c.Minutes}m" : "",
                            ["checkedOut"] = T(r.CheckedOutAt), ["_status"] = r.Status, ["_kind"] = r.Type
                        });
                    break;
                }
                case "requests":
                {
                    if (Kind == "Complaint") Kind = "Client complaint"; // saved setups from before the guard/client split
                    bool guardOnly = !string.IsNullOrEmpty(Guard); // guard filter only applies to guard-raised complaints
                    bool Want(string k) => (string.IsNullOrEmpty(Kind) || Kind == k) && (!guardOnly || k == "Guard complaint");
                    if (Want("Guard complaint"))
                    {
                        var q = _db.DigitalOB.Where(o => o.EntryType == "Complaint");
                        if (FromUtc is DateTime f) q = q.Where(o => o.Timestamp >= f);
                        if (ToUtc is DateTime t) q = q.Where(o => o.Timestamp < t);
                        if (PropertyId is int s) q = q.Where(o => o.PropertyId == s);
                        if (zoneProperties != null) q = q.Where(o => zoneProperties.Contains(o.PropertyId));
                        if (guardOnly) q = q.Where(o => o.GuardId == Guard);
                        if (!string.IsNullOrEmpty(Status)) q = q.Where(o => o.Status == Status);
                        foreach (var o in await q.Take(MaxRows + 1).ToListAsync())
                            rows.Add(new() { ["kind"] = "Guard complaint", ["id"] = o.Id.ToString(), ["date"] = T(o.Timestamp), ["_sort"] = o.Timestamp.ToString("o"), ["client"] = o.GuardId, ["property"] = SN(o.PropertyId), ["zone"] = ZN(o.PropertyId), ["subject"] = o.IncidentType + " (" + o.Priority + ")", ["detail"] = o.Description, ["status"] = o.Status, ["reviewedBy"] = o.ResolvedBy ?? "", ["reviewedAt"] = T(o.ResolvedAt), ["reviewNote"] = o.ResolutionNotes ?? "", ["_status"] = o.Status, ["_kind"] = "Guard complaint" });
                    }
                    if (Want("Client complaint"))
                    {
                        var q = _db.ClientComplaints.Where(c => org == null || (c.Property != null && c.Property.OrganizationId == org));
                        if (FromUtc is DateTime f) q = q.Where(c => c.CreatedAt >= f);
                        if (ToUtc is DateTime t) q = q.Where(c => c.CreatedAt < t);
                        if (PropertyId is int s) q = q.Where(c => c.PropertyId == s);
                        if (zoneProperties != null) q = q.Where(c => c.PropertyId != null && zoneProperties.Contains(c.PropertyId.Value));
                        if (!string.IsNullOrEmpty(Status)) q = q.Where(c => c.Status == Status);
                        foreach (var c in await q.Take(MaxRows + 1).ToListAsync())
                            rows.Add(new() { ["kind"] = "Client complaint", ["id"] = c.Id.ToString(), ["date"] = T(c.CreatedAt), ["_sort"] = c.CreatedAt.ToString("o"), ["client"] = c.ClientUserId, ["property"] = SN(c.PropertyId), ["zone"] = ZN(c.PropertyId), ["subject"] = c.Subject, ["detail"] = c.Description, ["status"] = c.Status, ["_status"] = c.Status, ["_kind"] = "Client complaint" });
                    }
                    if (Want("Property change"))
                    {
                        var q = _db.PropertyChangeRequests.Where(r => org == null || r.OrganizationId == org);
                        if (FromUtc is DateTime f) q = q.Where(r => r.CreatedAt >= f);
                        if (ToUtc is DateTime t) q = q.Where(r => r.CreatedAt < t);
                        if (PropertyId is int s) q = q.Where(r => r.FromPropertyId == s || r.ToPropertyId == s);
                        if (zoneProperties != null) q = q.Where(r => (r.FromPropertyId != null && zoneProperties.Contains(r.FromPropertyId.Value)) || (r.ToPropertyId != null && zoneProperties.Contains(r.ToPropertyId.Value)));
                        if (!string.IsNullOrEmpty(Status)) q = q.Where(r => r.Status == Status);
                        foreach (var r in await q.Take(MaxRows + 1).ToListAsync())
                            rows.Add(new() { ["kind"] = "Property change", ["id"] = r.Id.ToString(), ["date"] = T(r.CreatedAt), ["_sort"] = r.CreatedAt.ToString("o"), ["client"] = r.ClientUserId, ["property"] = SN(r.FromPropertyId) + (r.ToPropertyId != null ? " -> " + SN(r.ToPropertyId) : ""), ["zone"] = ZN(r.FromPropertyId), ["subject"] = "Property change", ["detail"] = r.Reason, ["status"] = r.Status, ["reviewedBy"] = r.ReviewedBy ?? "", ["reviewedAt"] = T(r.ReviewedAt), ["reviewNote"] = r.ReviewNote ?? "", ["_status"] = r.Status, ["_kind"] = "Property change" });
                    }
                    if (Want("Guard requirement"))
                    {
                        var q = _db.GuardRequirementRequests.AsQueryable();
                        if (FromUtc is DateTime f) q = q.Where(r => r.CreatedAt >= f);
                        if (ToUtc is DateTime t) q = q.Where(r => r.CreatedAt < t);
                        if (PropertyId is int s) q = q.Where(r => r.PropertyId == s);
                        if (zoneProperties != null) q = q.Where(r => r.PropertyId != null && zoneProperties.Contains(r.PropertyId.Value));
                        if (!string.IsNullOrEmpty(Status)) q = q.Where(r => r.Status == Status);
                        foreach (var r in await q.Take(MaxRows + 1).ToListAsync())
                            rows.Add(new() { ["kind"] = "Guard requirement", ["id"] = r.Id.ToString(), ["date"] = T(r.CreatedAt), ["_sort"] = r.CreatedAt.ToString("o"), ["client"] = r.ClientUserId, ["property"] = SN(r.PropertyId), ["zone"] = ZN(r.PropertyId), ["subject"] = $"{r.DayGuards} day / {r.NightGuards} night guard(s)" + (r.PreviousDayGuards != null ? $" (was {r.PreviousDayGuards}/{r.PreviousNightGuards})" : "") + $" [{r.Source}]", ["detail"] = r.Reason ?? "", ["status"] = r.Status, ["reviewedBy"] = r.ReviewedBy ?? "", ["reviewedAt"] = T(r.ReviewedAt), ["reviewNote"] = r.ReviewNote ?? "", ["_status"] = r.Status, ["_kind"] = "Guard requirement" });
                    }
                    rows = rows.OrderByDescending(r => r["_sort"]).ToList();
                    break;
                }
            }

            Truncated = rows.Count > MaxRows;
            Rows = rows.Take(MaxRows).ToList();
            Summary = new() { ("Total", Rows.Count) };
            foreach (var g in Rows.Where(r => r.ContainsKey("_status")).GroupBy(r => r["_status"]).OrderByDescending(g => g.Count()))
                Summary.Add((g.Key, g.Count()));
            if (Type == "incidents")
                foreach (var g in Rows.GroupBy(r => r["_kind"]).OrderByDescending(g => g.Count())) Summary.Add(("Priority: " + g.Key, g.Count()));
            else if (Rows.Any(r => r.ContainsKey("_kind")))
                foreach (var g in Rows.Where(r => r.ContainsKey("_kind")).GroupBy(r => r["_kind"]).OrderByDescending(g => g.Count())) Summary.Add((g.Key, g.Count()));
            if (Type == "attendance")
            {
                var hrs = Rows.Sum(r => double.TryParse(r["hours"], NumberStyles.Any, CultureInfo.InvariantCulture, out var h) ? h : 0);
                Summary.Add(("Outside geofence (in)", Rows.Count(r => r["inGeo"] == "No")));
                Summary.Add(($"Hours worked: {hrs:0.0}", -1));
                // NAN-43: normal vs extra hours, and extra time nobody approved.
                double Sum(string k) => Rows.Sum(r => double.TryParse(r.GetValueOrDefault(k), NumberStyles.Any, CultureInfo.InvariantCulture, out var h) ? h : 0);
                Summary.Add(($"Normal hours: {Sum("normalHrs"):0.0}", -1));
                Summary.Add(($"Extra hours: {Sum("extraHrs"):0.0}", -1));
                Summary.Add(("Extra time not approved", Rows.Count(r => r.GetValueOrDefault("approvedBy") == "Not approved")));
            }
        }

        private static string Csv(string? v)
        {
            v ??= "";
            if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v; // spreadsheet formula injection guard
            return v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        }
    }
}
