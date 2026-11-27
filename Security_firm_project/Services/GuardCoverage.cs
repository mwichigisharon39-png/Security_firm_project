using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>Allowed range for the per-site day/night guards-required numbers.</summary>
    public static class GuardCoverage
    {
        public const int MinGuards = 1;
        public const int MaxGuards = 50;



        public static int Clamp(int v) => v < MinGuards ? MinGuards : v > MaxGuards ? MaxGuards : v;
    }
}
