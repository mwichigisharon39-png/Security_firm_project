using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Controllers
{
    /// <summary>Browser push subscription for the signed-in user. Does not send notifications.</summary>
    [Authorize]
    public class PushController : Controller
    {
        private readonly Security_firm_projectContext _db;
        private readonly IConfiguration _config;

        public PushController(Security_firm_projectContext db, IConfiguration config)
        {
            _db = db;
            _config = config;
        }

        public sealed class SubscribeBody
        {
            public string? Endpoint { get; set; }
            public string? P256dh { get; set; }
            public string? Auth { get; set; }
        }

        public sealed class StatusBody
        {
            public string? Endpoint { get; set; }
        }

        public sealed class OrdinaryBody
        {
            public bool Enabled { get; set; }
        }

        [HttpPost("/push/subscribe")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Subscribe([FromBody] SubscribeBody? body)
        {
            var me = await MeAsync();
            if (me == null) return Unauthorized();
            if (!CanSubscribe(me)) return StatusCode(StatusCodes.Status403Forbidden);
            if (me.OrganizationId is not int org || org <= 0) return StatusCode(StatusCodes.Status403Forbidden);
            var endpoint = (body?.Endpoint ?? "").Trim();
            var p256dh = (body?.P256dh ?? "").Trim();
            var auth = (body?.Auth ?? "").Trim();
            if (endpoint.Length < 10 || endpoint.Length > 800 || !endpoint.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return BadRequest();
            if (p256dh.Length < 8 || p256dh.Length > 200 || auth.Length < 4 || auth.Length > 200)
                return BadRequest();

            var row = await _db.PushSubscriptions.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.Endpoint == endpoint);
            if (row == null)
            {
                _db.PushSubscriptions.Add(new PushSubscription
                {
                    UserId = me.Id,
                    OrganizationId = org,
                    Endpoint = endpoint,
                    P256dh = p256dh,
                    Auth = auth
                });
            }
            else
            {
                row.UserId = me.Id;
                row.OrganizationId = org;
                row.P256dh = p256dh;
                row.Auth = auth;
            }
            await _db.SaveChangesAsync();
            return Json(new { ok = true, ordinary = me.OrdinaryPush });
        }

        [HttpPost("/push/status")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Status([FromBody] StatusBody? body)
        {
            var me = await MeAsync();
            if (me == null) return Unauthorized();
            var mine = false;
            var endpoint = (body?.Endpoint ?? "").Trim();
            if (endpoint.Length > 0 && me.OrganizationId is int org && org > 0)
            {
                mine = await _db.PushSubscriptions.AnyAsync(s =>
                    s.UserId == me.Id && s.OrganizationId == org && s.Endpoint == endpoint);
            }
            return Json(new
            {
                ordinary = me.OrdinaryPush,
                mine,
                configured = !string.IsNullOrWhiteSpace(_config["WebPush:PublicKey"])
            });
        }

        [HttpPost("/push/ordinary")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Ordinary([FromBody] OrdinaryBody? body)
        {
            var me = await MeAsync();
            if (me == null) return Unauthorized();
            if (!CanOrdinary(me)) return StatusCode(StatusCodes.Status403Forbidden);
            me.OrdinaryPush = body?.Enabled == true;
            await _db.SaveChangesAsync();
            return Json(new { ordinary = me.OrdinaryPush });
        }

        private static bool CanSubscribe(User me) =>
            me.Role is "Guard" or "Supervisor" or "Admin" or "OpsAdmin" or "Office";

        private static bool CanOrdinary(User me) =>
            me.Role is "Guard" or "Supervisor" or "Admin" or "OpsAdmin";

        private async Task<User?> MeAsync()
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
            return await _db.Users.FirstOrDefaultAsync(u => u.Id == id);
        }
    }
}
