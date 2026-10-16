import re

with open(r'Controller\AdminController.cs', 'r', encoding='utf-8') as f:
    code = f.read()

# 1. Add CurrentOrgId property
prop = """
        private int CurrentOrgId
        {
            get
            {
                var claim = User.Claims.FirstOrDefault(c => c.Type == "OrganizationId");
                return claim != null && int.TryParse(claim.Value, out var orgId) ? orgId : -1;
            }
        }
"""
code = code.replace("public AdminController(Security_firm_projectContext context) => _context = context;",
                    "public AdminController(Security_firm_projectContext context) => _context = context;\n" + prop)

# 2. Update Dashboard()
code = code.replace("var totalSites = await _context.Site.CountAsync();", "var orgId = CurrentOrgId;\n            var totalSites = await _context.Site.CountAsync(s => s.OrganizationId == orgId);")
code = code.replace("var todayCheckIns = await _context.Attendance.CountAsync(a => a.Timestamp >= today);", "var todayCheckIns = await _context.Attendance.Include(a => a.Site).CountAsync(a => a.Timestamp >= today && (a.Site != null && a.Site.OrganizationId == orgId));")
code = code.replace("var highPriorityIncidents = await _context.DigitalOB.CountAsync(o => o.Priority == \"High\" || o.Priority == \"Critical\");", "var highPriorityIncidents = await _context.DigitalOB.Include(o => o.Site).CountAsync(o => (o.Priority == \"High\" || o.Priority == \"Critical\") && (o.Site != null && o.Site.OrganizationId == orgId));")
code = code.replace("var totalOBEntries = await _context.DigitalOB.CountAsync();", "var totalOBEntries = await _context.DigitalOB.Include(o => o.Site).CountAsync(o => o.Site != null && o.Site.OrganizationId == orgId);")
code = code.replace("var visitsThisMonth = await _context.Supervisorvisits.CountAsync(v => v.VisitTime >= monthStart);", "var visitsThisMonth = await _context.Supervisorvisits.Include(v => v.Site).CountAsync(v => v.VisitTime >= monthStart && (v.Site != null && v.Site.OrganizationId == orgId));")
code = code.replace("var openComplaints = await _context.ClientComplaints.CountAsync(c => c.Status == \"Open\");", "var openComplaints = await _context.ClientComplaints.Include(c => c.Site).CountAsync(c => c.Status == \"Open\" && (c.Site != null && c.Site.OrganizationId == orgId));")
code = code.replace("var allGuards = Security_firm_project.Controllers.AccountController.Users\\r\\n                .Where(u => u.Value.Role == \"Guard\")".replace("\\r\\n", "\n"), "var allGuards = Security_firm_project.Controllers.AccountController.Users\n                .Where(u => u.Value.Role == \"Guard\" && Security_firm_project.Controllers.AccountController.UserOrganizations.TryGetValue(u.Key, out var userOrgId) && userOrgId == orgId)")
code = code.replace("var allGuards = Security_firm_project.Controllers.AccountController.Users\\r\\n                .Where(u => u.Value.Role == \"Guard\")".replace("\\r\\n", "\r\n"), "var allGuards = Security_firm_project.Controllers.AccountController.Users\r\n                .Where(u => u.Value.Role == \"Guard\" && Security_firm_project.Controllers.AccountController.UserOrganizations.TryGetValue(u.Key, out var userOrgId) && userOrgId == orgId)")

code = code.replace("var recentCheckIns = await _context.Attendance.Include(a => a.Site).OrderByDescending(a => a.Timestamp).Take(6).ToListAsync();", "var recentCheckIns = await _context.Attendance.Include(a => a.Site).Where(a => a.Site != null && a.Site.OrganizationId == orgId).OrderByDescending(a => a.Timestamp).Take(6).ToListAsync();")
code = code.replace("var recentIncidents = await _context.DigitalOB.Include(d => d.Site).OrderByDescending(d => d.Timestamp).Take(6).ToListAsync();", "var recentIncidents = await _context.DigitalOB.Include(d => d.Site).Where(d => d.Site != null && d.Site.OrganizationId == orgId).OrderByDescending(d => d.Timestamp).Take(6).ToListAsync();")
code = code.replace("var todayCheckedInGuardIds = await _context.Attendance\\r\\n                .Where(a => a.Timestamp >= today && a.IsWithinGeofence)".replace("\\r\\n", "\n"), "var todayCheckedInGuardIds = await _context.Attendance\n                .Include(a => a.Site)\n                .Where(a => a.Timestamp >= today && a.IsWithinGeofence && (a.Site != null && a.Site.OrganizationId == orgId))")
code = code.replace("var todayCheckedInGuardIds = await _context.Attendance\\r\\n                .Where(a => a.Timestamp >= today && a.IsWithinGeofence)".replace("\\r\\n", "\r\n"), "var todayCheckedInGuardIds = await _context.Attendance\r\n                .Include(a => a.Site)\r\n                .Where(a => a.Timestamp >= today && a.IsWithinGeofence && (a.Site != null && a.Site.OrganizationId == orgId))")

# 3. Update Index (Guards)
code = code.replace("var sites = await _context.Site.ToListAsync();", "var orgId = CurrentOrgId;\n            var sites = await _context.Site.Where(s => s.OrganizationId == orgId).ToListAsync();")
# Index has a second one for supervisors:
code = code.replace("var supervisors = Security_firm_project.Controllers.AccountController.Users\\r\\n                .Where(u => u.Value.Role == \"Supervisor\")".replace("\\r\\n", "\n"), "var supervisors = Security_firm_project.Controllers.AccountController.Users\n                .Where(u => u.Value.Role == \"Supervisor\" && Security_firm_project.Controllers.AccountController.UserOrganizations.TryGetValue(u.Key, out var userOrgId) && userOrgId == orgId)")
code = code.replace("var supervisors = Security_firm_project.Controllers.AccountController.Users\\r\\n                .Where(u => u.Value.Role == \"Supervisor\")".replace("\\r\\n", "\r\n"), "var supervisors = Security_firm_project.Controllers.AccountController.Users\r\n                .Where(u => u.Value.Role == \"Supervisor\" && Security_firm_project.Controllers.AccountController.UserOrganizations.TryGetValue(u.Key, out var userOrgId) && userOrgId == orgId)")


# 4. Update Sites
code = code.replace("var sites = await _context.Site.Include(s => s.Organization).ToListAsync();", "var orgId = CurrentOrgId;\n            var sites = await _context.Site.Include(s => s.Organization).Where(s => s.OrganizationId == orgId).ToListAsync();")
# In AddSite:
code = code.replace("ClientUserId = 0\n                };", "ClientUserId = 0,\n                    OrganizationId = CurrentOrgId\n                };")
code = code.replace("ClientUserId = 0\r\n                };", "ClientUserId = 0,\r\n                    OrganizationId = CurrentOrgId\r\n                };")

# 5. Update Attendance filter
code = code.replace("var query = _context.Attendance.Include(a => a.Site).AsQueryable();", "var orgId = CurrentOrgId;\n            var query = _context.Attendance.Include(a => a.Site).Where(a => a.Site != null && a.Site.OrganizationId == orgId).AsQueryable();")

# 6. AddClient pending invites
inv_filter = """
            var orgId = CurrentOrgId;
            var orgAdmins = Security_firm_project.Controllers.AccountController.UserOrganizations
                .Where(kvp => kvp.Value == orgId)
                .Select(kvp => kvp.Key.ToLower())
                .ToList();
            
            pending = await _context.ClientInvitations
                .Where(i => !i.IsUsed && i.ExpiresAt > DateTime.UtcNow && orgAdmins.Contains(i.SentByEmail.ToLower()))
                .OrderByDescending(i => i.CreatedAt)
                .ToListAsync();
"""
code = code.replace("pending = await _context.ClientInvitations\n                    .Where(i => !i.IsUsed && i.ExpiresAt > DateTime.UtcNow)\n                    .OrderByDescending(i => i.CreatedAt)\n                    .ToListAsync();", inv_filter.strip())
code = code.replace("pending = await _context.ClientInvitations\r\n                    .Where(i => !i.IsUsed && i.ExpiresAt > DateTime.UtcNow)\r\n                    .OrderByDescending(i => i.CreatedAt)\r\n                    .ToListAsync();", inv_filter.strip())

code = code.replace("ViewBag.AvailableSites = await _context.Site.ToListAsync();", "var orgId = CurrentOrgId;\n            ViewBag.AvailableSites = await _context.Site.Where(s => s.OrganizationId == orgId).ToListAsync();")

# In AddClientManually:
add_man_org = """
                if (!Security_firm_project.Controllers.AccountController.Users.ContainsKey(email))
                {
                    Security_firm_project.Controllers.AccountController.Users[email] = (password, "Client", assignedSite ?? "", "");
                    Security_firm_project.Controllers.AccountController.UserOrganizations[email] = CurrentOrgId;
"""
code = code.replace("""                if (!Security_firm_project.Controllers.AccountController.Users.ContainsKey(email))\n                {\n                    Security_firm_project.Controllers.AccountController.Users[email] = (password, "Client", assignedSite ?? "", "");""", add_man_org.strip())
code = code.replace("""                if (!Security_firm_project.Controllers.AccountController.Users.ContainsKey(email))\r\n                {\r\n                    Security_firm_project.Controllers.AccountController.Users[email] = (password, "Client", assignedSite ?? "", "");""", add_man_org.strip())


# 7. GetUnifiedAuditLogsAsync
unified_top = """
        private async Task<List<AuditLogItem>> GetUnifiedAuditLogsAsync()
        {
            var list = new List<AuditLogItem>();
            var orgId = CurrentOrgId;
            
            var orgAdmins = Security_firm_project.Controllers.AccountController.UserOrganizations
                .Where(kvp => kvp.Value == orgId)
                .Select(kvp => kvp.Key.ToLower())
                .ToList();
"""
code = code.replace("private async Task<List<AuditLogItem>> GetUnifiedAuditLogsAsync()\n        {\n            var list = new List<AuditLogItem>();", unified_top.strip())
code = code.replace("private async Task<List<AuditLogItem>> GetUnifiedAuditLogsAsync()\r\n        {\r\n            var list = new List<AuditLogItem>();", unified_top.strip())


code = code.replace("var dbLogs = await _context.AuditLogs.OrderByDescending(a => a.Timestamp).Take(200).ToListAsync();", "var dbLogs = await _context.AuditLogs.Where(l => orgAdmins.Contains(l.Actor.ToLower())).OrderByDescending(a => a.Timestamp).Take(200).ToListAsync();")
code = code.replace("var attendances = await _context.Attendance.Include(a => a.Site).OrderByDescending(a => a.Timestamp).Take(60).ToListAsync();", "var attendances = await _context.Attendance.Include(a => a.Site).Where(a => a.Site != null && a.Site.OrganizationId == orgId).OrderByDescending(a => a.Timestamp).Take(60).ToListAsync();")
code = code.replace("var incidents = await _context.DigitalOB.Include(d => d.Site).OrderByDescending(d => d.Timestamp).Take(60).ToListAsync();", "var incidents = await _context.DigitalOB.Include(d => d.Site).Where(d => d.Site != null && d.Site.OrganizationId == orgId).OrderByDescending(d => d.Timestamp).Take(60).ToListAsync();")
code = code.replace("var visits = await _context.Supervisorvisits.Include(v => v.Site).OrderByDescending(v => v.VisitTime).Take(40).ToListAsync();", "var visits = await _context.Supervisorvisits.Include(v => v.Site).Where(v => v.Site != null && v.Site.OrganizationId == orgId).OrderByDescending(v => v.VisitTime).Take(40).ToListAsync();")
code = code.replace("var complaints = await _context.ClientComplaints.Include(c => c.Site).OrderByDescending(c => c.CreatedAt).Take(40).ToListAsync();", "var complaints = await _context.ClientComplaints.Include(c => c.Site).Where(c => c.Site != null && c.Site.OrganizationId == orgId).OrderByDescending(c => c.CreatedAt).Take(40).ToListAsync();")
code = code.replace("var invites = await _context.ClientInvitations.OrderByDescending(i => i.CreatedAt).Take(40).ToListAsync();", "var invites = await _context.ClientInvitations.Where(i => orgAdmins.Contains(i.SentByEmail.ToLower())).OrderByDescending(i => i.CreatedAt).Take(40).ToListAsync();")


with open(r'Controller\AdminController.cs', 'w', encoding='utf-8') as f:
    f.write(code)

print("done")
