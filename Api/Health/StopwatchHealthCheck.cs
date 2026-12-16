using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace WebScheduleGenerator.Api.Health;

internal sealed class StopwatchHealthCheck : IHealthCheck
{
	private readonly IConfiguration _configuration;
	private readonly Func<string, DbConnection> _createConnection;

	public StopwatchHealthCheck(IConfiguration configuration)
		: this(configuration, connectionString => new SqlConnection(connectionString))
	{
	}

	internal StopwatchHealthCheck(IConfiguration configuration, Func<string, DbConnection> createConnection)
	{
		_configuration = configuration;
		_createConnection = createConnection;
	}

	public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
	{
		var connectionString = _configuration.GetConnectionString("Stopwatch");
		if (string.IsNullOrWhiteSpace(connectionString))
		{
			return HealthCheckResult.Unhealthy("Stopwatch connection string is not configured.");
		}

		var options = new SqlConnectionStringBuilder(connectionString)
		{
			ConnectTimeout = 5,
			ConnectRetryCount = 0
		};
		await using var connection = _createConnection(options.ConnectionString);
		await connection.OpenAsync(cancellationToken);
		await using var command = connection.CreateCommand();
		command.CommandText = "SELECT 1";
		command.CommandTimeout = 5;
		var result = await command.ExecuteScalarAsync(cancellationToken);
		return result is int value && value == 1
			? HealthCheckResult.Healthy()
			: HealthCheckResult.Unhealthy("Stopwatch health query returned an unexpected result.");
	}
}
