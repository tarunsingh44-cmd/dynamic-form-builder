using MySetu.FormEngine.Api.Extensions;
using MySetu.FormEngine.Api.Middleware;
using MySetu.FormEngine.Api.Setup;
using MySetu.FormEngine.Infrastructure;
using MySetu.FormEngine.Infrastructure.Seed;
using MySetu.FormEngine.Infrastructure.Setup;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// Phase 12B — the database chosen on the Setup page, if it has been run. Loaded above
// appsettings*.json and below environment variables and the command line.
builder.Configuration.AddSetupSettings(builder.Environment.ContentRootPath);

// Phase 12D — under "dotnet ef" (migrations add only builds the model, it never
// connects) a machine without a connection string would start the Setup host, and
// dotnet ef would find no DbContext. Give it a placeholder of the chosen database's shape.
if (Microsoft.EntityFrameworkCore.EF.IsDesignTime && SetupHost.IsRequired(builder.Configuration))
{
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ConnectionStrings:Default"] = MySetu.FormEngine.Infrastructure.Persistence.DatabaseProviders.DesignTimeConnectionString(
            MySetu.FormEngine.Infrastructure.Persistence.DatabaseProviders.Normalise(
                builder.Configuration[MySetu.FormEngine.Infrastructure.Persistence.DatabaseProviders.ConfigurationKey]))
    });
}

// Phase 12B — no database configured anywhere yet: run only the Setup page. It stops
// the API when setup is done; IIS, a service, systemd or Docker start it again with the
// saved settings (with dotnet run, start it again).
if (SetupHost.IsRequired(builder.Configuration))
{
    await SetupHost.RunAsync(builder);
    return;
}

builder.Services.AddApiControllers();
builder.Services.AddSpaCors(builder.Configuration);
builder.Services.AddApiDocumentation();

// Everything persistence / identity / engine related is registered in one call.
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApiSecurity(builder.Configuration);

// Phase 12C — Administration › Database.
builder.Services.AddDatabaseAdministration(builder.Configuration, builder.Environment);

WebApplication app = builder.Build();

// First in the pipeline so it can catch failures from everything after it.
app.UseMiddleware<ExceptionHandlingMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "Form Engine API v1");
        options.DocumentTitle = "mySetu Form Engine API";
    });
}
else
{
    // Only outside Development: the http launch profile has no https port to redirect to.
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseCors(ApiServiceCollectionExtensions.CorsPolicyName);

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// Phase 12B — tells the Angular app that setup is done (always "required: false" here).
app.MapSetupStatus();

// Applies pending migrations and seeds roles/permissions/admin. Both steps are
// switchable from configuration (Seed:ApplyMigrationsOnStartup, Seed:RunOnStartup)
// so a controlled environment can run migrations from a pipeline instead.
await app.Services.InitialiseDatabaseAsync();

await app.RunAsync();
