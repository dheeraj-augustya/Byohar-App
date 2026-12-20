
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;

namespace Byohar.Application.Extensions
{
    public static class ServiceCollectionExtensions
    {
        public static IServiceCollection AddApplicationLayer(this IServiceCollection services)
        {
            services.AddAutoMapper(cfg => { }, Assembly.GetExecutingAssembly());
            services.AddMediatR(cfg =>
            {
                cfg.RegisterServicesFromAssembly(Assembly.GetExecutingAssembly());
                // Per-wedding cache for queries marked ITenantCachedQuery (Redis or memory).
                cfg.AddOpenBehavior(typeof(Behaviours.TenantCachingBehavior<,>));
            });
            return services;
        }
    }
}
