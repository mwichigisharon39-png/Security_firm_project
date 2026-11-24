using System.Net;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>Builds the "you have a visitor" email sent to a host through the existing IEmailSender.</summary>
    public static class VisitorHostNotifier
    {
        public static string Subject(Visitor v) =>
            $"Visitor for you at {v.Property?.Name ?? "the gate"}: {v.VisitorName}";

        public static string Body(Visitor v, string? orgName = null)
        {
            static string E(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);
            var rows = new List<(string, string?)>
            {
                ("Visitor", v.VisitorName),
                ("Company", v.Company),
                ("Purpose", v.Purpose),
                ("Arrived", $"{v.TimeIn:ddd dd MMM yyyy, HH:mm} ({KenyaTime.Label}, Africa/Nairobi)"),
                ("Gate / property", string.IsNullOrWhiteSpace(v.Property?.Address) ? v.Property?.Name : $"{v.Property!.Name} ({v.Property.Address})"),
            };
            var table = string.Concat(rows.Where(r => !string.IsNullOrWhiteSpace(r.Item2)).Select(r =>
                $"<tr><td style=\"padding:4px 12px 4px 0;color:#555\"><b>{E(r.Item1)}</b></td><td style=\"padding:4px 0\">{E(r.Item2)}</td></tr>"));
            return $@"<div style=""font-family:Segoe UI,Arial,sans-serif;font-size:14px;color:#222"">
<p>Hello {E(v.HostName)},</p>
<p>A visitor has arrived to see you and is checked in at the gate.</p>
<table style=""border-collapse:collapse"">{table}</table>
<p style=""color:#777;font-size:12px;margin-top:16px"">If you were not expecting this visitor, please contact the gate.<br/>Sent by {E(string.IsNullOrWhiteSpace(orgName) ? "NanoSec" : orgName)} security visitor log.</p>
</div>";
        }
    }
}
