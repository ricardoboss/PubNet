using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PubNet.API.Authorization;
using PubNet.API.Configuration;
using PubNet.API.Controllers;
using PubNet.API.Converter;
using PubNet.API.Helpers;
using PubNet.API.Interfaces;
using PubNet.API.Middlewares;
using PubNet.API.OpenApi;
using PubNet.API.Services;
using PubNet.Common.Interfaces;
using PubNet.Common.Models;
using PubNet.Common.Services;
using PubNet.Database;
using PubNet.Database.Models;
using Scalar.AspNetCore;
using Serilog;
using Serilog.Events;
using TRENZ.Lib.RazorMail.Extensions;
using TRENZ.Lib.RazorMail.MailKit.Extensions;

const string openApiDocumentName = "openapi";

if (ApiDescriptionToolDetector.IsToolInvocation())
{
	HandleApiDescriptionToolInvocation();

	return;
}

Log.Logger = new LoggerConfiguration()
	.WriteTo.Console()
	.MinimumLevel.Override("Microsoft", LogEventLevel.Information)
	.Enrich.FromLogContext()
	.CreateBootstrapLogger();

try
{
	var builder = WebApplication.CreateBuilder(args);

	ConfigureServices(builder);

	var app = builder.Build();

	ConfigureHttpPipeline(app);

	await PubNetContext.RunMigrations(app.Services);

	// the settings table only exists after the migrations ran, so pick up stored settings now
	app.ReloadSettings();

	await app.RunAsync();
}
catch (Exception e) when (e is HostAbortedException or OperationCanceledException or TaskCanceledException ||
e.GetType().Name is "StopTheHostException")
{
	Log.Information("Application terminated gracefully");
}
catch (Exception e)
{
	Log.Fatal(e, "Application terminated unexpectedly");
}
finally
{
	Log.CloseAndFlush();
}

return;

void HandleApiDescriptionToolInvocation()
{
	var builder = WebApplication.CreateBuilder(args);

	ConfigureServices(builder);

	_ = builder.Build();
}

void ConfigureServices(WebApplicationBuilder builder)
{
	builder.Host.UseSerilog((context, services, configuration) =>
		configuration.ReadFrom.Configuration(context.Configuration)
			.ReadFrom.Services(services)
			.Enrich.WithProperty("Environment", context.HostingEnvironment.EnvironmentName)
			.Enrich.FromLogContext()
			.WriteTo.Console()
	);

	// settings which admins may change at runtime; anything not declared here stays deployment-level
	// configuration and can only be changed in appsettings.json or the environment
	var settingsRegistry = new SettingsRegistry()
		.Add(RegistrationOptions.Descriptors)
		.Add(HostedUpstreamOptions.Descriptors);

	builder.Services.AddSingleton(settingsRegistry);

	// the host is not built yet, so the configuration provider cannot resolve a logger from it
	var configurationLoggerFactory = LoggerFactory.Create(logging => logging.AddSerilog());

	// added last so stored settings take precedence over the files and the environment
	builder.Configuration.AddDatabaseConfiguration(settingsRegistry,
		builder.Configuration.GetConnectionString("PubNet"), configurationLoggerFactory);

	builder.Services.AddDbContext<PubNetContext>(
		options => options.UseNpgsql(builder.Configuration.GetConnectionString("PubNet"), o =>
		{
			o.ConfigureDataSource(ds =>
			{
				ds.EnableDynamicJson(jsonClrTypes: [typeof(PubSpec), typeof(PubSpecScreenshot)]);
			});
		})
	);

	builder.Services
		.AddIdentityCore<Author>()
		.AddEntityFrameworkStores<PubNetContext>();

	builder.Services
		.AddAuthentication(o =>
		{
			o.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
			o.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
			o.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
		})
		.AddJwtBearer(o =>
		{
			o.SaveToken = true;

			o.TokenValidationParameters = new()
			{
				ValidIssuer = JwtTokenGenerator.GetIssuer(builder.Configuration),
				ValidAudience = JwtTokenGenerator.GetAudience(builder.Configuration),
				IssuerSigningKey = JwtTokenGenerator.GetSecretKey(builder.Configuration),
				ValidateIssuer = true,
				ValidateAudience = true,
				ValidateLifetime = false,
				ValidateIssuerSigningKey = true,
			};
		});

	builder.Services.AddAuthorizationBuilder()
		.AddPolicy(Policies.Admin, policy => policy
			.RequireAuthenticatedUser()
			.AddRequirements(new AdminRequirement()));

	builder.Services.AddScoped<IAuthorizationHandler, AdminAuthorizationHandler>();

	// used for verifying and creating password hashes
	builder.Services.TryAddSingleton<IPasswordHasher<Author>, PasswordHasher<Author>>();
	builder.Services.AddScoped<PasswordManager>();
	builder.Services.AddScoped<IPasswordResetService, PasswordResetService>();

	// generates JWT tokens
	builder.Services.AddSingleton<JwtTokenGenerator>();

	// mails
	builder.Services.AddRazorMailRenderer();
	builder.Services.AddMailKitMailClient();
	builder.Services.AddScoped<INotificationService, MailNotificationService>();

	// account creation, shared by registration and the first-time setup
	builder.Services.AddScoped<IAuthorRegistrationService, AuthorRegistrationService>();
	builder.Services.AddScoped<IOnboardingService, OnboardingService>();

	// runtime-configurable settings
	builder.Services.AddRegistrationOptions(builder.Configuration);
	builder.Services.AddScoped<ISettingsService, SettingsService>();
	builder.Services.AddScoped<IAuthorRoleService, AuthorRoleService>();

	// used to store request-specific data in a single place
	builder.Services.AddScoped<ApplicationRequestContext>();

	// package storage
	builder.Services.AddScoped<IUploadEndpointGenerator, StorageController>();
	builder.Services.AddPackageStorageProviderOptions();
	builder.Services.AddHostedUpstreamOptions();
	builder.Services.AddFrontendOptions();
	builder.Services.AddSingleton<IPackageStorageProvider, LocalPackageStorageProvider>();
	builder.Services.AddSingleton<EndpointHelper>();

	// mirror for hosted pub upstreams such as pub.dev or unpub
	builder.Services.AddHttpClient(PubDevPackageProvider.ClientName, (services, options) =>
	{
		// monitored so a change made in the admin backend applies to clients created afterwards
		var upstream = services.GetRequiredService<IOptionsMonitor<HostedUpstreamOptions>>().CurrentValue;
		var baseUrl = upstream.BaseUrl.EndsWith('/') ? upstream.BaseUrl : upstream.BaseUrl + "/";
		options.BaseAddress = new Uri(baseUrl);
		options.DefaultRequestHeaders.Accept.Add(new("application/json"));
		options.DefaultRequestHeaders.UserAgent.Clear();
		options.DefaultRequestHeaders.UserAgent.Add(new("pub-net-mirror", "1.0.0"));
		options.DefaultRequestHeaders.UserAgent.Add(new("(+https://github.com/ricardoboss/PubNet)"));
	});
	builder.Services.AddSingleton<PubDevPackageProvider>();

	builder.Services.AddControllers()
		.AddJsonOptions(options =>
		{
			options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
			options.JsonSerializerOptions.Converters.Add(new JsonDateTimeConverter());
			// keeps enums readable in the API contract and lets Kiota generate real enums for the SDK
			options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
		});

	// the openapi document generator reads these options instead of the MVC ones configured above
	builder.Services.ConfigureHttpJsonOptions(options =>
		options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

	builder.Services.AddOpenApi(openApiDocumentName, o =>
	{
		o.AddDocumentTransformer<PubNetDocumentTransformer>();
		o.AddDocumentTransformer<SecurityRequirementsDocumentTransformer>();
		o.AddDocumentTransformer<NullableRelaxingDocumentTransformer>();

		o.AddOperationTransformer<CleanupOperationTransformer>();
		o.AddOperationTransformer<ErrorsOperationTransformer>();
		o.AddOperationTransformer<AuthMetadataTransformer>();
		o.AddOperationTransformer<StatusCodeDescriptionOperationTransformer>();

		o.AddSchemaTransformer<IntSimplifyingTransformer>();
		o.AddOperationTransformer<IntSimplifyingTransformer>();
	});

	builder.Services.AddCors(options =>
	{
		options.AddDefaultPolicy(policy =>
		{
			policy.WithOrigins([.. builder.Configuration.GetRequiredSection("AllowedOrigins").GetChildren().Select(s => s.Value!)]);
			policy.AllowCredentials();
			policy.AllowAnyHeader();
			policy.AllowAnyMethod();
		});
	});

	builder.Services.AddResponseCaching();

	// only proxies listed here (plus loopback) may override scheme, host and client IP via X-Forwarded-* headers
	builder.Services.Configure<ForwardedHeadersOptions>(options =>
	{
		options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto |
		                           ForwardedHeaders.XForwardedHost;

		var section = builder.Configuration.GetSection("ForwardedHeaders");
		foreach (var proxy in section.GetSection("KnownProxies").Get<string[]>() ?? [])
			options.KnownProxies.Add(IPAddress.Parse(proxy));
		foreach (var network in section.GetSection("KnownNetworks").Get<string[]>() ?? [])
			options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
	});
}

void ConfigureHttpPipeline(WebApplication app)
{
	app.UseForwardedHeaders();

	app.UsePathBase("/api");

	app.UseSerilogRequestLogging(options =>
	{
		options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
		{
			diagnosticContext.Set("RequestHost", httpContext.Request.Host.Value);
			diagnosticContext.Set("RequestScheme", httpContext.Request.Scheme);
			diagnosticContext.Set("UserAgent", httpContext.Request.Headers.UserAgent);
		};
	});

	app.UseHttpsRedirection();

	app.UseCors();

	app.UseResponseCaching();

	app.MapOpenApi("/.well-known/{documentName}.{extension:regex(^(json|ya?ml)$)}");

	app.UseMiddleware<ClientExceptionFormatterMiddleware>();
	app.UseMiddleware<ApplicationRequestContextEnricherMiddleware>();

#if DEBUG
	app.UseMiddleware<RequestResponseLoggingMiddleware>();
#endif

	app.UseAuthentication();
	app.UseAuthorization();

	app.MapControllers();

	if (app.Environment.IsDevelopment())
	{
		app.MapScalarApiReference(c =>
		{
			c.Telemetry = false;
			c.Theme = ScalarTheme.Saturn;
			c.DefaultOpenAllTags = true;
			c.HideClientButton = true;
			c.ShowDeveloperTools = DeveloperToolsVisibility.Never;
			c.OpenApiRoutePattern = $"/.well-known/{openApiDocumentName}.json";
		});
	}
}
