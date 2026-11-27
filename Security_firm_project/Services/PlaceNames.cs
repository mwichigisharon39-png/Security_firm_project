namespace Security_firm_project.Services
{
    /// <summary>Display names for regions and zones: required, trimmed, and not a placeholder.</summary>
    public static class PlaceNames
    {
        public static string? Validate(string? raw, string what = "Name")
        {
            var name = (raw ?? "").Trim();
            if (name.Length < 2) return $"{what} must be at least 2 characters.";
            if (name.Length > 80) return $"{what} must be at most 80 characters.";
            if (name.Equals("Unassigned", StringComparison.OrdinalIgnoreCase)
                || name.Equals("n/a", StringComparison.OrdinalIgnoreCase)
                || name.Equals("null", StringComparison.OrdinalIgnoreCase))
                return $"{what} is not a valid place name.";
            return null;
        }
    }
}
