using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Pages.Admin;
using Security_firm_project.Controllers;

namespace Security_firm_project.Services
{
    /// <summary>Runs the existing admin report definitions for the Operations portal (default dates = today).</summary>
    public static class OpsReportRunner
    {
        public const int MaxRows = 5000;

        public sealed class Result
        {
            public string Type { get; set; } = "incidents";
            public ReportsModel.ReportDef Def { get; set; } = ReportsModel.Defs["incidents"];
            public DateTime? From { get; set; }
            public DateTime? To { get; set; }
            public int? SiteId { get; set; }
            public int? ZoneId { get; set; }
            public int? RegionId { get; set; }
            public string? Guard { get; set; }
            public string? Status { get; set; }
            public string? Kind { get; set; }
            public int? PropertyId { get; set; }
            public int Days { get; set; } = 7;
            public List<ReportsModel.Col> ShownCols { get; set; } = new();
            public List<Dictionary<string, string>> Rows { get; set; } = new();
            public List<(string Label, int Count)> Summary { get; set; } = new();
            public List<Site> Sites { get; set; } = new();
            public List<Zone> Zones { get; set; } = new();
            public List<Region> Regions { get; set; } = new();
            public List<Property> Properties { get; set; } = new();
            public bool Truncated { get; set; }
            /// <summary>Label for the free-text person filter (Guard / Supervisor).</summary>
            public string GuardLabel { get; set; } = "Guard";
            /// <summary>Kind dropdown options (static from the definition, or dynamic e.g. patrol route names).</summary>
            public List<string> KindOptions { get; set; } = new();
            /// <summary>True when the report ignores the date range (e.g. sites not inspected in N days).</summary>
            public bool UsesDays { get; set; }
            /// <summary>Analytics breakdowns shown as small bar charts above the table.</summary>
            public List<Breakdown> Breakdowns { get; set; } = new();
            public List<string> Notes { get; set; } = new();
        }

        public sealed class Breakdown
        {
            public string Title { get; set; } = "";
            public List<(string Label, int Count)> Items { get; set; } = new();
        }

        /// <summary>Saved Ops preset filters (stored as JSON in SavedReport.FiltersJson; no schema change).</summary>
        public sealed class OpsFilters
        {
            public DateTime? From { get; set; }
            public DateTime? To { get; set; }
            public int? SiteId { get; set; }
            public int? ZoneId { get; set; }
            public int? RegionId { get; set; }
            public int? PropertyId { get; set; }
            public string? Guard { get; set; }
            public string? Status { get; set; }
            public string? Kind { get; set; }
            public int? Days { get; set; }
        }

        /// <summary>SavedReport.ReportType prefix marking a preset as an Ops preset (keeps staff presets separate).</summary>
        public const string PresetPrefix = "ops:";
        public const int MaxCoverageDays = 62;

        private static ReportsModel.Col C(string k, string l, bool d = true) => new(k, l, d);

        /// <summary>
        /// Ops report definitions: copies of the staff definitions (staff list untouched) with a Property column
        /// added after Zone, plus Ops-only report types.
        /// </summary>
        public static readonly Dictionary<string, ReportsModel.ReportDef> Defs = BuildDefs();

        private static Dictionary<string, ReportsModel.ReportDef> BuildDefs()
        {
            var d = new Dictionary<string, ReportsModel.ReportDef>();
            foreach (var (key, s) in ReportsModel.Defs)
            {
                var cols = new List<ReportsModel.Col>();
                foreach (var c in s.Cols)
                {
                    cols.Add(c);
                    if (c.Key == "zone") cols.Add(C("property", "Property"));
                }
                var statuses = s.Statuses;
                if (key == "requests" && !statuses.Contains("In progress"))
                    statuses = statuses.Take(1).Append("In progress").Concat(statuses.Skip(1)).ToArray();
                d[key] = new ReportsModel.ReportDef
                {
                    Key = s.Key, Title = s.Title, DateLabel = s.DateLabel, KindLabel = s.KindLabel,
                    HasGuard = s.HasGuard, HasSite = s.HasSite, HasZone = s.HasZone,
                    Statuses = statuses, Kinds = s.Kinds, Cols = cols
                };
            }
            d["patrols"] = new ReportsModel.ReportDef
            {
                Key = "patrols", Title = "Patrol rounds", DateLabel = "Scheduled", KindLabel = "Route",
                Statuses = PatrolService.AllStatuses,
                Cols = new() { C("id","#",false), C("scheduled","Scheduled (EAT)"), C("site","Site"), C("property","Property"), C("zone","Zone"), C("region","Region",false), C("route","Route"), C("guard","Guard"), C("shift","Shift"), C("status","Status"), C("started","Started (EAT)"), C("due","Due (EAT)",false), C("finished","Finished (EAT)"), C("late","Late"), C("points","Checkpoints"), C("done","Scanned"), C("scans","Scan records",false), C("pct","Scanned %"), C("missed","Missed checkpoints",false), C("notes","Notes",false) }
            };
            d["coverage"] = new ReportsModel.ReportDef
            {
                Key = "coverage", Title = "Coverage / roster", DateLabel = "Day", HasGuard = false,
                Statuses = new[] { "Covered", "Short on check-in", "Under-assigned", "Unstaffed", "No requirement" },
                Cols = new() { C("date","Date"), C("site","Site"), C("property","Property"), C("zone","Zone"), C("region","Region",false), C("dayReq","Day required"), C("dayAsg","Day assigned"), C("dayIn","Day checked in"), C("nightReq","Night required"), C("nightAsg","Night assigned"), C("nightIn","Night checked in"), C("gap","Check-in gap"), C("status","Status") }
            };
            d["inspections"] = new ReportsModel.ReportDef
            {
                Key = "inspections", Title = "Site inspections", DateLabel = "Visit",
                Statuses = new[] { "Satisfactory", "Unsatisfactory" },
                Cols = new() { C("id","#",false), C("date","Visit (EAT)"), C("supervisor","Supervisor"), C("site","Site"), C("property","Property"), C("zone","Zone"), C("region","Region",false), C("guards","Guards on duty"), C("satisfactory","Satisfactory"), C("remarks","Remarks") }
            };
            d["notinspected"] = new ReportsModel.ReportDef
            {
                Key = "notinspected", Title = "Sites not inspected (N days)", DateLabel = "Last visit", HasGuard = false,
                Statuses = new[] { "Never inspected", "Overdue" },
                Cols = new() { C("site","Site"), C("property","Property"), C("zone","Zone"), C("region","Region"), C("supervisor","Site supervisor"), C("lastVisit","Last inspection (EAT)"), C("daysSince","Days since"), C("status","Status") }
            };
            d["clientcomplaints"] = new ReportsModel.ReportDef
            {
                Key = "clientcomplaints", Title = "Client complaints (status & history)", HasGuard = false,
                Statuses = OpsComplaintsController.ClientStatuses,
                Cols = new() { C("id","#"), C("date","Submitted (EAT)"), C("client","Client"), C("site","Site"), C("property","Property"), C("zone","Zone"), C("region","Region",false), C("subject","Subject"), C("detail","Details",false), C("status","Status"), C("lastChange","Last update (EAT)"), C("lastBy","Updated by"), C("historyCount","History entries"), C("history","Resolution history") }
            };
            return d;
        }

        public static async Task<Result> RunAsync(
            Security_firm_projectContext db,
            string? type,
            DateTime? from,
            DateTime? to,
            int? siteId,
            int? zoneId,
            int? regionId,
            string? guard,
            string? status,
            string? kind,
            int? propertyId = null,
            int? days = null)
        {
            if (string.IsNullOrWhiteSpace(type) || !Defs.ContainsKey(type))
                type = "incidents";
            if (!from.HasValue && !to.HasValue)
            {
                var today = KenyaTime.Today();
                from = today;
                to = today;
            }

            var org = db.TenantOrganizationId;
            var r = new Result
            {
                Type = type!,
                Def = Defs[type!],
                From = from,
                To = to,
                SiteId = siteId,
                ZoneId = zoneId,
                RegionId = regionId,
                Guard = string.IsNullOrWhiteSpace(guard) ? null : guard.Trim(),
                Status = string.IsNullOrWhiteSpace(status) ? null : status.Trim(),
                Kind = string.IsNullOrWhiteSpace(kind) ? null : kind.Trim(),
                PropertyId = propertyId,
                Days = days is int dd && dd >= 1 && dd <= 365 ? dd : 7
            };
            r.KindOptions = r.Def.Kinds.ToList();
            r.GuardLabel = r.Type == "inspections" ? "Supervisor" : "Guard";
            r.UsesDays = r.Type == "notinspected";
            r.ShownCols = r.Def.Cols.Where(c => c.Default).ToList();

            r.Regions = await db.Regions.AsNoTracking().Where(x => org == null || x.OrganizationId == org).OrderBy(x => x.Name).ToListAsync();
            r.Zones = await db.Zones.AsNoTracking().Where(x => org == null || x.OrganizationId == org).OrderBy(x => x.Name).ToListAsync();
            r.Sites = await db.Site.AsNoTracking().Include(s => s.Zone).Include(s => s.Property).Where(s => org == null || s.OrganizationId == org).OrderBy(s => s.Name).ToListAsync();
            r.Properties = await db.Properties.AsNoTracking().Where(p => org == null || p.OrganizationId == org).OrderBy(p => p.Name).ToListAsync();

            HashSet<int>? zoneSites = null;
            if (regionId is int rid)
            {
                var zids = r.Zones.Where(z => z.RegionId == rid).Select(z => z.Id).ToHashSet();
                zoneSites = r.Sites.Where(s => s.ZoneId != null && zids.Contains(s.ZoneId.Value)).Select(s => s.Id).ToHashSet();
            }
            if (zoneId is int zid)
            {
                var ids = r.Sites.Where(s => s.ZoneId == zid).Select(s => s.Id).ToHashSet();
                zoneSites = zoneSites == null ? ids : zoneSites.Intersect(ids).ToHashSet();
            }
            if (propertyId is int pid)
            {
                var ids = r.Sites.Where(s => s.PropertyId == pid).Select(s => s.Id).ToHashSet();
                zoneSites = zoneSites == null ? ids : zoneSites.Intersect(ids).ToHashSet();
            }
            // Sites in scope for the Ops-only report types (site + region/zone/property filters).
            var scopeSites = r.Sites.Where(s => (siteId == null || s.Id == siteId) && (zoneSites == null || zoneSites.Contains(s.Id))).ToList();
            var scopeIds = scopeSites.Select(s => s.Id).ToHashSet();

            var siteNames = r.Sites.ToDictionary(s => s.Id, s => (s.Name, Zone: s.Zone?.Name ?? ""));
            string SN(int? id) => id != null && siteNames.TryGetValue(id.Value, out var t) ? t.Name : "";
            string ZN(int? id) => id != null && siteNames.TryGetValue(id.Value, out var t) ? t.Zone : "";
            var siteProps = r.Sites.ToDictionary(s => s.Id, s => s.Property?.Name ?? "");
            string PN(int? id) => id != null && siteProps.TryGetValue(id.Value, out var p) ? p : "";
            var regionNames = r.Regions.ToDictionary(x => x.Id, x => x.Name);
            var siteRegion = r.Sites.ToDictionary(s => s.Id, s => s.Zone?.RegionId is int rg && regionNames.TryGetValue(rg, out var rn) ? rn : "");
            string RN(int? id) => id != null && siteRegion.TryGetValue(id.Value, out var x) ? x : "";
            static string T(DateTime? utc) => utc.HasValue ? utc.Value.AddHours(3).ToString("yyyy-MM-dd HH:mm") : "";
            static string W(DateTime? eat) => eat.HasValue ? eat.Value.ToString("yyyy-MM-dd HH:mm") : "";
            static string YN(bool? b) => b == null ? "" : b.Value ? "Yes" : "No";
            DateTime? fromUtc = from?.Date.AddHours(-3);
            DateTime? toUtc = to?.Date.AddDays(1).AddHours(-3);
            DateTime? fromEat = from?.Date;
            DateTime? toEat = to?.Date.AddDays(1);

            var work = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var u in await db.Users.Where(u => u.Role == "Guard" && u.WorkId != null && (org == null || u.OrganizationId == org))
                         .Select(u => new { u.Username, u.Email, u.WorkId }).ToListAsync())
            {
                if (!string.IsNullOrEmpty(u.Username)) work[u.Username] = u.WorkId!;
                if (!string.IsNullOrEmpty(u.Email)) work[u.Email] = u.WorkId!;
            }
            string WorkIdOf(string? gid) => !string.IsNullOrEmpty(gid) && work.TryGetValue(gid, out var w) ? w : "";

            var rows = new List<Dictionary<string, string>>();
            var extra = new List<(string Label, int Count)>();
            switch (r.Type)
            {
                case "incidents":
                {
                    var q = db.DigitalOB.AsNoTracking().Where(o => o.EntryType != "Complaint");
                    if (fromUtc is DateTime f) q = q.Where(o => o.Timestamp >= f);
                    if (toUtc is DateTime t) q = q.Where(o => o.Timestamp < t);
                    if (siteId is int s) q = q.Where(o => o.SiteId == s);
                    if (zoneSites != null) q = q.Where(o => zoneSites.Contains(o.SiteId));
                    if (!string.IsNullOrEmpty(r.Guard)) q = q.Where(o => o.GuardId == r.Guard);
                    if (!string.IsNullOrEmpty(r.Status)) q = q.Where(o => o.Status == r.Status);
                    if (!string.IsNullOrEmpty(r.Kind)) q = q.Where(o => o.IncidentType == r.Kind);
                    var list = await q.OrderByDescending(o => o.Timestamp).Take(MaxRows + 1).ToListAsync();
                    foreach (var o in list)
                        rows.Add(new()
                        {
                            ["id"] = o.Id.ToString(), ["date"] = T(o.Timestamp), ["site"] = SN(o.SiteId), ["zone"] = ZN(o.SiteId), ["property"] = PN(o.SiteId),
                            ["guard"] = o.GuardId, ["category"] = o.IncidentType, ["priority"] = o.Priority, ["status"] = o.Status,
                            ["shift"] = o.Shift ?? "", ["description"] = o.Description ?? "",
                            ["supervisor"] = o.AssignedSupervisor ?? "", ["admin"] = o.AssignedAdmin ?? "",
                            ["guardStatus"] = o.GuardStatus ?? "", ["escalated"] = T(o.EscalatedToAdminAt),
                            ["resolvedAt"] = T(o.ResolvedAt), ["resolvedBy"] = o.ResolvedBy ?? "",
                            ["resolution"] = o.ResolutionNotes ?? "", ["verification"] = o.VerificationStatus ?? "",
                            ["reopens"] = o.ReopenCount.ToString(), ["_status"] = o.Status, ["_kind"] = o.Priority
                        });
                    break;
                }
                case "attendance":
                {
                    var q = db.Attendance.AsNoTracking().AsQueryable();
                    if (fromUtc is DateTime f) q = q.Where(a => a.Timestamp >= f);
                    if (toUtc is DateTime t) q = q.Where(a => a.Timestamp < t);
                    if (siteId is int s) q = q.Where(a => a.SiteId == s);
                    if (zoneSites != null) q = q.Where(a => a.SiteId != null && zoneSites.Contains(a.SiteId.Value));
                    if (!string.IsNullOrEmpty(r.Guard)) q = q.Where(a => a.GuardId == r.Guard);
                    if (!string.IsNullOrEmpty(r.Kind)) q = q.Where(a => a.Shift == r.Kind);
                    var list = await q.OrderByDescending(a => a.Timestamp).Take(MaxRows + 1).ToListAsync();
                    foreach (var a in list)
                    {
                        var st = a.CheckOutByAdmin ? "Closed by admin" : a.CheckOutTimestamp == null ? "On shift" : "Checked out";
                        if (a.IsWithinGeofence == false && (string.IsNullOrEmpty(r.Status) || r.Status == "Outside geofence"))
                            st = string.IsNullOrEmpty(r.Status) ? st : "Outside geofence";
                        if (!string.IsNullOrEmpty(r.Status))
                        {
                            var match = r.Status switch
                            {
                                "On shift" => a.CheckOutTimestamp == null,
                                "Checked out" => a.CheckOutTimestamp != null && !a.CheckOutByAdmin,
                                "Closed by admin" => a.CheckOutByAdmin,
                                "Outside geofence" => a.IsWithinGeofence == false,
                                _ => true
                            };
                            if (!match) continue;
                        }
                        var hours = a.WorkedDuration?.TotalHours;
                        rows.Add(new()
                        {
                            ["id"] = a.Id.ToString(), ["guard"] = a.GuardId, ["workId"] = WorkIdOf(a.GuardId),
                            ["site"] = SN(a.SiteId), ["zone"] = ZN(a.SiteId), ["property"] = PN(a.SiteId), ["shift"] = a.Shift ?? "",
                            ["checkIn"] = T(a.Timestamp), ["checkOut"] = T(a.CheckOutTimestamp),
                            ["hours"] = hours == null ? "" : hours.Value.ToString("0.00", CultureInfo.InvariantCulture),
                            ["inGeo"] = YN(a.IsWithinGeofence), ["outGeo"] = YN(a.CheckOutWithinGeofence),
                            ["byAdmin"] = YN(a.CheckOutByAdmin), ["closedBy"] = a.CheckOutClosedBy ?? "",
                            ["note"] = a.CheckOutNote ?? "", ["_status"] = st, ["_kind"] = a.Shift ?? ""
                        });
                    }
                    break;
                }
                case "visitors":
                {
                    var q = db.Visitors.AsNoTracking().AsQueryable();
                    if (fromEat is DateTime f) q = q.Where(v => v.TimeIn >= f);
                    if (toEat is DateTime t) q = q.Where(v => v.TimeIn < t);
                    if (siteId is int s) q = q.Where(v => v.SiteId == s);
                    if (zoneSites != null) q = q.Where(v => zoneSites.Contains(v.SiteId));
                    if (!string.IsNullOrEmpty(r.Guard)) q = q.Where(v => v.GuardId == r.Guard);
                    if (r.Status == "On site") q = q.Where(v => v.TimeOut == null);
                    else if (r.Status == "Signed out") q = q.Where(v => v.TimeOut != null);
                    var list = await q.OrderByDescending(v => v.TimeIn).Take(MaxRows + 1).ToListAsync();
                    foreach (var v in list)
                        rows.Add(new()
                        {
                            ["id"] = v.Id.ToString(), ["name"] = v.VisitorName ?? "", ["idNo"] = v.IdNumber ?? "",
                            ["phone"] = v.Phone ?? "", ["company"] = v.Company ?? "", ["purpose"] = v.Purpose ?? "",
                            ["host"] = v.HostName ?? "", ["hostPos"] = v.HostPosition ?? "",
                            ["site"] = SN(v.SiteId), ["zone"] = ZN(v.SiteId), ["property"] = PN(v.SiteId), ["guard"] = v.GuardId ?? "",
                            ["timeIn"] = W(v.TimeIn), ["timeOut"] = W(v.TimeOut), ["vehicle"] = v.VehicleReg ?? "",
                            ["signedOutBy"] = v.SignedOutBy ?? "", ["notes"] = v.Notes ?? "",
                            ["_status"] = v.TimeOut == null ? "On site" : "Signed out"
                        });
                    break;
                }
                case "ob":
                {
                    var q = db.DigitalOB.AsNoTracking().AsQueryable();
                    if (fromUtc is DateTime f) q = q.Where(o => o.Timestamp >= f);
                    if (toUtc is DateTime t) q = q.Where(o => o.Timestamp < t);
                    if (siteId is int s) q = q.Where(o => o.SiteId == s);
                    if (zoneSites != null) q = q.Where(o => zoneSites.Contains(o.SiteId));
                    if (!string.IsNullOrEmpty(r.Guard)) q = q.Where(o => o.GuardId == r.Guard);
                    if (!string.IsNullOrEmpty(r.Status)) q = q.Where(o => o.Status == r.Status);
                    if (!string.IsNullOrEmpty(r.Kind)) q = q.Where(o => o.EntryType == r.Kind);
                    var list = await q.OrderByDescending(o => o.Timestamp).Take(MaxRows + 1).ToListAsync();
                    foreach (var o in list)
                        rows.Add(new()
                        {
                            ["id"] = o.Id.ToString(), ["date"] = T(o.Timestamp), ["site"] = SN(o.SiteId), ["zone"] = ZN(o.SiteId), ["property"] = PN(o.SiteId),
                            ["guard"] = o.GuardId, ["entryType"] = o.EntryType, ["category"] = o.IncidentType,
                            ["priority"] = o.Priority, ["status"] = o.Status, ["shift"] = o.Shift ?? "",
                            ["description"] = o.Description ?? "", ["_status"] = o.Status, ["_kind"] = o.EntryType
                        });
                    break;
                }
                case "exits":
                {
                    var q = db.EmergencyExitRequests.AsNoTracking().AsQueryable();
                    if (fromUtc is DateTime f) q = q.Where(x => x.RequestedAt >= f);
                    if (toUtc is DateTime t) q = q.Where(x => x.RequestedAt < t);
                    if (siteId is int s) q = q.Where(x => x.SiteId == s);
                    if (zoneSites != null) q = q.Where(x => x.SiteId != null && zoneSites.Contains(x.SiteId.Value));
                    if (!string.IsNullOrEmpty(r.Guard)) q = q.Where(x => x.GuardId == r.Guard);
                    if (!string.IsNullOrEmpty(r.Status)) q = q.Where(x => x.Status == r.Status);
                    if (!string.IsNullOrEmpty(r.Kind)) q = q.Where(x => x.Type == r.Kind);
                    var list = await q.OrderByDescending(x => x.RequestedAt).Take(MaxRows + 1).ToListAsync();
                    foreach (var x in list)
                        rows.Add(new()
                        {
                            ["id"] = x.Id.ToString(), ["date"] = T(x.RequestedAt), ["guard"] = x.GuardId, ["site"] = SN(x.SiteId),
                            ["zone"] = ZN(x.SiteId), ["property"] = PN(x.SiteId), ["type"] = x.Type, ["medical"] = YN(x.NeedsMedicalHelp), ["status"] = x.Status,
                            ["description"] = x.Description ?? "", ["reviewedBy"] = x.ReviewedBy ?? "", ["reviewedAt"] = T(x.ReviewedAt),
                            ["note"] = x.ReviewerNote ?? "", ["relief"] = x.ReliefGuardId ?? "", ["cover"] = x.CoverStatus ?? "",
                            ["timeToCover"] = x.TimeToCover is TimeSpan c ? $"{(int)c.TotalHours}h {c.Minutes}m" : "",
                            ["checkedOut"] = T(x.CheckedOutAt), ["_status"] = x.Status, ["_kind"] = x.Type
                        });
                    break;
                }
                case "requests":
                {
                    if (r.Kind == "Complaint") r.Kind = "Client complaint";
                    bool guardOnly = !string.IsNullOrEmpty(r.Guard);
                    bool Want(string k) => (string.IsNullOrEmpty(r.Kind) || r.Kind == k) && (!guardOnly || k == "Guard complaint");
                    if (Want("Guard complaint"))
                    {
                        var q = db.DigitalOB.AsNoTracking().Where(o => o.EntryType == "Complaint");
                        if (fromUtc is DateTime f) q = q.Where(o => o.Timestamp >= f);
                        if (toUtc is DateTime t) q = q.Where(o => o.Timestamp < t);
                        if (siteId is int s) q = q.Where(o => o.SiteId == s);
                        if (zoneSites != null) q = q.Where(o => zoneSites.Contains(o.SiteId));
                        if (guardOnly) q = q.Where(o => o.GuardId == r.Guard);
                        if (!string.IsNullOrEmpty(r.Status)) q = q.Where(o => o.Status == r.Status);
                        foreach (var o in await q.Take(MaxRows + 1).ToListAsync())
                            rows.Add(new() { ["kind"] = "Guard complaint", ["id"] = o.Id.ToString(), ["date"] = T(o.Timestamp), ["_sort"] = o.Timestamp.ToString("o"), ["client"] = o.GuardId, ["site"] = SN(o.SiteId), ["zone"] = ZN(o.SiteId), ["property"] = PN(o.SiteId), ["subject"] = o.IncidentType + " (" + o.Priority + ")", ["detail"] = o.Description, ["status"] = o.Status, ["reviewedBy"] = o.ResolvedBy ?? "", ["reviewedAt"] = T(o.ResolvedAt), ["reviewNote"] = o.ResolutionNotes ?? "", ["_status"] = o.Status, ["_kind"] = "Guard complaint" });
                    }
                    if (Want("Client complaint"))
                    {
                        var q = db.ClientComplaints.AsNoTracking().Where(c => org == null || (c.Site != null && c.Site.OrganizationId == org));
                        if (fromUtc is DateTime f) q = q.Where(c => c.CreatedAt >= f);
                        if (toUtc is DateTime t) q = q.Where(c => c.CreatedAt < t);
                        if (siteId is int s) q = q.Where(c => c.SiteId == s);
                        if (zoneSites != null) q = q.Where(c => c.SiteId != null && zoneSites.Contains(c.SiteId.Value));
                        if (!string.IsNullOrEmpty(r.Status)) q = q.Where(c => c.Status == r.Status);
                        foreach (var c in await q.Take(MaxRows + 1).ToListAsync())
                            rows.Add(new() { ["kind"] = "Client complaint", ["id"] = c.Id.ToString(), ["date"] = T(c.CreatedAt), ["_sort"] = c.CreatedAt.ToString("o"), ["client"] = c.ClientUserId, ["site"] = SN(c.SiteId), ["zone"] = ZN(c.SiteId), ["property"] = PN(c.SiteId), ["subject"] = c.Subject, ["detail"] = c.Description, ["status"] = c.Status, ["_status"] = c.Status, ["_kind"] = "Client complaint" });
                    }
                    if (Want("Site change"))
                    {
                        var q = db.SiteChangeRequests.AsNoTracking().Where(x => org == null || x.OrganizationId == org);
                        if (fromUtc is DateTime f) q = q.Where(x => x.CreatedAt >= f);
                        if (toUtc is DateTime t) q = q.Where(x => x.CreatedAt < t);
                        if (siteId is int s) q = q.Where(x => x.FromSiteId == s || x.ToSiteId == s);
                        if (zoneSites != null) q = q.Where(x => (x.FromSiteId != null && zoneSites.Contains(x.FromSiteId.Value)) || (x.ToSiteId != null && zoneSites.Contains(x.ToSiteId.Value)));
                        if (!string.IsNullOrEmpty(r.Status)) q = q.Where(x => x.Status == r.Status);
                        foreach (var x in await q.Take(MaxRows + 1).ToListAsync())
                            rows.Add(new() { ["kind"] = "Site change", ["id"] = x.Id.ToString(), ["date"] = T(x.CreatedAt), ["_sort"] = x.CreatedAt.ToString("o"), ["client"] = x.ClientUserId, ["site"] = SN(x.FromSiteId) + (x.ToSiteId != null ? " -> " + SN(x.ToSiteId) : ""), ["zone"] = ZN(x.FromSiteId), ["property"] = PN(x.FromSiteId), ["subject"] = "Site change", ["detail"] = x.Reason, ["status"] = x.Status, ["reviewedBy"] = x.ReviewedBy ?? "", ["reviewedAt"] = T(x.ReviewedAt), ["reviewNote"] = x.ReviewNote ?? "", ["_status"] = x.Status, ["_kind"] = "Site change" });
                    }
                    if (Want("Guard requirement"))
                    {
                        var q = db.GuardRequirementRequests.AsNoTracking().AsQueryable();
                        if (fromUtc is DateTime f) q = q.Where(x => x.CreatedAt >= f);
                        if (toUtc is DateTime t) q = q.Where(x => x.CreatedAt < t);
                        if (siteId is int s) q = q.Where(x => x.SiteId == s);
                        if (zoneSites != null) q = q.Where(x => x.SiteId != null && zoneSites.Contains(x.SiteId.Value));
                        if (!string.IsNullOrEmpty(r.Status)) q = q.Where(x => x.Status == r.Status);
                        foreach (var x in await q.Take(MaxRows + 1).ToListAsync())
                            rows.Add(new() { ["kind"] = "Guard requirement", ["id"] = x.Id.ToString(), ["date"] = T(x.CreatedAt), ["_sort"] = x.CreatedAt.ToString("o"), ["client"] = x.ClientUserId, ["site"] = SN(x.SiteId), ["zone"] = ZN(x.SiteId), ["property"] = PN(x.SiteId), ["subject"] = $"{x.DayGuards} day / {x.NightGuards} night guard(s)" + (x.PreviousDayGuards != null ? $" (was {x.PreviousDayGuards}/{x.PreviousNightGuards})" : "") + $" [{x.Source}]", ["detail"] = x.Reason ?? "", ["status"] = x.Status, ["reviewedBy"] = x.ReviewedBy ?? "", ["reviewedAt"] = T(x.ReviewedAt), ["reviewNote"] = x.ReviewNote ?? "", ["_status"] = x.Status, ["_kind"] = "Guard requirement" });
                    }
                    rows = rows.OrderByDescending(x => x.GetValueOrDefault("_sort") ?? "").ToList();
                    break;
                }
                case "patrols":
                {
                    var pq = db.PatrolRounds.AsNoTracking().Where(p => org == null || p.OrganizationId == org)
                        .Where(p => scopeIds.Contains(p.SiteId));
                    if (fromUtc is DateTime pf) pq = pq.Where(p => (p.ScheduledFor ?? p.StartedAt ?? p.DueAt) >= pf);
                    if (toUtc is DateTime pt) pq = pq.Where(p => (p.ScheduledFor ?? p.StartedAt ?? p.DueAt) < pt);
                    if (!string.IsNullOrEmpty(r.Guard)) pq = pq.Where(p => p.GuardId == r.Guard);
                    if (!string.IsNullOrEmpty(r.Status)) pq = pq.Where(p => p.Status == r.Status);
                    var routeNames = await db.PatrolRoutes.AsNoTracking().Where(p => org == null || p.OrganizationId == org)
                        .Select(p => new { p.Id, p.Name }).ToListAsync();
                    var routeById = routeNames.ToDictionary(x => x.Id, x => x.Name);
                    r.KindOptions = routeNames.Select(x => x.Name).Distinct().OrderBy(x => x).ToList();
                    if (!string.IsNullOrEmpty(r.Kind))
                    {
                        var rk = r.Kind;
                        var rkIds = routeNames.Where(x => x.Name == rk).Select(x => x.Id).ToList();
                        pq = pq.Where(p => p.RouteName == rk || (p.PatrolRouteId != null && rkIds.Contains(p.PatrolRouteId.Value)));
                    }
                    var plist = await pq.OrderByDescending(p => p.ScheduledFor ?? p.StartedAt ?? p.DueAt).Take(MaxRows + 1)
                        .Select(p => new { P = p, Scans = p.Scans.Count() }).ToListAsync();
                    foreach (var pr in plist)
                    {
                        var p = pr.P;
                        var route = !string.IsNullOrEmpty(p.RouteName) ? p.RouteName! :
                            p.PatrolRouteId is int prid && routeById.TryGetValue(prid, out var rnm) ? rnm : "(ad-hoc)";
                        var late = p.Status == PatrolService.Late || (p.FinishedAt != null && p.DueAt != null && p.FinishedAt > p.DueAt);
                        var pct = p.TotalPoints > 0 ? (int)Math.Round(100.0 * p.DonePoints / p.TotalPoints) : 0;
                        rows.Add(new()
                        {
                            ["id"] = p.Id.ToString(), ["scheduled"] = T(p.ScheduledFor ?? p.StartedAt ?? p.DueAt),
                            ["site"] = SN(p.SiteId), ["property"] = PN(p.SiteId), ["zone"] = ZN(p.SiteId), ["region"] = RN(p.SiteId),
                            ["route"] = route, ["guard"] = p.GuardId ?? "", ["shift"] = p.Shift ?? "", ["status"] = p.Status,
                            ["started"] = T(p.StartedAt), ["due"] = T(p.DueAt), ["finished"] = T(p.FinishedAt),
                            ["late"] = late ? "Yes" : "No", ["points"] = p.TotalPoints.ToString(), ["done"] = p.DonePoints.ToString(),
                            ["scans"] = pr.Scans.ToString(), ["pct"] = p.TotalPoints > 0 ? pct + "%" : "",
                            ["missed"] = p.MissedList ?? "", ["notes"] = p.Notes ?? "",
                            ["_status"] = p.Status, ["_tp"] = p.TotalPoints.ToString(), ["_dp"] = p.DonePoints.ToString()
                        });
                    }
                    break;
                }
                case "coverage":
                {
                    var d0 = (from ?? to)!.Value.Date;
                    var d1 = (to ?? from)!.Value.Date;
                    if (d1 < d0) (d0, d1) = (d1, d0);
                    if ((d1 - d0).TotalDays >= MaxCoverageDays)
                    {
                        d1 = d0.AddDays(MaxCoverageDays - 1);
                        r.Notes.Add($"Coverage is limited to {MaxCoverageDays} days; showing {d0:yyyy-MM-dd} to {d1:yyyy-MM-dd}.");
                    }
                    var asg = await db.ShiftAssignments.AsNoTracking()
                        .Where(a => (org == null || a.OrganizationId == org) && a.Date >= d0 && a.Date <= d1 && scopeIds.Contains(a.SiteId))
                        .Select(a => new { a.SiteId, a.Date, a.ShiftName, a.StartTime, a.GuardUserId }).ToListAsync();
                    static bool IsNight(string? name, TimeSpan start) =>
                        OpsSupport.IsNightShift(name) || start.Hours >= 17 || start.Hours < 5;
                    var asgCount = asg.GroupBy(a => (a.SiteId, a.Date.Date, Night: IsNight(a.ShiftName, a.StartTime)))
                        .ToDictionary(g => g.Key, g => g.Select(a => a.GuardUserId).Distinct().Count());
                    // Check-ins: EAT date of check-in; night check-ins before noon count toward the previous day's night.
                    var aFrom = d0.AddHours(-3);
                    var aTo = d1.AddDays(2).AddHours(-3);
                    var att = await db.Attendance.AsNoTracking()
                        .Where(a => a.SiteId != null && scopeIds.Contains(a.SiteId.Value) && a.Timestamp >= aFrom && a.Timestamp < aTo)
                        .Select(a => new { SiteId = a.SiteId!.Value, a.Timestamp, a.Shift, a.GuardId }).ToListAsync();
                    var inCount = att.Select(a =>
                        {
                            var eat = a.Timestamp.AddHours(3);
                            var night = OpsSupport.IsNightShift(a.Shift);
                            var day = night && eat.Hour < 12 ? eat.Date.AddDays(-1) : eat.Date;
                            return new { a.SiteId, Day = day, Night = night, Guard = (a.GuardId ?? "").Trim().ToLowerInvariant() };
                        })
                        .Where(a => a.Day >= d0 && a.Day <= d1)
                        .GroupBy(a => (a.SiteId, a.Day, a.Night))
                        .ToDictionary(g => g.Key, g => g.Select(a => a.Guard).Distinct().Count());
                    for (var day = d1; day >= d0; day = day.AddDays(-1))
                        foreach (var site in scopeSites)
                        {
                            int A(bool n) => asgCount.TryGetValue((site.Id, day, n), out var c) ? c : 0;
                            int I(bool n) => inCount.TryGetValue((site.Id, day, n), out var c) ? c : 0;
                            int dr = site.DayGuardsRequired, nr = site.NightGuardsRequired;
                            int da = A(false), na = A(true), di = I(false), ni = I(true);
                            string st;
                            if (dr + nr <= 0) st = "No requirement";
                            else if (di >= dr && ni >= nr) st = "Covered";
                            else if (di + ni == 0) st = "Unstaffed";
                            else if (da < dr || na < nr) st = "Under-assigned";
                            else st = "Short on check-in";
                            if (!string.IsNullOrEmpty(r.Status) && r.Status != st) continue;
                            rows.Add(new()
                            {
                                ["date"] = day.ToString("yyyy-MM-dd"), ["site"] = site.Name, ["property"] = PN(site.Id), ["zone"] = ZN(site.Id), ["region"] = RN(site.Id),
                                ["dayReq"] = dr.ToString(), ["dayAsg"] = da.ToString(), ["dayIn"] = di.ToString(),
                                ["nightReq"] = nr.ToString(), ["nightAsg"] = na.ToString(), ["nightIn"] = ni.ToString(),
                                ["gap"] = (Math.Max(0, dr - di) + Math.Max(0, nr - ni)).ToString(), ["status"] = st, ["_status"] = st,
                                ["_req"] = (dr + nr).ToString(), ["_asg"] = (Math.Min(da, dr) + Math.Min(na, nr)).ToString(), ["_in"] = (Math.Min(di, dr) + Math.Min(ni, nr)).ToString()
                            });
                        }
                    break;
                }
                case "inspections":
                {
                    var iq = db.Supervisorvisits.AsNoTracking()
                        .Where(v => v.SiteId != null && v.Site != null && (org == null || v.Site.OrganizationId == org) && scopeIds.Contains(v.SiteId.Value));
                    if (fromUtc is DateTime vf) iq = iq.Where(v => v.VisitTime >= vf);
                    if (toUtc is DateTime vt) iq = iq.Where(v => v.VisitTime < vt);
                    if (!string.IsNullOrEmpty(r.Guard)) iq = iq.Where(v => v.SupervisorId == r.Guard);
                    if (r.Status == "Satisfactory") iq = iq.Where(v => v.IsSiteSatisfactory);
                    else if (r.Status == "Unsatisfactory") iq = iq.Where(v => !v.IsSiteSatisfactory);
                    foreach (var v in await iq.OrderByDescending(v => v.VisitTime).Take(MaxRows + 1).ToListAsync())
                        rows.Add(new()
                        {
                            ["id"] = v.Id.ToString(), ["date"] = T(v.VisitTime), ["supervisor"] = v.SupervisorId ?? "",
                            ["site"] = SN(v.SiteId), ["property"] = PN(v.SiteId), ["zone"] = ZN(v.SiteId), ["region"] = RN(v.SiteId),
                            ["guards"] = v.GuardsOnDuty.ToString(), ["satisfactory"] = v.IsSiteSatisfactory ? "Yes" : "No",
                            ["remarks"] = v.Remarks ?? "", ["_status"] = v.IsSiteSatisfactory ? "Satisfactory" : "Unsatisfactory"
                        });
                    var notInsp = await OpsInspectionsController.SitesNotInspectedAsync(db, org ?? -1, r.Days);
                    extra.Add(($"Sites not inspected in {r.Days} days: {notInsp.Count(x => scopeIds.Contains(x.Site.Id))}", -1));
                    break;
                }
                case "notinspected":
                {
                    var sup = await db.Users.AsNoTracking().Where(u => org == null || u.OrganizationId == org)
                        .Where(u => u.Role == "Supervisor").Select(u => new { u.Id, u.Username, u.Email }).ToListAsync();
                    var supById = sup.ToDictionary(u => u.Id, u => u.Username ?? u.Email ?? "");
                    var nowUtc = DateTime.UtcNow;
                    foreach (var x in await OpsInspectionsController.SitesNotInspectedAsync(db, org ?? -1, r.Days))
                    {
                        if (!scopeIds.Contains(x.Site.Id)) continue;
                        var st = x.LastVisitUtc == null ? "Never inspected" : "Overdue";
                        if (!string.IsNullOrEmpty(r.Status) && r.Status != st) continue;
                        rows.Add(new()
                        {
                            ["site"] = x.Site.Name, ["property"] = PN(x.Site.Id), ["zone"] = ZN(x.Site.Id), ["region"] = RN(x.Site.Id),
                            ["supervisor"] = x.Site.SupervisorUserId is int sid2 && supById.TryGetValue(sid2, out var sn2) ? sn2 : "",
                            ["lastVisit"] = T(x.LastVisitUtc), ["daysSince"] = x.LastVisitUtc is DateTime lv ? ((int)(nowUtc - lv).TotalDays).ToString() : "",
                            ["status"] = st, ["_status"] = st
                        });
                    }
                    break;
                }
                case "clientcomplaints":
                {
                    var cq = db.ClientComplaints.AsNoTracking()
                        .Where(c => c.SiteId != null && c.Site != null && (org == null || c.Site.OrganizationId == org) && scopeIds.Contains(c.SiteId.Value));
                    if (fromUtc is DateTime cf) cq = cq.Where(c => c.CreatedAt >= cf);
                    if (toUtc is DateTime ct) cq = cq.Where(c => c.CreatedAt < ct);
                    if (!string.IsNullOrEmpty(r.Status)) cq = cq.Where(c => c.Status == r.Status);
                    var clist = await cq.OrderByDescending(c => c.CreatedAt).Take(MaxRows + 1).ToListAsync();
                    var hist = new Dictionary<int, List<AuditLog>>();
                    if (clist.Count > 0)
                    {
                        var logs = await db.AuditLogs.AsNoTracking()
                            .Where(a => a.Category == OpsComplaintsController.AuditCategory && a.Detail.StartsWith("[CC#"))
                            .OrderBy(a => a.Timestamp).ToListAsync();
                        var wanted = clist.Select(c => c.Id).ToHashSet();
                        foreach (var a in logs)
                        {
                            var end = a.Detail.IndexOf(']');
                            if (end < 5 || !int.TryParse(a.Detail.AsSpan(4, end - 4), out var cid) || !wanted.Contains(cid)) continue;
                            if (!hist.TryGetValue(cid, out var hl)) hist[cid] = hl = new();
                            hl.Add(a);
                        }
                    }
                    foreach (var c in clist)
                    {
                        var h = hist.GetValueOrDefault(c.Id) ?? new();
                        var last = h.LastOrDefault();
                        string Clean(string d) { var i = d.IndexOf(']'); return (i >= 0 ? d[(i + 1)..] : d).Trim(); }
                        rows.Add(new()
                        {
                            ["id"] = c.Id.ToString(), ["date"] = T(c.CreatedAt), ["client"] = c.ClientUserId ?? "",
                            ["site"] = SN(c.SiteId), ["property"] = PN(c.SiteId), ["zone"] = ZN(c.SiteId), ["region"] = RN(c.SiteId),
                            ["subject"] = c.Subject ?? "", ["detail"] = c.Description ?? "", ["status"] = c.Status ?? "",
                            ["lastChange"] = T(last?.Timestamp), ["lastBy"] = last?.Actor ?? "", ["historyCount"] = h.Count.ToString(),
                            ["history"] = string.Join(" | ", h.Select(a => $"{T(a.Timestamp)} {a.Actor}: {a.Action} {Clean(a.Detail)}".Trim())),
                            ["_status"] = c.Status ?? ""
                        });
                    }
                    break;
                }
            }

            r.Truncated = rows.Count > MaxRows;
            r.Rows = rows.Take(MaxRows).ToList();
            r.Summary = new() { ("Total", r.Rows.Count) };
            foreach (var g in r.Rows.Where(x => x.ContainsKey("_status")).GroupBy(x => x["_status"]).OrderByDescending(g => g.Count()))
                r.Summary.Add((g.Key, g.Count()));
            if (r.Type == "incidents")
                foreach (var g in r.Rows.GroupBy(x => x.GetValueOrDefault("_kind") ?? "").OrderByDescending(g => g.Count()))
                    r.Summary.Add(("Priority: " + g.Key, g.Count()));
            else if (r.Rows.Any(x => x.ContainsKey("_kind")))
                foreach (var g in r.Rows.Where(x => x.ContainsKey("_kind")).GroupBy(x => x["_kind"]).OrderByDescending(g => g.Count()))
                    r.Summary.Add((g.Key, g.Count()));
            if (r.Type == "attendance")
            {
                var hrs = r.Rows.Sum(x => double.TryParse(x.GetValueOrDefault("hours"), NumberStyles.Any, CultureInfo.InvariantCulture, out var h) ? h : 0);
                r.Summary.Add(("Outside geofence (in)", r.Rows.Count(x => x.GetValueOrDefault("inGeo") == "No")));
                r.Summary.Add(($"Hours worked: {hrs:0.0}", -1));
            }
            r.Summary.AddRange(extra);
            AddAnalytics(r);
            return r;
        }

        private static List<(string Label, int Count)> Top(IEnumerable<(string Key, int Weight)> items, int n = 8)
        {
            var g = items.Select(i => (Key: string.IsNullOrWhiteSpace(i.Key) ? "(none)" : i.Key, i.Weight))
                .GroupBy(i => i.Key).Select(x => (Label: x.Key, Count: x.Sum(i => i.Weight)))
                .Where(x => x.Count > 0).OrderByDescending(x => x.Count).ThenBy(x => x.Label).ToList();
            if (g.Count > n)
            {
                var other = g.Skip(n - 1).Sum(x => x.Count);
                g = g.Take(n - 1).ToList();
                g.Add(("Other", other));
            }
            return g;
        }

        private static int Int(Dictionary<string, string> row, string key) =>
            int.TryParse(row.GetValueOrDefault(key), out var v) ? v : 0;

        private static string Pct(int a, int b) => b > 0 ? $"{Math.Round(100.0 * a / b)}%" : "n/a";

        /// <summary>Totals and simple breakdowns (rendered as small inline SVG bar charts on the Ops page).</summary>
        public static void AddAnalytics(Result r)
        {
            var rows = r.Rows;
            if (rows.Count == 0) return;
            void B(string title, IEnumerable<(string, int)> keys)
            {
                var items = Top(keys);
                if (items.Count > 0) r.Breakdowns.Add(new Breakdown { Title = title, Items = items });
            }
            IEnumerable<(string, int)> K(string key, string? empty = null) =>
                rows.Select(x => { var v = x.GetValueOrDefault(key) ?? ""; return (v.Length == 0 && empty != null ? empty : v, 1); });
            bool Has(string k) => r.Def.Cols.Any(c => c.Key == k);

            if (rows.Any(x => x.ContainsKey("_status"))) B("By status", K("_status"));
            switch (r.Type)
            {
                case "patrols":
                {
                    int tp = rows.Sum(x => Int(x, "_tp")), dp = rows.Sum(x => Int(x, "_dp"));
                    r.Summary.Add(("Late (finished after due)", rows.Count(x => x.GetValueOrDefault("late") == "Yes")));
                    r.Summary.Add(($"Checkpoints scanned: {dp} of {tp} ({Pct(dp, tp)})", -1));
                    B("By route", K("route"));
                    B("Missed / late by guard", rows.Where(x => x.GetValueOrDefault("_status") is PatrolService.Missed or PatrolService.Late or PatrolService.Incomplete)
                        .Select(x => (x.GetValueOrDefault("guard") ?? "", 1)));
                    break;
                }
                case "coverage":
                {
                    int req = rows.Sum(x => Int(x, "_req")), asg = rows.Sum(x => Int(x, "_asg")), cin = rows.Sum(x => Int(x, "_in"));
                    r.Summary.Add(($"Guard-shifts required: {req}", -1));
                    r.Summary.Add(($"Assigned: {asg} ({Pct(asg, req)})", -1));
                    r.Summary.Add(($"Checked in: {cin} ({Pct(cin, req)})", -1));
                    B("Check-in gap by site (guard-shifts)", rows.Select(x => (x.GetValueOrDefault("site") ?? "", Int(x, "gap"))));
                    break;
                }
                case "inspections":
                    B("By supervisor", K("supervisor"));
                    B("Unsatisfactory by site", rows.Where(x => x.GetValueOrDefault("_status") == "Unsatisfactory").Select(x => (x.GetValueOrDefault("site") ?? "", 1)));
                    break;
                case "incidents":
                    B("By category", K("category"));
                    break;
                case "requests":
                    B("By source / type", K("kind"));
                    break;
            }
            if (Has("property")) B("By property", K("property", "(No property)"));
            if (Has("site") && r.Type != "coverage") B("By site", K("site"));
        }


        public static string ToCsv(Result r)
        {
            var sb = new StringBuilder();
            sb.AppendLine(string.Join(",", r.ShownCols.Select(c => Csv(c.Label))));
            foreach (var row in r.Rows)
                sb.AppendLine(string.Join(",", r.ShownCols.Select(c => Csv(row.GetValueOrDefault(c.Key)))));
            return sb.ToString();
        }

        private static string Csv(string? v)
        {
            v ??= "";
            if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;
            return v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        }
    }
}
