using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WebScheduleGenerator.Api;
using WebScheduleGenerator.Api.Controllers;
using WebScheduleGenerator.Api.Errors;
using WebScheduleGenerator.Api.Extensions;
using WebScheduleGenerator.Api.Formatters;
using WebScheduleGenerator.Api.Models;
using WebScheduleGenerator.Core.Entities.DepartureBoard;
using WebScheduleGenerator.Init;
using WebScheduleGenerator.Init.Serialization.ShelterBoardSchedule;

namespace WebScheduleGenerator.Tests;

public class QualityRegressionTests
{
	[Fact]
	public async Task XmlFormatterLeavesRequestBodyOpen()
	{
		var body = new TrackingMemoryStream(Encoding.UTF8.GetBytes("<TestXmlModel><Value>ok</Value></TestXmlModel>"));
		var result = await ReadXmlAsync(body);

		Assert.False(body.WasDisposed);
		Assert.Equal("ok", Assert.IsType<TestXmlModel>(result.Model).Value);
	}

	[Fact]
	public async Task XmlFormatterRejectsMalformedXml()
	{
		var body = new MemoryStream(Encoding.UTF8.GetBytes("<TestXmlModel>"));

		var result = await ReadXmlAsync(body);

		Assert.True(result.HasError);
	}

	[Fact]
	public async Task XmlFormatterRejectsDocumentTypeDeclarations()
	{
		var body = new MemoryStream(Encoding.UTF8.GetBytes(
			"<!DOCTYPE TestXmlModel [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><TestXmlModel><Value>&x;</Value></TestXmlModel>"));

		var result = await ReadXmlAsync(body);

		Assert.True(result.HasError);
	}

	[Fact]
	public async Task XmlFormatterPropagatesRequestCancellation()
	{
		using var body = new MemoryStream(Encoding.UTF8.GetBytes("<TestXmlModel><Value>ok</Value></TestXmlModel>"));
		using var cancellation = new CancellationTokenSource();
		await cancellation.CancelAsync();

		var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(
			() => ReadXmlAsync(body, cancellation.Token));

		Assert.Equal(cancellation.Token, exception.CancellationToken);
	}

	[Fact]
	public void InitXmlParserRejectsMalformedXml()
	{
		Assert.Throws<InvalidDataException>(() => InitXmlParser.Deserialize("<TIMETABLE>"));
	}

	[Fact]
	public void InitXmlParserRejectsDocumentTypeDeclarations()
	{
		const string xml = "<!DOCTYPE TIMETABLE [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><TIMETABLE>&x;</TIMETABLE>";

		Assert.Throws<InvalidDataException>(() => InitXmlParser.Deserialize(xml));
	}

	[Fact]
	public void ShelterBoardTimeParserRejectsMalformedInput()
	{
		var serviceJourney = CreateServiceJourney("7:15 PM");

		Assert.Throws<InvalidDataException>(() =>
			InitDepartureBoardConverter.TimeToEntityTime(CreateTypeOfDay(), serviceJourney));
	}

	[Fact]
	public void ShelterBoardTimeParserConvertsValidInput()
	{
		var serviceJourney = CreateServiceJourney("7.15P");

		var time = InitDepartureBoardConverter.TimeToEntityTime(CreateTypeOfDay(), serviceJourney);

		Assert.Equal("7:15", time.Text);
		Assert.Equal(7, time.Hours);
		Assert.Equal(15, time.Minutes);
		Assert.True(time.IsPm);
	}

	[Fact]
	public void TimeCompressorOnlyCompressesConsecutiveHourlyPatterns()
	{
		var consecutive = new[]
		{
			CreateTime(7, 15),
			CreateTime(8, 15),
			CreateTime(9, 15)
		};
		var withMissingHour = new[]
		{
			CreateTime(7, 15),
			CreateTime(9, 15),
			CreateTime(10, 15)
		};

		var compressed = InitDepartureBoardConverter.CompressTimes(consecutive);
		var unchanged = InitDepartureBoardConverter.CompressTimes(withMissingHour);

		Assert.IsType<RepeatingTime>(Assert.Single(compressed));
		Assert.Equal(3, unchanged.Length);
		Assert.All(unchanged, entry => Assert.IsType<Time>(entry));
	}

	[Fact]
	public void TimeCompressorPreservesHourlyPatternsAcrossNoon()
	{
		var times = new[]
		{
			CreateTime(11, 15, isAm: true),
			CreateTime(12, 15, isAm: false),
			CreateTime(1, 15, isAm: false)
		};

		var compressed = InitDepartureBoardConverter.CompressTimes(times);

		Assert.IsType<RepeatingTime>(Assert.Single(compressed));
	}

	[Fact]
	public async Task PdfControllerExtractsGeospatialBounds()
	{
		var content = Encoding.Latin1.GetBytes("%PDF-1.7\n/GPTS [40 -88 41 -87]\n");
		using var stream = new MemoryStream(content);
		var file = new FormFile(stream, 0, stream.Length, "file", "bounds.pdf");
		var controller = new PdfGeospatialController(NullLogger<PdfGeospatialController>.Instance);

		var response = await controller.ExtractArcGisBounds(file, CancellationToken.None);

		var result = Assert.IsType<OkObjectResult>(response);
		var bounds = Assert.IsType<PdfGeospatialBounds>(result.Value);
		Assert.Equal(41, bounds.TopLatitude);
		Assert.Equal(40, bounds.BottomLatitude);
		Assert.Equal(-87, bounds.RightLongitude);
		Assert.Equal(-88, bounds.LeftLongitude);
	}

	[Fact]
	public async Task PdfControllerRejectsOversizedUploadsBeforeReading()
	{
		var file = new OversizedFormFile(RequestLimits.MaximumRequestBodyBytes + 1);
		var controller = new PdfGeospatialController(NullLogger<PdfGeospatialController>.Instance);

		var result = await controller.ExtractArcGisBounds(file, CancellationToken.None);

		Assert.IsType<ApiErrorResult<PayloadTooLargeError>>(result);
	}

	[Fact]
	public async Task ConfigureRegistersTheConfiguredCorsPolicy()
	{
		var builder = WebApplication.CreateBuilder(new WebApplicationOptions
		{
			EnvironmentName = Environments.Production
		});
		builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
		{
			["KeyVaultUrl"] = "https://example.vault.azure.net/",
			["EnvPrefix"] = "Test_",
			["Cors:PolicyName"] = "test-policy"
		});

		builder.Configure();
		await using var app = builder.Build();

		var policy = app.Services.GetRequiredService<IOptions<CorsOptions>>().Value.GetPolicy("test-policy");

		Assert.NotNull(policy);
	}

	private static async Task<InputFormatterResult> ReadXmlAsync(Stream body, CancellationToken cancellationToken = default)
	{
		var httpContext = new DefaultHttpContext();
		httpContext.Request.Body = body;
		httpContext.RequestAborted = cancellationToken;
		var context = new InputFormatterContext(
			httpContext,
			"model",
			new ModelStateDictionary(),
			new EmptyModelMetadataProvider().GetMetadataForType(typeof(TestXmlModel)),
			(stream, encoding) => new StreamReader(stream, encoding));

		return await new XmlInputFormatter<TestXmlModel>()
			.ReadRequestBodyAsync(context, Encoding.UTF8);
	}

	private static InitDepartureBoardTypeOfDay CreateTypeOfDay() => new()
	{
		ServiceJourneys = [],
		TypeOfDaysText = "weekday"
	};

	private static InitDepartureBoardServiceJourney CreateServiceJourney(string timeText) => new()
	{
		Route = new InitDepartureBoardRoute
		{
			HexColor = "#000000",
			Direction = "NORTH",
			HexTextColor = "#FFFFFF",
			Line = "1",
			Name = "Route"
		},
		Time = new InitDepartureBoardTime { Text = timeText },
		ServiceJourneyId = "journey",
		ServiceJourneyNumber = "1"
	};

	private static Time CreateTime(int hour, int minute, bool isAm = true) => new()
	{
		Text = $"{hour}:{minute:D2}",
		Hours = hour,
		Minutes = minute,
		IsAm = isAm,
		IsPm = !isAm
	};

	public class TestXmlModel
	{
		public string? Value { get; set; }
	}

	private sealed class TrackingMemoryStream(byte[] buffer) : MemoryStream(buffer)
	{
		public bool WasDisposed { get; private set; }

		protected override void Dispose(bool disposing)
		{
			WasDisposed = true;
			base.Dispose(disposing);
		}
	}

	private sealed class OversizedFormFile(long length) : IFormFile
	{
		public string ContentType => "application/pdf";
		public string ContentDisposition => string.Empty;
		public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();
		public long Length => length;
		public string Name => "file";
		public string FileName => "oversized.pdf";

		public void CopyTo(Stream target) => throw new NotSupportedException();

		public Task CopyToAsync(Stream target, CancellationToken cancellationToken = default) =>
			throw new NotSupportedException();

		public Stream OpenReadStream() => throw new InvalidOperationException("The oversized upload should not be opened.");
	}
}
