using Azure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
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
using WebScheduleGenerator.Core;
using WebScheduleGenerator.Init;
using WebScheduleGenerator.Init.Serialization.ShelterBoardSchedule;
using WebScheduleGenerator.Init.Serialization.WebSchedule;

namespace WebScheduleGenerator.Api.Extensions
{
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
				builder.Configuration.AddAzureKeyVault(keyVaultUri, new DefaultAzureCredential());
			}
			// Enable this to deploy in Azure
			//else
			//{
			//builder.Configuration.AddAzureKeyVault(keyVaultUri, new ManagedIdentityCredential());
			//}

			var envPrefix = builder.Configuration.GetValue<string>("EnvPrefix") ?? throw new ArgumentException("EnvPrefix");
			builder.Configuration.AddEnvironmentVariables(envPrefix);


			builder.Services
				.AddOptions<Cors>()
				.BindConfiguration("Cors")
				.ValidateDataAnnotations()
				.ValidateOnStart();

			return builder;
		}


		private static WebApplicationBuilder RegisterDependencyInjection(this WebApplicationBuilder builder)
		{
			builder.Services.AddDbContextPool<StopwatchContext>((sp, options) =>
			{
				// TODO
				//var config = sp.GetRequiredService<IOptions<ConnectionStrings>>().Value;
				var connectionString = "Server=tcp:mtdsql1.database.windows.net,1433;Initial Catalog=stopwatch;Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;Authentication=\"Active Directory Default\"";

				// Authenticate using Azure AD (managed identity or dev credentials)
				var credential = new DefaultAzureCredential();

				// Configure EF Core behavior and retry policy

				options.UseSqlServer(connectionString, sql =>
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
			builder
				.Host
				.UseSerilog((context, loggerConfig) => loggerConfig.ReadFrom.Configuration(context.Configuration));

			return builder;
		}

		private static WebApplicationBuilder ConfigureApi(this WebApplicationBuilder builder)
		{
			_ = builder.Services.AddHealthChecks();

			_ = builder
				.Services
				.AddControllers(options =>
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

			_ = builder.Services.AddSwaggerGen(options =>
			{
				options.CustomSchemaIds(type => type.FullName);
				options.SwaggerDoc($"v1.0", new OpenApiInfo
				{
					Title = $"Web Schedule Generator API",
					Description = "Web Schedule Generator API.",
					Contact = new OpenApiContact
					{
						Name = "MTD",
						Email = "developer@mtd.org"
					}
				});

				options.EnableAnnotations();

				//});



			});

				var provider = builder.Services.BuildServiceProvider();
				var corsPolicyName = provider.GetRequiredService<IOptions<Cors>>().Value?.PolicyName ?? throw new ArgumentException(nameof(Cors));
				_ = builder.Services.AddCors(options =>
				{
					options.AddPolicy(corsPolicyName, builder => _ = builder
						.AllowAnyOrigin()
						.AllowAnyMethod()
						.AllowAnyHeader()
					);
					options.DefaultPolicyName = corsPolicyName;
				});

				return builder;
			}

	}
	}

