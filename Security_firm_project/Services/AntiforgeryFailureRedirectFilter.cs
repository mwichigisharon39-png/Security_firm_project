using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Core.Infrastructure;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Security_firm_project.Services
{
    /// <summary>
    /// When an antiforgery check fails (stale tab after re-login / app restart, expired form), ASP.NET Core
    /// returns a bare HTTP 400 ("This page isn't working"). For normal browser form posts, log the reason and
    /// send the user back to the page they came from with a message instead. Nothing is saved: the action
    /// never ran. AJAX calls still get 400.
    /// </summary>
    public sealed class AntiforgeryFailureRedirectFilter : IAlwaysRunResultFilter
    {
        private readonly ILogger<AntiforgeryFailureRedirectFilter> _log;
        private readonly ITempDataDictionaryFactory _tempData;
        public AntiforgeryFailureRedirectFilter(ILogger<AntiforgeryFailureRedirectFilter> log, ITempDataDictionaryFactory tempData)
        { _log = log; _tempData = tempData; }

        public void OnResultExecuting(ResultExecutingContext context)
        {
            if (context.Result is not IAntiforgeryValidationFailedResult) return;
            var req = context.HttpContext.Request;
            _log.LogWarning("Antiforgery validation failed for {Method} {Path}{Query} (user {User}). Redirecting back instead of 400.",
                req.Method, req.Path, req.QueryString, context.HttpContext.User.Identity?.Name ?? "(anonymous)");
            if (string.Equals(req.Headers["X-Requested-With"], "XMLHttpRequest", StringComparison.Ordinal)) return;

            var td = _tempData.GetTempData(context.HttpContext);
            const string msg = "Your form had expired (page was open before sign-in or an app restart). Nothing was saved - please try again.";
            td["Error"] = msg;
            td["StatusMessage"] = msg;
            td["IsSuccess"] = false;

            string target = req.PathBase + req.Path + req.QueryString;
            var referer = req.Headers.Referer.ToString();
            if (Uri.TryCreate(referer, UriKind.Absolute, out var r) && string.Equals(r.Authority, req.Host.Value, StringComparison.OrdinalIgnoreCase))
                target = r.PathAndQuery;
            else if (req.Query.ContainsKey("handler"))
                target = req.PathBase + req.Path;
            context.Result = new LocalRedirectResult(target.StartsWith('/') ? target : "/");
        }

        public void OnResultExecuted(ResultExecutedContext context) { }
    }
}