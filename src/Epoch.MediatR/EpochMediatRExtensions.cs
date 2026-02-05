using Microsoft.Extensions.DependencyInjection;

namespace Epoch.MediatR;

public static class EpochMediatRExtensions
{
    public static IServiceCollection AddEpochMediatR(this IServiceCollection services)
    {
        services.AddSingleton<IMediatRTraceStore, InMemoryMediatRTraceStore>();
        services.AddTransient(typeof(global::MediatR.IPipelineBehavior<,>), typeof(EpochMediatRBehavior<,>));
        return services;
    }
}
