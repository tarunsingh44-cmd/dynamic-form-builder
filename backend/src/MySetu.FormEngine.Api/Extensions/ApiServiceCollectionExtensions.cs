using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Models;
using MySetu.FormEngine.Api.Common;

namespace MySetu.FormEngine.Api.Extensions;

public static class ApiServiceCollectionExtensions
{
    public const string CorsPolicyName = "Spa";

    /// <summary>
    /// MVC + JSON conventions. Model-binding failures are converted into the same
    /// envelope as every other error so Angular has one error path.
    /// </summary>
    public static IServiceCollection AddApiControllers(this IServiceCollection services)
    {
        services.AddControllers()
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
                options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
                options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));

                // Phase 7. Answers are typed `object` because a form's shape is
                // configuration, and the default for `object` is a JsonElement,
                // which the dependency-free evaluators cannot read. Without this,
                // every formula silently computes from zero. See ObjectJsonConverter.
                options.JsonSerializerOptions.Converters.Add(new ObjectJsonConverter());
            });

        services.Configure<ApiBehaviorOptions>(options =>
        {
            options.InvalidModelStateResponseFactory = context =>
            {
                Dictionary<string, string[]> fieldErrors = context.ModelState
                    .Where(kvp => kvp.Value?.Errors.Count > 0)
                    .ToDictionary(
                        kvp => JsonNamingPolicy.CamelCase.ConvertName(kvp.Key),
                        kvp => kvp.Value!.Errors.Select(e =>
                            string.IsNullOrWhiteSpace(e.ErrorMessage) ? "Invalid value." : e.ErrorMessage).ToArray());

                ApiResponse<object> body = ApiResponse<object>.Fail(new ApiErrorBody
                {
                    Code = "validation_failed",
                    Message = "One or more fields are invalid.",
                    FieldErrors = fieldErrors,
                    TraceId = context.HttpContext.TraceIdentifier
                });

                return new BadRequestObjectResult(body);
            };
        });

        return services;
    }

    /// <summary>
    /// CORS for the Angular dev server and any configured production origins.
    /// Origins come from configuration — never a wildcard, because the SPA sends
    /// an Authorization header.
    /// </summary>
    public static IServiceCollection AddSpaCors(this IServiceCollection services, IConfiguration configuration)
    {
        string[] origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
                           ?? ["http://localhost:4200"];

        services.AddCors(options =>
        {
            options.AddPolicy(CorsPolicyName, policy => policy
                .WithOrigins(origins)
                .AllowAnyHeader()
                .AllowAnyMethod()
                .WithExposedHeaders("Content-Disposition"));
        });

        return services;
    }

    /// <summary>Swagger with a bearer scheme so the whole API is testable from the UI.</summary>
    public static IServiceCollection AddApiDocumentation(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();

        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "mySetu Dynamic Form Engine API",
                Version = "v1",
                Description =
                    "Generic, configuration-driven API. Endpoints are per engine concept " +
                    "(modules, forms, masters, submissions, workflow) — never per business module."
            });

            OpenApiSecurityScheme scheme = new()
            {
                Name = "Authorization",
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                In = ParameterLocation.Header,
                Description = "Paste the access token returned by POST /api/auth/login."
            };

            options.AddSecurityDefinition("Bearer", scheme);

            options.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
                [new OpenApiSecurityScheme
                {
                    Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
                }] = Array.Empty<string>()
            });
        });

        return services;
    }
}
