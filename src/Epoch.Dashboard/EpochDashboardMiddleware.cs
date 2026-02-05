using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Epoch.Dashboard;

/// <summary>
/// Serves the embedded Epoch dashboard at a configurable path.
/// Works like Swagger UI or Hangfire Dashboard — zero configuration,
/// just call UseEpochDashboard() and browse to /epoch.
/// </summary>
public static class EpochDashboardExtensions
{
    public static IApplicationBuilder UseEpochDashboard(
        this IApplicationBuilder app, string path = "/epoch")
    {
        app.Map(path, dashboardApp =>
        {
            dashboardApp.Run(async context =>
            {
                context.Response.ContentType = "text/html; charset=utf-8";

                Assembly assembly = typeof(EpochDashboardExtensions).Assembly;
                string resourceName = "Epoch.Dashboard.wwwroot.epoch-dashboard.html";

                await using Stream? stream = assembly.GetManifestResourceStream(resourceName);
                if (stream is not null)
                {
                    await stream.CopyToAsync(context.Response.Body);
                }
                else
                {
                    // Fallback: try reading from disk (development scenario)
                    string? assemblyDir = Path.GetDirectoryName(assembly.Location);
                    if (assemblyDir is not null)
                    {
                        string filePath = Path.Combine(assemblyDir, "wwwroot", "epoch-dashboard.html");
                        if (File.Exists(filePath))
                        {
                            await context.Response.SendFileAsync(filePath);
                            return;
                        }
                    }

                    context.Response.StatusCode = 404;
                    await context.Response.WriteAsync("Epoch Dashboard resource not found.");
                }
            });
        });

        return app;
    }
}
