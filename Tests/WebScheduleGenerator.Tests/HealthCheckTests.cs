using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using WebScheduleGenerator.Api.Controllers;
using WebScheduleGenerator.Api.Extensions;
using WebScheduleGenerator.Api.Health;

namespace WebScheduleGenerator.Tests;

public class HealthCheckTests
{
	[Fact]
	public async Task StopwatchCheckOpensConnectionAndRunsQueryWithoutRetries()
	{
		var connection = new FakeConnection();
		var configuration = Configuration(("ConnectionStrings:Stopwatch", "Server=example;Database=test;ConnectRetryCount=3"));
		var check = new StopwatchHealthCheck(configuration, connectionString =>
		{
			var options = new SqlConnectionStringBuilder(connectionString);
			Assert.Equal(0, options.ConnectRetryCount);
			Assert.Equal(5, options.ConnectTimeout);
			return connection;
		});

		var result = await check.CheckHealthAsync(Context());

		Assert.Equal(HealthStatus.Healthy, result.Status);
		Assert.Equal("SELECT 1", connection.Command.CommandText);
		Assert.Equal(5, connection.Command.CommandTimeout);
		Assert.True(connection.Opened);
	}

	[Fact]
	public async Task StopwatchCheckReportsMissingConfiguration()
	{
		var check = new StopwatchHealthCheck(Configuration(), _ => throw new InvalidOperationException("Unexpected connection"));

		Assert.Equal(HealthStatus.Unhealthy, (await check.CheckHealthAsync(Context())).Status);
	}

	[Theory]
	[InlineData(HttpStatusCode.OK, HealthStatus.Healthy)]
	[InlineData(HttpStatusCode.ServiceUnavailable, HealthStatus.Degraded)]
	[InlineData(HttpStatusCode.Redirect, HealthStatus.Degraded)]
	public async Task SeqCheckUsesHealthPathAndStatus(HttpStatusCode status, HealthStatus expected)
	{
		var handler = new FakeHandler((request, _) =>
		{
			Assert.Equal("https://seq.example.test/prefix/health", request.RequestUri!.AbsoluteUri);
			return Task.FromResult(new HttpResponseMessage(status));
		});
		var check = new SeqHealthCheck(SeqConfiguration("https://seq.example.test/prefix"), new FakeClientFactory(handler));

		Assert.Equal(expected, (await check.CheckHealthAsync(Context())).Status);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("not a url")]
	[InlineData("https://user:password@seq.example.test/")]
	[InlineData("https://seq.example.test/?secret=value")]
	public async Task SeqCheckReportsMissingOrInvalidConfiguration(string? url)
	{
		var check = new SeqHealthCheck(SeqConfiguration(url), new FakeClientFactory(new FakeHandler((_, _) =>
			throw new InvalidOperationException("Unexpected request"))));

		Assert.Equal(HealthStatus.Degraded, (await check.CheckHealthAsync(Context())).Status);
	}

	[Fact]
	public async Task ChecksHonorCancellation()
	{
		using var cancellation = new CancellationTokenSource();
		await cancellation.CancelAsync();
		var connection = new FakeConnection { WaitForCancellation = true };
		var sql = new StopwatchHealthCheck(Configuration(("ConnectionStrings:Stopwatch", "Server=example")), _ => connection);
		var handler = new FakeHandler(async (_, token) =>
		{
			await Task.Delay(Timeout.InfiniteTimeSpan, token);
			throw new InvalidOperationException("Unreachable");
		});
		var seq = new SeqHealthCheck(SeqConfiguration("https://seq.example.test/"), new FakeClientFactory(handler));

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sql.CheckHealthAsync(Context(), cancellation.Token));
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => seq.CheckHealthAsync(Context(), cancellation.Token));
		Assert.True(connection.CancellationObserved);
		Assert.True(handler.CancellationObserved);
	}

	[Theory]
	[InlineData(false, false, "Healthy", HttpStatusCode.OK)]
	[InlineData(false, true, "Degraded", HttpStatusCode.OK)]
	[InlineData(true, false, "Unhealthy", HttpStatusCode.ServiceUnavailable)]
	[InlineData(true, true, "Unhealthy", HttpStatusCode.ServiceUnavailable)]
	public async Task EndpointsAggregateAndSanitizeResults(bool sqlFails, bool seqFails, string status, HttpStatusCode statusCode)
	{
		var connection = new FakeConnection { Fail = sqlFails };
		var handler = new FakeHandler((_, _) => seqFails
			? throw new HttpRequestException("sensitive Seq failure")
			: Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
		await using var app = await StartAppAsync(connection, handler);
		using var client = Client(app);

		var processResponse = await client.GetAsync("/healthz");
		Assert.Equal(HttpStatusCode.OK, processResponse.StatusCode);
		Assert.False(connection.Opened);
		Assert.Equal(0, handler.RequestCount);

		var response = await client.GetAsync("/healthz/dependencies");
		Assert.Equal(statusCode, response.StatusCode);
		var body = await response.Content.ReadAsStringAsync();
		Assert.DoesNotContain("sensitive", body, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("example.test", body, StringComparison.OrdinalIgnoreCase);
		var json = JsonNode.Parse(body)!;
		Assert.Equal(status, json["status"]!.GetValue<string>());
		Assert.Equal(sqlFails ? "Unhealthy" : "Healthy", json["checks"]!["stopwatch"]!["status"]!.GetValue<string>());
		Assert.Equal(seqFails ? "Degraded" : "Healthy", json["checks"]!["seq"]!["status"]!.GetValue<string>());
		Assert.True(json["checks"]!["stopwatch"]!["durationMs"]!.GetValue<double>() >= 0);
		Assert.True(json["checks"]!["seq"]!["durationMs"]!.GetValue<double>() >= 0);
		Assert.Equal(2, json["checks"]!.AsObject().Count);
		Assert.Equal(2, json["checks"]!["stopwatch"]!.AsObject().Count);
		Assert.Equal(2, json["checks"]!["seq"]!.AsObject().Count);
	}

	[Fact]
	public async Task DependencyChecksTimeOutAndPreserveFailureStatuses()
	{
		var connection = new FakeConnection { WaitForCancellation = true };
		var handler = new FakeHandler(async (_, token) =>
		{
			await Task.Delay(Timeout.InfiniteTimeSpan, token);
			throw new InvalidOperationException("Unreachable");
		});
		await using var app = await StartAppAsync(connection, handler);
		using var client = Client(app);
		var stopwatch = Stopwatch.StartNew();

		var response = await client.GetAsync("/healthz/dependencies");

		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
		var json = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
		Assert.Equal("Unhealthy", json["checks"]!["stopwatch"]!["status"]!.GetValue<string>());
		Assert.Equal("Degraded", json["checks"]!["seq"]!["status"]!.GetValue<string>());
		Assert.InRange(stopwatch.Elapsed, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(20));
		Assert.True(connection.CancellationObserved);
		Assert.True(handler.CancellationObserved);
		var registrations = app.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;
		Assert.All(registrations, registration => Assert.Equal(TimeSpan.FromSeconds(5), registration.Timeout));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("invalid connection string")]
	public async Task InvalidDependencyConfigurationIsReportedWithoutDetails(string? connectionString)
	{
		await using var app = await StartAppAsync(new FakeConnection(), new FakeHandler((_, _) =>
			throw new InvalidOperationException("Unexpected request")), new Dictionary<string, string?>
		{
			["ConnectionStrings:Stopwatch"] = connectionString,
			["Serilog:WriteTo:0:Name"] = "Console",
			["Serilog:WriteTo:0:Args:ServerUrl"] = null
		});
		using var client = Client(app);

		var response = await client.GetAsync("/healthz/dependencies");
		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
		var body = await response.Content.ReadAsStringAsync();
		Assert.DoesNotContain("invalid connection string", body, StringComparison.OrdinalIgnoreCase);
		var json = JsonNode.Parse(body)!;
		Assert.Equal("Unhealthy", json["checks"]!["stopwatch"]!["status"]!.GetValue<string>());
		Assert.Equal("Degraded", json["checks"]!["seq"]!["status"]!.GetValue<string>());
	}

	private static IConfiguration Configuration(params (string Key, string? Value)[] values) =>
		new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => pair.Value)).Build();

	private static IConfiguration SeqConfiguration(string? url) => Configuration(
		("Serilog:WriteTo:0:Name", "Seq"),
		("Serilog:WriteTo:0:Args:ServerUrl", url));

	private static HealthCheckContext Context() => new()
	{
		Registration = new HealthCheckRegistration("test", _ => throw new NotSupportedException(), null, null)
	};

	private static async Task<WebApplication> StartAppAsync(FakeConnection connection, FakeHandler handler, Dictionary<string, string?>? overrides = null)
	{
		var builder = WebApplication.CreateBuilder(new WebApplicationOptions
		{
			ApplicationName = typeof(WebScheduleController).Assembly.FullName,
			EnvironmentName = Environments.Production
		});
		builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
		{
			["KeyVaultUrl"] = "https://example.vault.azure.net/",
			["EnvPrefix"] = "HealthTest_",
			["Cors:PolicyName"] = "test-policy",
			["ConnectionStrings:Stopwatch"] = "Server=example;Database=test",
			["Serilog:WriteTo:0:Name"] = "Seq",
			["Serilog:WriteTo:0:Args:ServerUrl"] = "https://seq.example.test/",
			["Serilog:MinimumLevel:Default"] = "Fatal"
		});
		if (overrides is not null)
		{
			builder.Configuration.AddInMemoryCollection(overrides);
		}
		builder.Configure();
		builder.Services.AddSingleton(new StopwatchHealthCheck(builder.Configuration, _ => connection));
		builder.Services.AddHttpClient(SeqHealthCheck.ClientName).ConfigurePrimaryHttpMessageHandler(() => handler);
		var app = builder.Build().StartApp();
		app.Urls.Add("http://127.0.0.1:0");
		await app.StartAsync();
		return app;
	}

	private static HttpClient Client(WebApplication app)
	{
		var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
		return new HttpClient { BaseAddress = new Uri(address) };
	}

	private sealed class FakeClientFactory(HttpMessageHandler handler) : IHttpClientFactory
	{
		public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
	}

	private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
	{
		public int RequestCount { get; private set; }
		public bool CancellationObserved { get; private set; }

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			RequestCount++;
			try
			{
				return await send(request, cancellationToken);
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				CancellationObserved = true;
				throw;
			}
		}
	}

	private sealed class FakeConnection : DbConnection
	{
		public bool Fail { get; init; }
		public bool WaitForCancellation { get; init; }
		public bool Opened { get; private set; }
		public bool CancellationObserved { get; private set; }
		public FakeCommand Command { get; } = new();
		[AllowNull]
		public override string ConnectionString { get; set; } = "";
		public override string Database => "test";
		public override string DataSource => "test";
		public override string ServerVersion => "1";
		public override ConnectionState State => Opened ? ConnectionState.Open : ConnectionState.Closed;
		public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();
		public override void Close() => Opened = false;
		public override void Open() => throw new NotSupportedException();
		protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();
		protected override DbCommand CreateDbCommand() => Command;

		public override async Task OpenAsync(CancellationToken cancellationToken)
		{
			if (WaitForCancellation)
			{
				try
				{
					await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
				}
				catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
				{
					CancellationObserved = true;
					throw;
				}
			}
			if (Fail)
			{
				throw new InvalidOperationException("sensitive SQL failure");
			}
			Opened = true;
		}
	}

	private sealed class FakeCommand : DbCommand
	{
		[AllowNull]
		public override string CommandText { get; set; } = "";
		public override int CommandTimeout { get; set; }
		public override CommandType CommandType { get; set; }
		public override bool DesignTimeVisible { get; set; }
		public override UpdateRowSource UpdatedRowSource { get; set; }
		protected override DbConnection? DbConnection { get; set; }
		protected override DbParameterCollection DbParameterCollection => throw new NotSupportedException();
		protected override DbTransaction? DbTransaction { get; set; }
		public override void Cancel() => throw new NotSupportedException();
		public override int ExecuteNonQuery() => throw new NotSupportedException();
		public override object ExecuteScalar() => 1;
		public override void Prepare() => throw new NotSupportedException();
		protected override DbParameter CreateDbParameter() => throw new NotSupportedException();
		protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new NotSupportedException();
	}
}
