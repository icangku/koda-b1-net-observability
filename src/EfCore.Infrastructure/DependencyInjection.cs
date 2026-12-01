using EfCore.Application.Abstractions.Persistence;
using EfCore.Application.Common.Interfaces;
using EfCore.Application.Services;
using EfCore.Infrastructure.Caching;
using EfCore.Infrastructure.Identity;
using EfCore.Infrastructure.Persistence;
using EfCore.Infrastructure.Repositories;
using EfCore.Infrastructure.Seeding;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EfCore.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default") ?? throw new InvalidOperationException("Connection string Default belum dikonfigurasi");

        services.AddDbContext<AppDbContext>(option =>
        {
            option.UseSqlServer(connectionString)
             .UseSeeding((context, _) =>
             {
                 ProductSeedData.Seed(context);
                 CategorySeedData.Seed(context);
                 OrderSeedData.Seed(context);
             })
             .UseAsyncSeeding(async (context, _, ct) =>
             {
                 await ProductSeedData.SeedAsync(context, ct);
                 await CategorySeedData.SeedAsync(context, ct);
                 await OrderSeedData.SeedAsync(context, ct);
             });
        });

        services.AddScoped<IProductRepository, EfProductRepository>();
        services.AddScoped<IOrderRepository, EfOrderRepository>();
        services.AddScoped<ICategoryRepository, EfCategoryRepository>();
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();

        services.AddIdentityCore<AppUser>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.Password.RequiredLength = 8;
            options.Password.RequireDigit = true;
            options.Password.RequireLowercase = true;
            options.Password.RequireUppercase = true;
            options.Password.RequireNonAlphanumeric = true;
            options.Password.RequiredUniqueChars = 4;

            options.SignIn.RequireConfirmedEmail = false;
        }).AddRoles<IdentityRole<Guid>>()
        .AddEntityFrameworkStores<AppDbContext>();
        services.AddScoped<IAuthService, IdentityAuthService>();
				services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
				services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddScoped<IRefreshTokenService, RefreshTokenService>();
        
        // services.AddDistributedMemoryCache();
        services.AddRedisCache(configuration);

        return services;
    }
}