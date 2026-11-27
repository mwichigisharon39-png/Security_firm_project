using System.Security.Claims;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Security_firm_project.Data;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN-38: the client page that is still a Razor Page (/Client/GuardRequirements) opens inside the
    /// branded property shell for a signed-in property portal session: this sets the property and menu key the shell reads.
    /// </summary>
    public static class PortalShell
    {
        public static async Task ApplyAsync(Security_firm_projectContext db, ClaimsPrincipal user, ViewDataDictionary viewData, string navKey)
        {
            var slug = PropertyPortal.PortalSessionSlug(user);
            var company = PropertyPortal.PortalSessionCompany(user);
            if (slug == null || company == null) return;
            var p = await PropertyPortal.FindAsync(db, company, slug);
            if (p == null) return;
            viewData["PortalProperty"] = p;
            viewData["PortalNav"] = navKey;
        }
    }
}
