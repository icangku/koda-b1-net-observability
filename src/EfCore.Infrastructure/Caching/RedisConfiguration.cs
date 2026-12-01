using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EfCore.Infrastructure.Caching;

public static class RedisConfiguration
{
  public static IServiceCollection AddRedisCache(this IServiceCollection services, IConfiguration configuration)
  {
    var connectionString = configuration.GetConnectionString("Redis");

    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException("Connection string 'Redis' tidak ditemukan di konfigurasi.");
    }

    services.AddStackExchangeRedisCache(options =>
    {
        options.Configuration = connectionString;
        options.InstanceName = configuration["RedisSettings:InstanceName"] ?? "EfCoreApp_";
    });

    return services;
  }
}
