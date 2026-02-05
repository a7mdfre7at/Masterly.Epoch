using Microsoft.Extensions.DependencyInjection;

namespace Epoch.OpenTelemetry;

public static class EpochOtelExtensions
{
    public static IServiceCollection AddEpochOpenTelemetry(this IServiceCollection services)
    {
        services.AddScoped<InstrumentedTimeTravelQueryEngine>();
        return services;
    }
}
