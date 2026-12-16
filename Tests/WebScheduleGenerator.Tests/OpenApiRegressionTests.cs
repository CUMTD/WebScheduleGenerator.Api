using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using WebScheduleGenerator.Api.Controllers;
using WebScheduleGenerator.Api.Extensions;

namespace WebScheduleGenerator.Tests;

public class OpenApiRegressionTests
{
	[Fact]
	public async Task DocumentationAndSwaggerUiAreAvailableInProduction()
	{
		var directory = new DirectoryInfo(AppContext.BaseDirectory);
		while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "WebScheduleGenerator.Api.slnx")))
		{
			directory = directory.Parent;
		}

		Assert.NotNull(directory);
		var builder = WebApplication.CreateBuilder(new WebApplicationOptions
		{
			ApplicationName = typeof(WebScheduleController).Assembly.FullName,
			ContentRootPath = Path.Combine(directory.FullName, "Api"),
			EnvironmentName = Environments.Production
		});
		builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
		{
			["KeyVaultUrl"] = "https://example.vault.azure.net/",
			["EnvPrefix"] = "OpenApiTest_",
			["Cors:PolicyName"] = "test-policy",
			["Serilog:MinimumLevel:Default"] = "Fatal",
			["Serilog:WriteTo:2:Name"] = "Console"
		});

		builder.Configure();
		await using var app = builder.Build().StartApp();
		app.Urls.Add("http://127.0.0.1:0");
		await app.StartAsync();
		var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
		using var client = new HttpClient { BaseAddress = new Uri(address) };

		var html = await client.GetStringAsync("/");
		Assert.Contains("Web Schedule Generator API", html);
		Assert.Contains("/swagger/swagger-initializer.js", html);
		var initializer = await client.GetStringAsync("/swagger/swagger-initializer.js");
		Assert.Contains("/swagger/v1.0/swagger.json", initializer);
		Assert.Contains("syntaxHighlight: false", initializer);
		Assert.True((await client.GetAsync("/swagger/lib/swagger-ui-bundle.js")).IsSuccessStatusCode);
		Assert.True((await client.GetAsync("/swagger/lib/swagger-ui.css")).IsSuccessStatusCode);
		Assert.True((await client.GetAsync("/css/swagger-ui.css")).IsSuccessStatusCode);

		var document = JsonNode.Parse(await client.GetStringAsync("/swagger/v1.0/swagger.json"))!;
		Assert.StartsWith("3.0.", document["openapi"]!.GetValue<string>());
		Assert.Equal("Web Schedule Generator API", document["info"]!["title"]!.GetValue<string>());
		Assert.Equal("v1.0", document["info"]!["version"]!.GetValue<string>());
		Assert.Equal("MTD", document["info"]!["contact"]!["name"]!.GetValue<string>());

		var paths = document["paths"]!;
		foreach (var path in new[] { "/api/pdf/arcgis-bounds", "/api/shelterboard/generate/file", "/api/web-schedule/generate/file" })
		{
			var operation = paths[path]!["post"]!;
			Assert.NotNull(operation["responses"]!["200"]);
			Assert.NotNull(operation["responses"]!["400"]);
			Assert.NotNull(operation["responses"]!["413"]);
			var file = operation["requestBody"]!["content"]!["multipart/form-data"]!["schema"]!["properties"]!["file"]!;
			var fileSchema = ResolveReference(document, file["$ref"]!.GetValue<string>());
			Assert.Equal("string", fileSchema["type"]!.GetValue<string>());
			Assert.Equal("binary", fileSchema["format"]!.GetValue<string>());
		}

		foreach (var path in new[] { "/api/shelterboard/generate/xml", "/api/web-schedule/generate/xml" })
		{
			Assert.NotNull(paths[path]!["post"]!["requestBody"]!["content"]!["application/xml"]);
		}
		Assert.NotNull(paths["/api/shelterboard/generate/daytypes"]!["get"]);

		var schemas = document["components"]!["schemas"]!.AsObject();
		Assert.Contains("WebScheduleGenerator.Core.Entities.Schedule.Route", schemas.Select(s => s.Key));
		Assert.Contains("WebScheduleGenerator.Core.Entities.DepartureBoard.Route", schemas.Select(s => s.Key));
		foreach (var schema in schemas)
		{
			Assert.Matches("^[a-zA-Z0-9._-]+$", schema.Key);
		}
		ValidateReferences(document, document);
	}

	private static void ValidateReferences(JsonNode document, JsonNode? node)
	{
		if (node is JsonObject obj)
		{
			foreach (var property in obj)
			{
				if (property.Key == "$ref" && property.Value is not null)
				{
					_ = ResolveReference(document, property.Value.GetValue<string>());
				}
				else
				{
					ValidateReferences(document, property.Value);
				}
			}
		}
		else if (node is JsonArray array)
		{
			foreach (var item in array)
			{
				ValidateReferences(document, item);
			}
		}
	}

	private static JsonNode ResolveReference(JsonNode document, string reference)
	{
		Assert.StartsWith("#/", reference);
		JsonNode? node = document;
		foreach (var part in reference[2..].Split('/'))
		{
			var key = Uri.UnescapeDataString(part).Replace("~1", "/").Replace("~0", "~");
			node = node?[key];
			Assert.NotNull(node);
		}
		return node!;
	}
}
