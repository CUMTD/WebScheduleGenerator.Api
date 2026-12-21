using Azure.Identity;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using Mtd.Stopwatch.Core.Entities.Schedule;
using Mtd.Stopwatch.Core.Entities.Transit;
using Mtd.Stopwatch.Core.Repositories.Schedule;
using Mtd.Stopwatch.Core.Repositories.Transit;
using Mtd.Stopwatch.Infrastructure.EFCore;
using Mtd.Stopwatch.Infrastructure.EFCore.Repositories.Schedule;
using Mtd.Stopwatch.Infrastructure.EFCore.Repositories.Transit;
using Serilog;
using WebScheduleGenerator.Api.Config;
using WebScheduleGenerator.Api.Formatters;
using WebScheduleGenerator.Api.Health;
using WebScheduleGenerator.Core;
using WebScheduleGenerator.Init;
using WebScheduleGenerator.Init.Serialization.ShelterBoardSchedule;
using WebScheduleGenerator.Init.Serialization.WebSchedule;

namespace WebScheduleGenerator.Api.Extensions;

internal static class WebApplicationBuilderExtensions
{
	public static WebApplicationBuilder Configure(this WebApplicationBuilder builder) => builder
		.AddConfiguration()
		.RegisterDependencyInjection()
		.ConfigureLogging()
		.ConfigureApi();

	private static WebApplicationBuilder AddConfiguration(this WebApplicationBuilder builder)
	{
		var configUrl = builder.Configuration.GetValue<string>("KeyVaultUrl") ?? throw new ArgumentException("KeyVaultUrl");
		var keyVaultUri = new Uri(configUrl);
		
		builder.Services.AddSingleton<Azure.Core.TokenCredential>(new DefaultAzureCredential());

		if (builder.Environment.IsDevelopment())
		{
			_ = builder.Configuration.AddAzureKeyVault(keyVaultUri, new DefaultAzureCredential());
		}

		var envPrefix = builder.Configuration.GetValue<string>("EnvPrefix") ?? throw new ArgumentException("EnvPrefix");
		_ = builder.Configuration.AddEnvironmentVariables(envPrefix);

		_ = builder.Services
			.AddOptions<Cors>()
			.BindConfiguration("Cors")
			.ValidateDataAnnotations()
			.ValidateOnStart();

		return builder;
	}

	private static WebApplicationBuilder RegisterDependencyInjection(this WebApplicationBuilder builder)
	{
		_ = builder.Services.AddDbContextPool<StopwatchContext>((_, options) =>
		{
			var connectionString = builder.Configuration.GetConnectionString("Stopwatch")
				?? throw new InvalidOperationException("Connection string 'Stopwatch' is required.");

			options.UseAzureSql(connectionString, sql =>
			{
				sql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
				sql.EnableRetryOnFailure(5, TimeSpan.FromSeconds(10), null);
			});
		});

		_ = builder.Services.AddScoped<IScheduleConverter<InitTimetable, WebScheduleGenerator.Core.Entities.Schedule.ProcessingResult>, InitScheduleConverter>();
		_ = builder.Services.AddScoped<IScheduleConverter<InitDepartureBoard, WebScheduleGenerator.Core.Entities.DepartureBoard.DepartureBoard>, InitDepartureBoardConverter>();
		_ = builder.Services.AddScoped<IRouteRepository<IReadOnlyCollection<Mtd.Stopwatch.Core.Entities.Transit.Route>>, RouteRepository>();
		_ = builder.Services.AddScoped<IPublicRouteGroupRepository<IReadOnlyCollection<PublicRouteGroup>>, PublicRouteGroupRepository>();
		_ = builder.Services.AddScoped<IPublicRouteRepository<IReadOnlyCollection<PublicRoute>>, PublicRouteRepository>();
		_ = builder.Services.AddScoped<IDaytypeRepository<IReadOnlyCollection<Mtd.Stopwatch.Core.Entities.Schedule.Daytype>>, DaytypeRepository>();
		_ = builder.Services.AddScoped<IStopRepository<Mtd.Stopwatch.Core.Entities.Transit.Stop, IReadOnlyCollection<Stop>>, StopRepository>();
		_ = builder.Services.AddScoped<IDirectionRepository<IReadOnlyCollection<Direction>>, DirectionRepository>();
		_ = builder.Services.AddScoped<IParentStopRepository<IReadOnlyCollection<ParentStop>>, ParentStopRepository>();
		_ = builder.Services.AddScoped<IShelterBoardRepository<IReadOnlyCollection<Mtd.Stopwatch.Core.Entities.Schedule.ShelterBoard>>, ShelterBoardRepository>();

		return builder;
	}

	private static WebApplicationBuilder ConfigureLogging(this WebApplicationBuilder builder)
	{
		_ = builder.Host
			.UseSerilog((context, loggerConfig) => loggerConfig.ReadFrom.Configuration(context.Configuration));

		return builder;
	}

	private static WebApplicationBuilder ConfigureApi(this WebApplicationBuilder builder)
	{
		_ = builder.Services.AddHttpClient(SeqHealthCheck.ClientName)
			.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
		_ = builder.Services.AddHealthChecks()
			.AddCheck<StopwatchHealthCheck>("stopwatch", timeout: TimeSpan.FromSeconds(5))
			.AddCheck<SeqHealthCheck>("seq", failureStatus: Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Degraded, timeout: TimeSpan.FromSeconds(5));

		_ = builder.Services.AddControllers(options =>
		{
			options.InputFormatters.Add(new XmlInputFormatter<InitTimetable>());
			options.InputFormatters.Add(new XmlInputFormatter<InitDepartureBoard>());
		});

		_ = builder.Services.AddRouting(options =>
		{
			options.LowercaseUrls = true;
			options.AppendTrailingSlash = true;
		});

		if (builder.Environment.IsProduction())
		{
			_ = builder.Services.AddHsts(options =>
			{
				options.Preload = true;
				options.IncludeSubDomains = true;
				options.MaxAge = TimeSpan.FromDays(365 * 2);
			});
		}

		_ = builder.Services.AddOpenApi("v1.0", options =>
		{
			options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_0;
			options.CreateSchemaReferenceId = type =>
			{
				var defaultId = OpenApiOptions.CreateDefaultSchemaReferenceId(type);
				if (defaultId is null || type.Type.IsGenericType || type.Type.IsArray)
				{
					return defaultId;
				}

				return type.Type.FullName?.Replace('+', '.') ?? defaultId;
			};
			options.AddDocumentTransformer((document, _, _) =>
			{
				document.Info = new OpenApiInfo
				{
					Title = "Web Schedule Generator API",
					Version = "v1.0",
					Description = "Web Schedule Generator API.",
					Contact = new OpenApiContact
					{
						Name = "MTD",
						Email = "developer@mtd.org"
					}
				};
				return Task.CompletedTask;
			});
		});

		var corsPolicyName = builder.Configuration.GetValue<string>("Cors:PolicyName")
			?? throw new ArgumentException("Cors:PolicyName");
		_ = builder.Services.AddCors(options =>
		{
			options.AddPolicy(corsPolicyName, policy => policy
				.AllowAnyOrigin()
				.AllowAnyMethod()
				.AllowAnyHeader());
			options.DefaultPolicyName = corsPolicyName;
		});

		return builder;
	}
}
