using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor.Managers
{
    /// <summary>Shared helpers for the supervisor's "My managers" pages.</summary>
    public static class ManagerPages
    {
        /// <summary>The signed-in supervisor, or null for anyone who may not add site managers (admins, site managers themselves).</summary>
        public static async Task<User?> CurrentSupervisorAsync(Security_firm_projectContext db, HttpContext ctx)
        {
            if (!SupervisorScope.IsScoped(ctx.User)) return null;
            var me = await SupervisorScope.FindAsync(db, ctx.User.Identity?.Name);
            if (me == null || me.IsDisabled || await SiteManagers.IsSiteManagerAsync(db, me.Id)) return null;
            return me;
        }

        /// <summary>One of this supervisor's own site managers (tracked), or null.</summary>
        public static async Task<User?> OwnManagerAsync(Security_firm_projectContext db, User sup, int id)
        {
            var m = await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == id && u.ReportsToUserId == sup.Id && u.OrganizationId == sup.OrganizationId);
            if (m == null) return null;
            var info = await SiteManagers.LoadAsync(db, m.Id);
            return info == null || info.Removed ? null : m;
        }

        /// <summary>Issues a set-password link: emailed when email is set up, otherwise shown once to the supervisor. Never logged.</summary>
        public static async Task IssueLinkAsync(PageModel page, Security_firm_projectContext db, IEmailSender email, User m, string actor)
        {
            if (string.IsNullOrWhiteSpace(m.Email)) { page.TempData["Error"] = "This site manager has no email address for a set-password link."; return; }
            var tok = await ClientOnboarding.IssueSetPasswordTokenAsync(db, m.Email!);
            var link = page.Url.Action("SetPassword", "Account", new { token = tok.Token }, page.Request.Scheme)!;
            var emailed = false;
            if (email.IsConfigured)
            {
                try
                {
                    var html = ClientOnboarding.BuildEmail("Set your nanosec password",
                        "You have been added as a site manager. Set your password, then sign in on your property's sign-in page.",
                        "Set your password", link, tok.ExpiresAt);
                    await email.SendAsync(m.Email!, "Set your nanosec password", html);
                    emailed = true;
                }
                catch { emailed = false; }
            }
            SiteManagers.Audit(db, m, actor, emailed ? "Site manager set-password link emailed" : "Site manager set-password link shown",
                $"Set-password link for site manager {SiteManagers.Display(m)} {(emailed ? "emailed" : "shown to the supervisor")}");
            await db.SaveChangesAsync();
            if (emailed) page.TempData["Success"] = (page.TempData["Success"] as string ?? "") + $" A set-password email was sent to {m.Email}.";
            else page.TempData["ShownOnceLink"] = link;
        }

        /// <summary>Sets a new one-time temporary password (they must change it at first sign-in), to show once. Never logged.</summary>
        public static async Task IssueTempPasswordAsync(PageModel page, Security_firm_projectContext db, User m, string actor)
        {
            var pw = SupervisorManagement.ResetPassword(m);
            SiteManagers.Audit(db, m, actor, "Site manager temporary password issued", $"One-time temporary password issued for site manager {SiteManagers.Display(m)}");
            await db.SaveChangesAsync();
            page.TempData["ShownOncePassword"] = pw;
        }

        public static string Actor(PageModel page) => page.User.Identity?.Name ?? "supervisor";
    }
}
