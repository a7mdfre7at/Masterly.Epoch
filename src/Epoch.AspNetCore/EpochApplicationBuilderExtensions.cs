using Microsoft.AspNetCore.Builder;

namespace Epoch.AspNetCore;

public static class EpochApplicationBuilderExtensions
{
    public static IApplicationBuilder UseEpochTracing(this IApplicationBuilder app)
        => app.UseMiddleware<EpochTraceMiddleware>();
}
