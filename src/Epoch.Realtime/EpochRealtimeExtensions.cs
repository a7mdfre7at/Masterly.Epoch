using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Epoch.Realtime;

public static class EpochRealtimeExtensions
{
    public static IServiceCollection AddEpochRealtime(this IServiceCollection services)
    {
        services.AddSignalR();
        services.AddSingleton<EpochRealtimeBroadcaster>();
        return services;
    }

    public static IEndpointRouteBuilder MapEpochHub(this IEndpointRouteBuilder endpoints, string path = "/epoch/hub")
    {
        endpoints.MapHub<EpochHub>(path);
        return endpoints;
    }
}
