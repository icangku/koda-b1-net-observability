using Microsoft.Extensions.Caching.Distributed;

namespace EfCore.Endpoints;

public static class AppEndpoints
{
  public static IEndpointRouteBuilder MapAppEndpoints(this IEndpointRouteBuilder app)
    {
        // Opsional: Gunakan MapGroup agar URL lebih rapi dan terstruktur
        var v1Group = app.MapGroup("/api/v1/");

        v1Group.MapGet("/api/dev/redis-test", async (
            IDistributedCache cache,
            CancellationToken ct) =>
        {
            const string key = "connection-test";
            const string message = "Redis connection successful";

            await cache.SetStringAsync(
                key,
                message,
                new DistributedCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow =
                        TimeSpan.FromMinutes(5)
                },
                ct);

            var result = await cache.GetStringAsync(key, ct);

            if (result != message)
            {
                return Results.Problem(
                    statusCode: 503,
                    detail: "Redis verification failed.");
            }

            return Results.Ok(new
            {
                status = "Connected",
                key,
                value = result
            });
        });

      return app;
    }
}
