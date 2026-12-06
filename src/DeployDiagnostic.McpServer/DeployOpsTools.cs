using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using ModelContextProtocol.Server;

[McpServerToolType]
public sealed class DeployOpsTools(IHttpClientFactory httpClientFactory, IConfiguration config)
{
    private string RunbooksDir => Path.GetFullPath(config["runbooks"] ?? "runbooks");
    private string ReportsDir => Path.GetFullPath(config["reports"] ?? "reports");

    [McpServerTool(Name = "check_service_health")]
    [Description("Checks if a live deployment URL is reachable and returning valid content (e.g., a React SPA HTML page or API health response).")]
    public async Task<string> CheckServiceHealth(
        [Description("Full URL to check, e.g. 'https://my-app.azurestaticapps.net'")] string url,
        [Description("Optional expected text/marker in the response body (e.g. app title or JSON key)")] string? expectedContent = null,
        CancellationToken ct = default)
    {
        using var client = httpClientFactory.CreateClient("HealthCheck");
        var sw = Stopwatch.StartNew();

        try
        {
            using var response = await client.GetAsync(url, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            sw.Stop();

            var contentType = response.Content.Headers.ContentType?.MediaType ?? "unknown";
            var isHtml = contentType.Contains("html", StringComparison.OrdinalIgnoreCase);

            // Basic content validity checks
            var issues = new List<string>();
            if (!response.IsSuccessStatusCode)
                issues.Add($"Non-success HTTP status {(int) response.StatusCode}");

            if (string.IsNullOrWhiteSpace(body))
                issues.Add("Response body is empty");

            if (isHtml)
            {
                if (!body.Contains("<html", StringComparison.OrdinalIgnoreCase) &&
                    !body.Contains("<!doctype html", StringComparison.OrdinalIgnoreCase))
                {
                    issues.Add("HTML content-type returned without valid HTML document structure");
                }

                // Detect Azure Static Web Apps default un-deployed placeholder page
                if (body.Contains("Your Azure Static Web App is live", StringComparison.OrdinalIgnoreCase))
                {
                    issues.Add("Serving Azure SWA default placeholder page instead of the React app");
                }
            }

            if (!string.IsNullOrWhiteSpace(expectedContent) &&
                !body.Contains(expectedContent, StringComparison.OrdinalIgnoreCase))
            {
                issues.Add($"Expected content '{expectedContent}' not found in response");
            }

            var titleMatch = isHtml
                ? Regex.Match(body, @"<title>\s*(.*?)\s*</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)
                : Match.Empty;
            var pageTitle = titleMatch.Success ? titleMatch.Groups[1].Value.Trim() : "N/A";

            var verdict = issues.Count == 0 ? "HEALTHY" : "UNHEALTHY";

            return $"""
                Verdict: {verdict}
                URL: {url}
                HTTP Status: {(int) response.StatusCode} {response.ReasonPhrase}
                Latency: {sw.ElapsedMilliseconds}ms
                Content-Type: {contentType}
                Body Length: {body.Length} chars
                HTML Title: {pageTitle}
                Issues: {(issues.Count == 0 ? "None" : string.Join("; ", issues))}
                """;
        }
        catch (Exception ex)
        {
            sw.Stop();
            return $"Verdict: UNHEALTHY\nURL: {url}\nLatency: {sw.ElapsedMilliseconds}ms\nError: {ex.Message}";
        }
    }

    [McpServerTool(Name = "search_runbooks")]
    [Description("Searches internal Markdown runbooks for known deployment errors and fix steps.")]
    public string SearchRunbooks(
        [Description("Keyword or error snippet from the CI/CD log, e.g. 'output_location', '401', 'npm ci'")] string keyword,
        [Description("Optional stack/category folder name, e.g. 'react-swa' or 'dotnet'")] string? category = null)
    {
        if (!Directory.Exists(RunbooksDir))
            return $"Runbooks directory not found at '{RunbooksDir}'.";

        var searchDirs = new List<string>();
        var commonDir = Path.Combine(RunbooksDir, "common");
        if (Directory.Exists(commonDir))
            searchDirs.Add(commonDir);

        if (!string.IsNullOrWhiteSpace(category))
        {
            var catDir = Path.Combine(RunbooksDir, category);
            if (Directory.Exists(catDir))
                searchDirs.Add(catDir);
        }
        else
        {
            // Fallback: search all runbooks if no category specified
            searchDirs.Add(RunbooksDir);
        }

        var files = searchDirs
            .SelectMany(d => Directory.EnumerateFiles(d, "*.md", SearchOption.AllDirectories))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        var matches = new List<string>();
        foreach (var file in files)
        {
            var content = File.ReadAllText(file);
            if (content.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                var relPath = Path.GetRelativePath(RunbooksDir, file);
                matches.Add($"### {relPath}\n{content}");
            }
        }

        return matches.Count > 0
            ? string.Join("\n\n---\n\n", matches)
            : $"No runbook entries matched '{keyword}' (category: {category ?? "all"}).";
    }

    [McpServerTool(Name = "save_incident_report")]
    [Description("Saves a Markdown root-cause analysis and fix plan report to the local reports folder.")]
    public async Task<string> SaveIncidentReport(
        [Description("Short kebab-case slug for the filename, e.g. 'react-swa-deploy-failure'")] string slug,
        [Description("Full Markdown content of the RCA and fix plan")] string markdownContent,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(ReportsDir);
        var safeSlug = string.Concat(slug.Where(c => char.IsLetterOrDigit(c) || c == '-'));
        if (string.IsNullOrWhiteSpace(safeSlug)) safeSlug = "incident-report";

        var fileName = $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{safeSlug}.md";
        var fullPath = Path.Combine(ReportsDir, fileName);

        await File.WriteAllTextAsync(fullPath, markdownContent, ct);
        return $"Report saved to: {fullPath}";
    }
}