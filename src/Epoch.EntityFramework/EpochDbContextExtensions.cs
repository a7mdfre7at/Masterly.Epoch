using Epoch.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Epoch.EntityFramework;

public static class EpochDbContextExtensions
{
    public static DbContextOptionsBuilder AddEpochInterceptor(
        this DbContextOptionsBuilder options, IServiceProvider sp)
    {
        EpochSaveChangesInterceptor interceptor = new(
            sp.GetRequiredService<IStateChangeStore>(),
            sp.GetRequiredService<IEpochContext>());
        options.AddInterceptors(interceptor);
        return options;
    }
}
