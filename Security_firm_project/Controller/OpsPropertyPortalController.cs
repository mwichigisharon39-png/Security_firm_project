using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    public class PropertyPortalSettingsVm
    {
        public Property Property { get; set; } = null!;
        public string? Slug { get; set; }
        public string? BrandColor { get; set; }
        public bool IsLoginEnabled { get; set; }
        public string? OwnerName { get; set; }
        public int AdminCount { get; set; }
        public List<string> Errors { get; set; } = new();
    }

    /// <summary>
    /// Ops settings for a property's own sign-in page (/nanosec/{company}/{property}): link name, logo, brand colour, on/off.
    /// Operations Admin only, limited to the caller's organisation.
    /// </summary>
    [Authorize(Roles = "OpsAdmin")]
    [Route("Ops/Properties/{id:int}/PortalPage")]
    public class OpsPropertyPortalController : Controller
    {
        private readonly Security_firm_projectContext _db;
        private readonly IUploadStorage _uploads;

        public OpsPropertyPortalController(Security_firm_projectContext db, IUploadStorage uploads)
        {
            _db = db;
            _uploads = uploads;
        }

        private int OrgId => OpsAccess.OrgId(User);
        private string Actor => OpsAccess.Actor(User);

        public override void OnActionExecuting(ActionExecutingContext context)
        {
            ViewBag.OpsOrgName = OpsAccess.OrgName(User);
            ViewBag.OpsUserName = Actor;
            ViewBag.OpsRole = "Operations Admin";
            ViewBag.OpsNav = "properties";
            base.OnActionExecuting(context);
        }

        private async Task<Property?> LoadAsync(int id)
        {
            var p = await _db.Properties.Include(x => x.Organization).FirstOrDefaultAsync(x => x.Id == id);
            return _db.IsInCurrentTenant(p) && p!.OrganizationId == OrgId ? p : null;
        }

        private async Task<PropertyPortalSettingsVm> BuildAsync(Property p)
        {
            var owner = p.ClientUserId is int cid
                ? await _db.Users.AsNoTracking().Where(u => u.Id == cid && u.OrganizationId == p.OrganizationId).Select(u => u.Username ?? u.Email).FirstOrDefaultAsync()
                : null;
            return new PropertyPortalSettingsVm
            {
                Property = p,
                Slug = p.Slug,
                BrandColor = p.BrandColor,
                IsLoginEnabled = p.IsLoginEnabled,
                OwnerName = owner,
                AdminCount = await _db.PropertyAdmins.CountAsync(a => a.PropertyId == p.Id)
            };
        }

        [HttpGet("")]
        public async Task<IActionResult> Index(int id)
        {
            var p = await LoadAsync(id);
            if (p == null) return NotFound();
            ViewData["Title"] = "Sign-in page";
            ViewBag.Success = TempData["Success"] as string;
            return View("~/Views/OpsProperties/PortalSettings.cshtml", await BuildAsync(p));
        }

        [HttpPost("")]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(3 * 1024 * 1024)]
        public async Task<IActionResult> Save(int id, string? brandColor, bool isLoginEnabled, bool removeLogo, IFormFile? logo)
        {
            var p = await LoadAsync(id);
            if (p == null) return NotFound();
            var errors = new List<string>();

            // The link name is not editable. It is generated from the property name (unique, -2, -3 ...) the first
            // time and then kept stable, so a rename does not break shared links or signed-in portal sessions.
            var autoSlug = string.IsNullOrEmpty(p.Slug);
            var key = autoSlug ? await PropertyPortal.UniqueSlugFromNameAsync(_db, p) : p.Slug!;

            var color = PropertyPortal.NormalizeColor(brandColor, out var colorError);
            if (colorError != null) errors.Add(colorError);

            string? ext = null;
            if (logo != null && logo.Length > 0)
            {
                var (e, logoError) = await PropertyPortal.CheckLogoAsync(logo);
                if (logoError != null) errors.Add(logoError); else ext = e;
            }

            if (errors.Count > 0)
            {
                var vm = await BuildAsync(p);
                vm.BrandColor = brandColor; vm.IsLoginEnabled = isLoginEnabled; vm.Errors = errors;
                ViewData["Title"] = "Sign-in page";
                return View("~/Views/OpsProperties/PortalSettings.cshtml", vm);
            }

            var oldLogo = p.LogoPath;
            if (ext != null)
            {
                var dir = _uploads.GetSubdirectory(PropertyPortal.LogoFolder);
                var name = $"property-{p.Id}-{Guid.NewGuid().ToString("N")[..8]}{ext}";
                await using (var stream = System.IO.File.Create(Path.Combine(dir, name)))
                    await logo!.CopyToAsync(stream);
                p.LogoPath = $"/uploads/{PropertyPortal.LogoFolder}/{name}";
            }
            else if (removeLogo)
            {
                p.LogoPath = null;
            }

            p.Slug = key;
            p.BrandColor = color;
            p.IsLoginEnabled = isLoginEnabled;
            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                var vm = await BuildAsync(p);
                vm.Errors.Add(autoSlug
                    ? $"The generated link name '{key}' was just taken by another property. Save again to get the next free one."
                    : $"The link name '{key}' is already used by another property.");
                ViewData["Title"] = "Sign-in page";
                return View("~/Views/OpsProperties/PortalSettings.cshtml", vm);
            }
            if (oldLogo != p.LogoPath) DeleteLogoFile(oldLogo);

            await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property Sign-in Page Updated",
                $"Property {p.Name} (ID {p.Id}) | Link: {(p.Slug == null ? "none" : PropertyPortal.Url(p))} | Page {(p.IsLoginEnabled ? "on" : "off")}");
            var linkNote = autoSlug ? $" Link name generated from the property name: {p.Slug}." : "";
            TempData["Success"] = p.IsLoginEnabled
                ? $"Saved. The sign-in page is on at {PropertyPortal.Url(p)}.{linkNote}"
                : $"Saved. The sign-in page is off; its link will be {PropertyPortal.Url(p)}.{linkNote}";
            return Redirect($"/Ops/Properties/{p.Id}/PortalPage");
        }

        /// <summary>Removes an old logo file, only inside /uploads/properties/.</summary>
        private void DeleteLogoFile(string? webPath)
        {
            const string prefix = "/uploads/" + PropertyPortal.LogoFolder + "/";
            if (string.IsNullOrWhiteSpace(webPath) || !webPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return;
            var file = Path.GetFileName(webPath);
            if (string.IsNullOrEmpty(file)) return;
            var full = Path.Combine(_uploads.GetSubdirectory(PropertyPortal.LogoFolder), file);
            try { if (System.IO.File.Exists(full)) System.IO.File.Delete(full); } catch { /* a locked file is left behind */ }
        }
    }
}
