var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

int attempts = 0;

app.MapGet("/shipping/quote", async Task<IResult> (
    string? scenario, CancellationToken ct
) =>
{
    if (scenario == "down")
    {
        app.Logger.LogWarning("Shipping service mati");
        return Results.StatusCode(503);
    }

    if (scenario == "transient")
    {
        var currentAttempt = Interlocked.Increment(ref attempts);

        app.Logger.LogInformation("Shipping Attempt {Attempt}", currentAttempt);

        if (currentAttempt <= 2)
        {
            return Results.StatusCode(503);
        }
    }

    if (scenario == "slow")
    {
        await Task.Delay(TimeSpan.FromSeconds(10), ct);
    }

    return Results.Ok(new
    {
        courier = "Koda Express",
        service = "Regular",
        cost = 15_000,
        estimatedDays = 2
    });
});

app.Run();
