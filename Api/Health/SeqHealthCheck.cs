using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace WebScheduleGenerator.Api.Health;

internal sealed class SeqHealthCheck(IConfiguration configuration, IHttpClientFactory clientFactory) : IHealthCheck
{
	public const string ClientName = "SeqHealth";

	public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
	{
		var seq = configuration.GetSection("Serilog:WriteTo").GetChildren()
			.FirstOrDefault(sink => string.Equals(sink["Name"], "Seq", StringComparison.OrdinalIgnoreCase));
		var serverUrl = seq?["Args:ServerUrl"];
		if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out var serverUri)
			|| (serverUri.Scheme != Uri.UriSchemeHttp && serverUri.Scheme != Uri.UriSchemeHttps)
			|| !string.IsNullOrEmpty(serverUri.Query)
			|| !string.IsNullOrEmpty(serverUri.Fragment)
			|| !string.IsNullOrEmpty(serverUri.UserInfo))
		{
			return HealthCheckResult.Degraded("Seq server URL is missing or invalid.");
		}

		var baseUri = new Uri(serverUri.AbsoluteUri.TrimEnd('/') + "/");
		using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, "health"));
		using var response = await clientFactory.CreateClient(ClientName)
			.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
		return response.StatusCode == System.Net.HttpStatusCode.OK
			? HealthCheckResult.Healthy()
			: HealthCheckResult.Degraded("Seq health endpoint did not return HTTP 200.");
	}
}
