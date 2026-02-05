using Microsoft.Extensions.DependencyInjection;

namespace Epoch.Core;

public static class EpochServiceExtensions
{
    public static IServiceCollection AddEpochCore(this IServiceCollection services, Action<EpochOptions> configure)
    {
        EpochOptions options = new();
        configure(options);
        services.AddSingleton(options);
        services.AddScoped<HttpEpochContext>();
        services.AddScoped<IEpochContext>(sp => sp.GetRequiredService<HttpEpochContext>());
        services.AddScoped<TimeTravelQueryEngine>();
        services.AddScoped<ReplayEngine>();
        services.AddScoped<AnomalyDetector>();
        services.AddScoped<StateMachineInferenceEngine>();
        services.AddScoped<EnvironmentSnapshotEngine>();
        services.AddScoped<SnapshotExporter>();
        services.AddSingleton<RedactionEngine>();
        services.AddSingleton<AlertPipeline>();
        services.AddHttpClient("epoch-replay");
        services.AddHttpClient("epoch-alerts");
        return services;
    }
}
