using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Security_firm_project.Data;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN7: turns the rows of an existing CSV export into a clean PDF (org name, title, date range, generated time in EAT,
    /// a table with repeating headers, landscape for wide reports). Every PDF endpoint reuses its CSV endpoint's data,
    /// so filters and rows match the CSV exactly. QuestPDF Community licence (free, no key, no activation).
    /// </summary>
    public static class ReportPdf
    {
        static ReportPdf()
        {
            QuestPDF.Settings.License = LicenseType.Community;
        }

        /// <summary>Organisation display name for the PDF header: the OrganizationName claim, else the org row.</summary>
        public static async Task<string> OrgNameAsync(Security_firm_projectContext db, ClaimsPrincipal? user)
        {
            var claim = user?.FindFirst("OrganizationName")?.Value;
            if (!string.IsNullOrWhiteSpace(claim)) return claim;
            if (int.TryParse(user?.FindFirst("OrganizationId")?.Value, out var id) && id > 0)
            {
                var name = await db.Organizations.IgnoreQueryFilters().AsNoTracking().Where(o => o.Id == id).Select(o => o.Name).FirstOrDefaultAsync();
                if (!string.IsNullOrWhiteSpace(name)) return name;
            }
            return "";
        }

        public static string Range(DateTime? from, DateTime? to)
        {
            if (from == null && to == null) return "All dates";
            if (from != null && to != null && from.Value.Date == to.Value.Date) return from.Value.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
            return $"{from?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) ?? "start"} – {to?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) ?? "today"}";
        }

        /// <summary>
        /// Wraps a CSV endpoint's result: a CSV file becomes the PDF (same rows); anything else (redirect, 403, 404) passes through.
        /// When <paramref name="range"/> is null it is read from a yyyyMMdd-yyyyMMdd pair in the CSV file name.
        /// </summary>
        public static IActionResult FromCsvResult(IActionResult csvResult, string org, string title, string? range = null)
        {
            if (csvResult is not FileContentResult f) return csvResult;
            var name = string.IsNullOrEmpty(f.FileDownloadName) ? "report.csv" : f.FileDownloadName;
            if (range == null)
            {
                var m = Regex.Match(name, @"(\d{8})-(\d{8})");
                range = m.Success
                    ? Range(DateTime.ParseExact(m.Groups[1].Value, "yyyyMMdd", CultureInfo.InvariantCulture), DateTime.ParseExact(m.Groups[2].Value, "yyyyMMdd", CultureInfo.InvariantCulture))
                    : "";
            }
            var pdf = Render(org, title, range, ParseCsv(Encoding.UTF8.GetString(f.FileContents)));
            return new FileContentResult(pdf, "application/pdf") { FileDownloadName = Path.ChangeExtension(name, ".pdf") };
        }

        public static FileContentResult FromCsvText(string csv, string fileName, string org, string title, string? range) =>
            (FileContentResult)FromCsvResult(new FileContentResult(Encoding.UTF8.GetBytes(csv), "text/csv") { FileDownloadName = fileName }, org, title, range);

        /// <summary>RFC 4180 parser (quotes, doubled quotes, embedded commas/newlines). Undoes the CSV formula guard (leading ').</summary>
        public static List<string[]> ParseCsv(string text)
        {
            var rows = new List<string[]>();
            if (string.IsNullOrEmpty(text)) return rows;
            if (text[0] == '\uFEFF') text = text[1..];
            var row = new List<string>(); var cell = new StringBuilder(); var inQ = false;
            void EndCell() { var v = cell.ToString(); if (v.Length > 1 && v[0] == '\'' && "=+-@\t\r".IndexOf(v[1]) >= 0) v = v[1..]; row.Add(v); cell.Clear(); }
            void EndRow() { EndCell(); if (!(row.Count == 1 && row[0].Length == 0)) rows.Add(row.ToArray()); row = new List<string>(); }
            for (var i = 0; i < text.Length; i++)
            {
                var ch = text[i];
                if (inQ)
                {
                    if (ch == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; } else inQ = false; }
                    else cell.Append(ch);
                }
                else if (ch == '"') inQ = true;
                else if (ch == ',') EndCell();
                else if (ch == '\r') { if (i + 1 < text.Length && text[i + 1] == '\n') i++; EndRow(); }
                else if (ch == '\n') EndRow();
                else cell.Append(ch);
            }
            if (cell.Length > 0 || row.Count > 0) EndRow();
            return rows;
        }

        /// <summary>First row = headers. Portrait up to 6 columns, A4 landscape up to 15, A3 landscape beyond.</summary>
        public static byte[] Render(string org, string title, string? range, List<string[]> table)
        {
            var headers = table.Count > 0 ? table[0] : Array.Empty<string>();
            var data = table.Skip(1).ToList();
            var cols = Math.Max(1, headers.Length);
            var size = cols <= 6 ? PageSizes.A4 : cols <= 15 ? PageSizes.A4.Landscape() : PageSizes.A3.Landscape();
            var font = cols <= 6 ? 9f : cols <= 10 ? 8f : 7f;
            var generated = KenyaTime.Now().ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture) + " EAT";
            var accent = "#1f3a5f";
            // Column weights from the content: long text columns (notes, descriptions) get more room, short codes less.
            var widths = Enumerable.Range(0, cols).Select(i =>
            {
                var head = i < headers.Length ? headers[i] : "";
                var longestWord = head.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Length).DefaultIfEmpty(1).Max();
                var avg = data.Count == 0 ? head.Length : data.Average(r => i < r.Length ? Math.Min(r[i].Length, 120) : 0);
                return (float)Math.Clamp(Math.Max(longestWord, avg), 4, 40);
            }).ToArray();

            return Document.Create(doc =>
            {
                doc.Page(page =>
                {
                    page.Size(size);
                    page.Margin(24);
                    page.DefaultTextStyle(t => t.FontSize(font).FontColor("#1b1f24"));
                    page.Header().PaddingBottom(8).Column(h =>
                    {
                        if (!string.IsNullOrWhiteSpace(org)) h.Item().Text(org).FontSize(14).Bold().FontColor(accent);
                        h.Item().Text(title).FontSize(12).SemiBold();
                        h.Item().Text(t =>
                        {
                            if (!string.IsNullOrWhiteSpace(range)) { t.Span(range); t.Span("   ·   "); }
                            t.Span($"Generated {generated}");
                            t.Span($"   ·   {data.Count} row{(data.Count == 1 ? "" : "s")}");
                        });
                        h.Item().PaddingTop(4).LineHorizontal(1).LineColor(accent);
                    });
                    page.Content().Table(tbl =>
                    {
                        tbl.ColumnsDefinition(c => { foreach (var w in widths) c.RelativeColumn(w); });
                        tbl.Header(hd =>
                        {
                            foreach (var htxt in headers)
                                hd.Cell().Background("#e8eef5").BorderBottom(1).BorderColor("#9fb3c8").Padding(3).Text(htxt).SemiBold();
                        });
                        if (data.Count == 0)
                            tbl.Cell().ColumnSpan((uint)cols).Padding(6).Text("No rows for these filters.").Italic().FontColor("#666666");
                        for (var r = 0; r < data.Count; r++)
                        {
                            var bg = r % 2 == 1 ? "#f6f8fa" : "#ffffff";
                            for (var i = 0; i < cols; i++)
                                tbl.Cell().Background(bg).BorderBottom(0.5f).BorderColor("#dde3ea").Padding(3).Text(i < data[r].Length ? data[r][i] : "");
                        }
                    });
                    page.Footer().AlignRight().Text(t =>
                    {
                        t.DefaultTextStyle(s => s.FontSize(7).FontColor("#666666"));
                        t.Span("Page "); t.CurrentPageNumber(); t.Span(" of "); t.TotalPages();
                    });
                });
            }).GeneratePdf();
        }
    }
}
