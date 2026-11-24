using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Security_firm_project.Data;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    /// <summary>
    /// The old property addresses /p/{slug} and /p/{slug}/... moved to /nanosec/{company}/{property}/...
    /// They redirect permanently (301) so bookmarks, printed links and shared links keep working.
    /// A property that does not exist, or has no company slug, is a 404.
    /// </summary>
    [AllowAnonymous]
    public class LegacyPropertyUrlController : Controller
    {
        private readonly Security_firm_projectContext _db;

        public LegacyPropertyUrlController(Security_firm_projectContext db)
        {
            _db = db;
        }

        [HttpGet("/p/{slug}")]
        [HttpGet("/p/{slug}/{**rest}")]
        public async Task<IActionResult> Moved(string slug, string? rest = null)
        {
            var p = await PropertyPortal.FindBySlugAsync(_db, slug);
            if (p == null || string.IsNullOrEmpty(p.Slug) || string.IsNullOrEmpty(p.Organization?.Slug))
                return NotFound();

            var target = PropertyPortal.Url(p);
            // The old sign-in page /p/{slug}/login is now the property page itself.
            var tail = (rest ?? string.Empty).Trim('/');
            if (tail.Length > 0 && !tail.Equals("login", StringComparison.OrdinalIgnoreCase))
                target += "/" + string.Join("/", tail.Split('/').Select(Uri.EscapeDataString));
            return RedirectPermanent(target + Request.QueryString);
        }
    }
}