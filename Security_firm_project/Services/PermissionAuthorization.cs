using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Security_firm_project.Services;

namespace Security_firm_project.Services
{
    public sealed class PermissionRequirement : IAuthorizationRequirement
    {
        public PermissionRequirement(string key) => Key = key;
        public string Key { get; }
    }

    public sealed class PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>
    {
        private readonly IPermissionService _permissions;

        public PermissionAuthorizationHandler(IPermissionService permissions)
        {
            _permissions = permissions;
        }

        protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
        {
            if (await _permissions.HasAsync(context.User, requirement.Key))
                context.Succeed(requirement);
        }
    }

    /// <summary>
    /// Fail closed for Office when the key is not granted. Admin and SuperAdmin always pass.
    /// Other roles pass this check so existing [Authorize(Roles=...)] gates remain authoritative.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
    public sealed class HasPermissionAttribute : Attribute, IAsyncAuthorizationFilter
    {
        public HasPermissionAttribute(string key) => Key = key;
        public string Key { get; }

        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            var user = context.HttpContext.User;
            if (user?.Identity?.IsAuthenticated != true)
            {
                context.Result = new ChallengeResult();
                return;
            }
            // Office is fail-closed. Admin / SuperAdmin / OpsAdmin / Supervisor keep their [Authorize(Roles)] gates;
            // a missing permission-grid row must not turn Create User into an error page for supervisors.
            if (user.IsInRole("Admin") || user.IsInRole("SuperAdmin") || user.IsInRole("OpsAdmin") || user.IsInRole("Supervisor"))
                return;
            var svc = context.HttpContext.RequestServices.GetRequiredService<IPermissionService>();
            if (!await svc.HasAsync(user, Key))
                context.Result = new ForbidResult();
        }
    }

    /// <summary>
    /// Maps AdminController actions to a permission key for Office users.
    /// Unmapped actions stay Admin-only. Admin / SuperAdmin always pass.
    /// </summary>
    public sealed class OfficePermissionFilter : IAsyncAuthorizationFilter
    {
        private static readonly Dictionary<string, string?> Map = new(StringComparer.OrdinalIgnoreCase)
        {
            // Landing and notifications: every Office user
            ["Dashboard"] = null,
            ["MarkNotificationRead"] = null,
            ["MarkAllNotificationsRead"] = null,
            ["OpenNotification"] = null,

            ["Index"] = PermissionKeys.UsersCreate,

            ["Regions"] = PermissionKeys.PropertiesManage,
            ["CreateRegion"] = PermissionKeys.PropertiesManage,
            ["EditRegion"] = PermissionKeys.PropertiesManage,
            ["DeleteRegion"] = PermissionKeys.PropertiesManage,
            ["GetRegionsApi"] = PermissionKeys.PropertiesManage,
            ["GetZonesByRegion"] = PermissionKeys.PropertiesManage,
            ["GetPropertiesByZone"] = PermissionKeys.PropertiesManage,
            ["Zones"] = PermissionKeys.PropertiesManage,
            ["GetZones"] = PermissionKeys.PropertiesManage,
            ["CreateZone"] = PermissionKeys.PropertiesManage,
            ["EditZone"] = PermissionKeys.PropertiesManage,
            ["DeleteZone"] = PermissionKeys.PropertiesManage,
            ["AssignPropertyToZone"] = PermissionKeys.PropertiesManage,
            ["AssignSupervisorToZone"] = PermissionKeys.PropertiesManage,
            ["RemoveSupervisorFromZone"] = PermissionKeys.PropertiesManage,
            ["Properties"] = PermissionKeys.PropertiesManage,
            ["AssignPropertySupervisor"] = PermissionKeys.PropertiesManage,

            ["Shifts"] = PermissionKeys.SettingsManage,
            ["SaveShifts"] = PermissionKeys.SettingsManage,
            ["SaveDayShift"] = PermissionKeys.SettingsManage,
            ["SaveDayShiftsBatch"] = PermissionKeys.SettingsManage,
            ["SaveHolidayShiftsBatch"] = PermissionKeys.SettingsManage,
            ["DeleteShiftDefinition"] = PermissionKeys.SettingsManage,
            ["ClearDayShifts"] = PermissionKeys.SettingsManage,
            ["CopyDayShifts"] = PermissionKeys.SettingsManage,
            ["AddHolidayShift"] = PermissionKeys.SettingsManage,
            ["ClearHolidayShifts"] = PermissionKeys.SettingsManage,
            ["AddHoliday"] = PermissionKeys.SettingsManage,
            ["DeleteHoliday"] = PermissionKeys.SettingsManage,

            ["Attendance"] = PermissionKeys.ReportsView,

            ["AddClient"] = PermissionKeys.ClientsManage,
            ["ResendInvite"] = PermissionKeys.ClientsManage,
            ["ResendSetPassword"] = PermissionKeys.ClientsManage,
            ["AddClientManually"] = PermissionKeys.ClientsManage,
            ["Clients"] = PermissionKeys.ClientsManage,

            ["DigitalOB"] = PermissionKeys.ObView,

            ["Supervisors"] = PermissionKeys.UsersCreate,
        };

        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            var user = context.HttpContext.User;
            if (user.IsInRole("Admin") || user.IsInRole("SuperAdmin")) return;
            if (!user.IsInRole("Office")) return;

            var action = context.RouteData.Values["action"]?.ToString() ?? "";
            if (!Map.TryGetValue(action, out var key))
            {
                context.Result = new ForbidResult();
                return;
            }
            if (key == null) return;

            var svc = context.HttpContext.RequestServices.GetRequiredService<IPermissionService>();
            if (!await svc.HasAsync(user, key))
                context.Result = new ForbidResult();
        }
    }
}
