using Epoch.Core;
using Microsoft.Extensions.DependencyInjection;

namespace Epoch.PostgreSQL;

public static class EpochPostgresExtensions
{
    public static IServiceCollection AddEpochPostgres(this IServiceCollection services)
    {
        services.AddScoped<IStateChangeStore, PostgresStateChangeStore>();
        services.AddScoped<IRequestTraceStore, PostgresRequestTraceStore>();
        return services;
    }
}
