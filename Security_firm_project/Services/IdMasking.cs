using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Html;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Masks ID / passport numbers for display. Storage is unchanged; only admins can reveal the
    /// full value, through POST /Admin/RevealId (audited).
    /// </summary>
    public static class IdMasking
    {
        /// <summary>
        /// Keeps the first 2 and last 2 characters and replaces each hidden character with '*':
        /// 12345678 -> 12****78, A1234567 -> A1****67, 98765 -> 98*65. Values shorter than 5 are fully masked.
        /// Null/blank returns an empty string.
        /// </summary>
        public static string Mask(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            var v = value.Trim();
            if (v.Length < 5) return new string('*', v.Length);
            return v.Substring(0, 2) + new string('*', v.Length - 4) + v.Substring(v.Length - 2);
        }

        /// <summary>
        /// Renders the masked value. When <paramref name="canReveal"/> is true (admins only) an eye button is added;
        /// it carries only the record kind and id, never the value.
        /// </summary>
        public static IHtmlContent Display(string? value, string kind, int recordId, bool canReveal, string empty = "-")
        {
            var masked = Mask(value);
            if (masked.Length == 0) return new HtmlString(HtmlEncoder.Default.Encode(empty));
            var enc = HtmlEncoder.Default;
            var html = $"<span class=\"masked-id\" data-kind=\"{enc.Encode(kind)}\" data-id=\"{recordId}\">" +
                       $"<span class=\"masked-id-value font-monospace\" data-masked=\"{enc.Encode(masked)}\">{enc.Encode(masked)}</span>";
            if (canReveal)
                html += "<button type=\"button\" class=\"btn btn-link btn-sm p-0 ms-1 align-baseline masked-id-reveal\" " +
                        "title=\"Show full ID\" aria-label=\"Show full ID\" aria-pressed=\"false\"><i class=\"bi bi-eye\"></i></button>";
            return new HtmlString(html + "</span>");
        }
    }
}