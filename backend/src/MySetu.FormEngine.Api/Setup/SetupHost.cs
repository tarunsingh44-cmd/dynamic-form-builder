using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MySetu.FormEngine.Api.Common;
using MySetu.FormEngine.Api.Extensions;
using MySetu.FormEngine.Infrastructure.Setup;

namespace MySetu.FormEngine.Api.Setup;

/// <summary>
/// Phase 12B — what the API runs when it has no database yet (no
/// ConnectionStrings:Default from any source): the Setup API and nothing else.
///
/// It does not register the engine at all — no DbContext, no Identity, no
/// controllers — so nothing can touch a database that does not exist, and every other
/// /api call answers 503 "setup_required". When the install succeeds the API stops
/// itself. IIS, a Windows service, systemd and Docker start it again, and this time
/// Program.cs finds the saved settings and runs the normal API. With dotnet run,
/// start it again by hand.
/// </summary>
public static class SetupHost
{
    public static bool IsRequired(IConfiguration configuration)
        => !SetupSettingsStore.IsDatabaseConfigured(configuration);

    public static async Task RunAsync(WebApplicationBuilder builder)
    {
        SetupPaths paths = SetupPaths.From(builder.Configuration, builder.Environment.ContentRootPath);

        builder.Services.AddSpaCors(builder.Configuration);
        builder.Services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);

        builder.Services.AddSingleton(paths);

        // TryAdd: a test host can put its own in first.
        builder.Services.TryAddSingleton<IDatabaseConnectionTester, DatabaseConnectionTester>();
        builder.Services.TryAddSingleton<IDatabaseInstaller>(services =>
            new DatabaseInstaller(builder.Configuration, services.GetRequiredService<ILoggerFactory>()));
        builder.Services.AddSingleton<SetupService>();

        WebApplication app = builder.Build();

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
            app.UseHttpsRedirection();
        }

        app.UseCors(ApiServiceCollectionExtensions.CorsPolicyName);

        app.MapSetupEndpoints();

        // Everything else waits for setup.
        app.Map("/api/{**rest}", (HttpContext http) => Results.Json(
            ApiResponse<object>.Fail(new ApiErrorBody
            {
                Code = "setup_required",
                Message = "This installation has no database yet. Open the app in a browser to run Setup.",
                TraceId = http.TraceIdentifier
            }),
            statusCode: StatusCodes.Status503ServiceUnavailable));

        SetupService setup = app.Services.GetRequiredService<SetupService>();
        setup.Completed += () => _ = StopSoonAsync(app);

        app.Logger.LogWarning(
            "No database is configured, so the API is running the Setup page only. " +
            "Open the app in a browser and enter this setup key: {SetupKey} (also saved in {SetupKeyFile}).",
            setup.SetupKey,
            paths.SetupKeyFile);

        await app.RunAsync();
    }

    private static async Task StopSoonAsync(WebApplication app)
    {
        // Long enough for the page to read the final "succeeded" before the API goes away.
        await Task.Delay(TimeSpan.FromSeconds(3));
        app.Lifetime.StopApplication();
    }
}
