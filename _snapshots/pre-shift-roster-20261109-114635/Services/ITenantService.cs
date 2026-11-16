using System;
namespace Security_firm_project.Services
{
    public interface ITenantService
    {
        int? CurrentTenantId { get; set; }
        bool IsSuperAdmin { get; set; }
    }
}
