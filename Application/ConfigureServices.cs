using Application.Configuration;
using Application.Jobs;
using Application.Services.Contracts;
using Application.Services.Implementations;
using Application.Utils;
using Domain.Entities;
using Hangfire;
using Hangfire.MySql;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using System.Security.Claims;
using RestSharp;
using System.Text;

namespace Application
{
    public static class ConfigureServices
    {
        public static IServiceCollection AddApplicationServices(this IServiceCollection services, IConfiguration configuration)
        {
            services.AddScoped<IAuthService, AuthService>();
            services.AddScoped<ISessionVersionValidator, MasterSessionVersionValidator>();
            services.AddScoped<IRestAPIService, RestAPIService>();
            services.AddScoped<IFileUploadService, FileUploadService>();
            services.AddScoped<IDocGenerateService, DocGenerateService>();
            services.AddScoped<ClinicReportsJob>();
            services.AddScoped<IMedicalRecordNoteMigrationService, MedicalRecordNoteMigrationService>();
            services.AddScoped<MedicalRecordNoteMigrationJob>();

            var jwtOptions = JwtOptions.FromConfiguration(configuration);
            var hangfireConnectionString = configuration.GetConnectionString("Hangfire");
            if (string.IsNullOrWhiteSpace(hangfireConnectionString))
            {
                throw new InvalidOperationException("ConnectionStrings:Hangfire must be configured.");
            }

            var hangFireWorkerCount = ParsePositiveInt(configuration["Hangfire:WorkerCount"], 3, "Hangfire:WorkerCount");
            var hangFireJobExpirationTimeOut = ParsePositiveInt(configuration["Hangfire:JobExpirationDays"], 30, "Hangfire:JobExpirationDays");

            services.AddSingleton(jwtOptions);
            services.AddSingleton<JwtTokenService>();

            // Add Hangfire services.
            services.AddHangfire(hangfireConfiguration => hangfireConfiguration
                .SetDataCompatibilityLevel(CompatibilityLevel.Version_170)
                .UseSimpleAssemblyNameTypeSerializer()
                .UseRecommendedSerializerSettings()
                .UseStorage(new MySqlStorage(hangfireConnectionString, new MySqlStorageOptions
                {
                    TablesPrefix = "Hangfire_"
                }))
                .WithJobExpirationTimeout(TimeSpan.FromDays(hangFireJobExpirationTimeOut)));

            // Add the processing server as IHostedService
            services.AddHangfireServer(options => options.WorkerCount = hangFireWorkerCount);

            services.AddSingleton(_ =>
            {
                var options = new RestClientOptions();
                return new RestClient(options);
            });

            services.Configure<KestrelServerOptions>(options =>
            {
                options.Limits.KeepAliveTimeout = TimeSpan.FromMinutes(5); // Set server-side timeout
            });

            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
            {
                options.RequireHttpsMetadata = false;
                options.TokenValidationParameters = new TokenValidationParameters()
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    RequireExpirationTime = false,
                    ClockSkew = TimeSpan.Zero,
                    ValidAudience = jwtOptions.Audience,
                    ValidIssuer = jwtOptions.Issuer,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Key))
                };
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        var userId = context.Principal?.FindFirstValue("Id");
                        var sessionVersion = context.Principal?.FindFirstValue("sv");
                        if (!int.TryParse(userId, out var parsedUserId) || !int.TryParse(sessionVersion, out var parsedSessionVersion))
                        {
                            context.Fail("Session version claim is missing or invalid.");
                            return;
                        }

                        var validator = context.HttpContext.RequestServices.GetRequiredService<ISessionVersionValidator>();
                        try
                        {
                            if (!await validator.IsValidAsync(parsedUserId, parsedSessionVersion, context.HttpContext.RequestAborted))
                            {
                                context.Fail("Session has been revoked.");
                            }
                        }
                        catch
                        {
                            context.Fail("Session validation failed.");
                        }
                    }
                };
            });

            services.AddSingleton<IUriService>(provider =>
            {
                var uri = new BaseURI
                {
                    MasterAPIURI = GetRequiredBaseUri(configuration, "ServiceEndpoints:MasterApiBaseUrl"),
                    ClientAPIURI = GetRequiredBaseUri(configuration, "ServiceEndpoints:ClientApiBaseUrl"),
                    APIURI = GetRequiredBaseUri(configuration, "ServiceEndpoints:ApiBaseUrl"),
                    APIWEBURI = GetRequiredBaseUri(configuration, "ServiceEndpoints:ApiWebBaseUrl")
                };

                return new UriService(uri);
            });

            return services;
        }

        private static int ParsePositiveInt(string? value, int fallback, string key)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return fallback;
            }

            if (int.TryParse(value, out var parsed) && parsed > 0)
            {
                return parsed;
            }

            throw new InvalidOperationException($"{key} must be a positive integer.");
        }

        private static string GetRequiredBaseUri(IConfiguration configuration, string key)
        {
            var value = configuration[key];
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
            {
                throw new InvalidOperationException($"{key} must be a valid absolute URI.");
            }

            return uri.ToString().TrimEnd('/') + "/";
        }
    }
}
