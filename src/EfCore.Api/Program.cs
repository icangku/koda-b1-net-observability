using System.IdentityModel.Tokens.Jwt;
using System.Threading.RateLimiting;
using EfCore.Api.Middlewares;
using EfCore.Application.Common.Interfaces;
using EfCore.Application.Security;
using EfCore.Application.Services;
using EfCore.Infrastructure;
using EfCore.Infrastructure.Identity;
using EfCore.Infrastructure.Persistence;
using EfCore.Infrastructure.Repositories;
using EfCore.Infrastructure.Seeding;
using EfCore.Middlewares;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.IdentityModel.Tokens;
using Polly.CircuitBreaker;
using Polly.Timeout;
using EfCore.Endpoints;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails(options =>
	{
		options.CustomizeProblemDetails = context =>
		context.ProblemDetails.Extensions["correlationId"] = context.HttpContext.TraceIdentifier;
	}
);
builder.Services.AddHealthChecks()
.AddDbContextCheck<AppDbContext>(
		name: "sql-server",
		tags: new[] { "ready" }
);
builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddScoped<
    IProductService,
    ProductService>();

builder.Services.AddScoped<
    IOrderService,
    OrderService>();

builder.Services.AddScoped<ICategoryService, CategoryService>();

var JwtOption = builder.Configuration
    .GetSection(JwtOptions.SectionName).Get<JwtOptions>() ??  throw new InvalidOperationException("Jwt not available");

if(string.IsNullOrWhiteSpace(JwtOption.Issuer)) throw new InvalidOperationException("Jwt: Issuer must present");
if(string.IsNullOrWhiteSpace(JwtOption.Audience)) throw new InvalidOperationException("Jwt: Audience must present");
if(JwtOption.AccessTokenMinutes is < 1 or > 60) throw new InvalidOperationException("Jwt: Minutes must between 1 to 60");

byte[] signingKeyBytes;

try
{
	signingKeyBytes = Convert.FromBase64String(JwtOption.SigningKeyBase64);
}
catch (FormatException e)
{
	throw new InvalidOperationException("Jwt: SigningKeyBase64 not using Base64 format");
}

if(signingKeyBytes.Length < 32) throw new InvalidOperationException("JWT signing key minimal 32");

var allowedOrigins = builder.Configuration
    .GetSection("Cors:AllowedOrigins")
    .Get<string[]>() ?? [];

builder.Services.AddCors(option =>
{
   option.AddPolicy("ReactClient", policy =>
   {
      policy.WithOrigins(allowedOrigins)
      .AllowAnyHeader()
      .AllowAnyMethod()
			.WithExposedHeaders(CorrelationIdMiddleware.HeaderName)
      .AllowCredentials();
   });
});


builder.Services.AddRateLimiter(option =>
{
    option.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    option.AddConcurrencyLimiter("category-writes", limiter =>
    {
        limiter.PermitLimit = 8;
        limiter.QueueLimit = 0;
    });

    // Untuk Login

    option.AddPolicy("auth-login", context =>
    {
      var ip = context.Connection.RemoteIpAddress?.ToString() ?? "null";
      return RateLimitPartition
        .GetFixedWindowLimiter(
          partitionKey: $"login: {ip}",
          factory: _ => new FixedWindowRateLimiterOptions
          {
            PermitLimit = 5,
            Window = TimeSpan.FromMinutes(3),
            QueueLimit = 0,
            AutoReplenishment = true
          }
        );
    });

    option.AddPolicy("auth-register", context =>
    {
      var ip = context.Connection.RemoteIpAddress?.ToString() ?? "null";
      return RateLimitPartition
        .GetFixedWindowLimiter(
          partitionKey: $"register: {ip}",
          factory: _ => new FixedWindowRateLimiterOptions
          {
            PermitLimit = 5,
            Window = TimeSpan.FromMinutes(3),
            QueueLimit = 0,
            AutoReplenishment = true
          }
        );
    });

    option.AddPolicy("auth-refresh", context =>
    {
      var ip = context.Connection.RemoteIpAddress?.ToString() ?? "null";
      return RateLimitPartition
        .GetFixedWindowLimiter(
          partitionKey: $"refresh: {ip}",
          factory: _ => new FixedWindowRateLimiterOptions
          {
            PermitLimit = 5,
            Window = TimeSpan.FromMinutes(3),
            QueueLimit = 0,
            AutoReplenishment = true
          }
        );
    });

    option.AddFixedWindowLimiter("LoginLimiter", limiter =>
    {
        limiter.PermitLimit = 3;
        limiter.Window = TimeSpan.FromMinutes(3);
        limiter.QueueLimit = 0;
    });
});

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
	.AddJwtBearer(option =>
	{
		option.MapInboundClaims = false;
		option.IncludeErrorDetails = false;
		option.TokenValidationParameters = new TokenValidationParameters
		{
			ValidateIssuer = true,
			ValidIssuer = JwtOption.Issuer,
			ValidateAudience = true,
			ValidAudience = JwtOption.Audience,
			ValidateIssuerSigningKey = true, 
			IssuerSigningKey = new SymmetricSecurityKey(signingKeyBytes),
			RequireSignedTokens = true,
			ValidAlgorithms = [
				SecurityAlgorithms.HmacSha256
			],
			ValidateLifetime = true, 
			RequireExpirationTime = true,
			ClockSkew = TimeSpan.Zero,
			NameClaimType = JwtRegisteredClaimNames.Sub,
			RoleClaimType = "role"
		};
});

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(AppPolicies.CanManageCategory, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireRole(AppRoles.Admin);
    });

    options.AddPolicy(AppPolicies.CanManageProduct, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireRole(AppRoles.Admin);
    });
});

// Resilience Pattern
if (builder.Environment.IsDevelopment())
{
    builder.Services
        .AddHttpClient("Shipping", client =>
        {
            var baseUrl = builder.Configuration["ExternalServices:Shipping:BaseUrl"];

            client.BaseAddress = new Uri(
                baseUrl ?? throw new InvalidOperationException("Shipping baseUrl belum tersedia"));
            client.Timeout = Timeout.InfiniteTimeSpan;
        })
        .AddStandardResilienceHandler(option =>
        {
            // Timeout
            option.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(12);

            // Retry
            option.AttemptTimeout.Timeout = TimeSpan.FromSeconds(3);
            option.Retry.MaxRetryAttempts = 2;
            option.Retry.Delay = TimeSpan.FromMilliseconds(500);
            option.Retry.UseJitter = true;
            option.Retry.DisableForUnsafeHttpMethods();

            // Circuit Breaker
            option.CircuitBreaker.FailureRatio = 0.5;
            option.CircuitBreaker.MinimumThroughput = 4;
            option.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(20);
            option.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(10);
        });
}

var app = builder.Build();
app.MapAppEndpoints();
// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapGet("api/v1/demo/shipping", async Task<IResult> (
        string? scenario, IHttpClientFactory factory, ILoggerFactory loggerFactory, CancellationToken ct) =>
    {
        var logger = loggerFactory.CreateLogger("EfCore.Shipping");

        using var client = factory.CreateClient("Shipping");
        try
        {
            var path = "/shipping/quote?scenario=" + Uri.EscapeDataString(scenario ?? "normal");

            using var response = await client.GetAsync(path, ct);

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Shipping returned {StatusCode}", (int)response.StatusCode);

                return Results.Problem(
                    title: "Shipping Unavailable",
                    statusCode: 503);
            }

            var body = await response.Content.ReadAsStringAsync(ct);

            return Results.Content(body, "application/json");
        }
        catch (TimeoutRejectedException)
        {
            logger.LogWarning("Shipping Request Time out");

            return Results.Problem(
                title: "Shipping timeout",
                statusCode: 504);
        }
        catch (BrokenCircuitException)
        {
            logger.LogWarning("Shipping circuit breaker is open");

            return Results.Problem(
                title: "Shipping temporarily unavailable",
                statusCode: 503);
        }
        catch (HttpRequestException e)
        {
            logger.LogError(e, "Shipping connection failed");
            return Results.Problem(
                title: "Shipping connection failed",
                statusCode: 503);
        }
    }).AllowAnonymous();

    using var scope = app.Services.CreateScope();

    var roleManager = scope.ServiceProvider
        .GetRequiredService<RoleManager<IdentityRole<Guid>>>();

    var userManager = scope.ServiceProvider
        .GetRequiredService<UserManager<AppUser>>();

    var bootstrapAdminEmail = app.Configuration["RoleBootstrap:AdminEmail"];

    await RoleSeedData.SeedAsync(
        roleManager,
        userManager,
        bootstrapAdminEmail);

    app.MapOpenApi();
}

//PIPELINES
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<RequestTimingMiddleware>();
app.UseExceptionHandler();
app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();

app.UseMiddleware<RequestTimingMiddleware>();
app.UseCors("ReactClient");

app.UseAuthentication();
app.UseAuthorization();

app.UseRateLimiter();

app.MapHealthChecks("health/live", new HealthCheckOptions{ Predicate = _ => false}).AllowAnonymous();
app.MapHealthChecks("health/ready", new HealthCheckOptions{ Predicate = check => check.Tags.Contains("ready")});
app.MapControllers();

app.Run();
