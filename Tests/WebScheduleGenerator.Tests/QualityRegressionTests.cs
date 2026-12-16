using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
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
		var content = CreateClassicGeoPdf("[40 -88 41 -87]");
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
	public async Task PdfControllerExtractsBoundsFromCompressedObjectsAndIndirectCoordinates()
	{
		var content = CreateObjectStreamGeoPdf("[40 -88 41 -87]");
		using var stream = new MemoryStream(content);
		var file = new FormFile(stream, 0, stream.Length, "file", "compressed-bounds.pdf");
		var controller = new PdfGeospatialController(NullLogger<PdfGeospatialController>.Instance);

		var response = await controller.ExtractArcGisBounds(file, CancellationToken.None);

		var result = Assert.IsType<OkObjectResult>(response);
		var bounds = Assert.IsType<PdfGeospatialBounds>(result.Value);
		Assert.Equal(41, bounds.TopLatitude);
		Assert.Equal(40, bounds.BottomLatitude);
		Assert.Equal(-87, bounds.RightLongitude);
		Assert.Equal(-88, bounds.LeftLongitude);
	}

	[Theory]
	[InlineData("[1e309 0]")]
	[InlineData("[(not-a-number) -88]")]
	[InlineData("[40 -88 41]")]
	[InlineData("[100 -88 41 -87]")]
	[InlineData("[40 -181 41 -87]")]
	public async Task PdfControllerRejectsMalformedNonFiniteOrOutOfRangeCoordinateArrays(string coordinates)
	{
		var content = CreateClassicGeoPdf(coordinates);
		using var stream = new MemoryStream(content);
		var file = new FormFile(stream, 0, stream.Length, "file", "invalid-bounds.pdf");
		var controller = new PdfGeospatialController(NullLogger<PdfGeospatialController>.Instance);

		var response = await controller.ExtractArcGisBounds(file, CancellationToken.None);

		Assert.IsType<ApiErrorResult<BadRequestError>>(response);
	}

	[Fact]
	public async Task PdfControllerAcceptsGeographicCoordinateRangeBoundaries()
	{
		var content = CreateClassicGeoPdf("[90 -180 -90 180]");
		using var stream = new MemoryStream(content);
		var file = new FormFile(stream, 0, stream.Length, "file", "boundary-bounds.pdf");
		var controller = new PdfGeospatialController(NullLogger<PdfGeospatialController>.Instance);

		var response = await controller.ExtractArcGisBounds(file, CancellationToken.None);

		var result = Assert.IsType<OkObjectResult>(response);
		var bounds = Assert.IsType<PdfGeospatialBounds>(result.Value);
		Assert.Equal(90, bounds.TopLatitude);
		Assert.Equal(-90, bounds.BottomLatitude);
		Assert.Equal(180, bounds.RightLongitude);
		Assert.Equal(-180, bounds.LeftLongitude);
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

	private static byte[] CreateClassicGeoPdf(string coordinates)
	{
		var objects = new List<string>
		{
			"<< /Type /Catalog /Pages 2 0 R >>",
			"<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
			"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] /VP [4 0 R] >>",
			"<< /Type /Viewport /BBox [0 0 100 100] /Measure 5 0 R >>",
			$"<< /Type /Measure /Subtype /GEO /GPTS {coordinates} >>"
		};

		return BuildClassicPdf(objects);
	}

	private static byte[] CreateObjectStreamGeoPdf(string coordinates)
	{
		using var pdf = new MemoryStream();
		WriteAscii(pdf, "%PDF-1.5\n");

		var offsets = new Dictionary<int, long>();
		WriteObject(pdf, offsets, 1, "<< /Type /Catalog /Pages 2 0 R >>");
		WriteObject(pdf, offsets, 2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
		WriteObject(pdf, offsets, 3, "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] /VP [4 0 R] >>");
		WriteObject(pdf, offsets, 4, "<< /Type /Viewport /BBox [0 0 100 100] /Measure 6 0 R >>");

		var objectStreamHeader = "6 0 ";
		var objectStreamBody = $"<< /Type /Measure /Subtype /GEO /GPTS 7 0 R >>";
		var objectStreamBytes = Compress(Encoding.ASCII.GetBytes(objectStreamHeader + objectStreamBody));
		offsets[5] = pdf.Position;
		WriteAscii(pdf, $"5 0 obj\n<< /Type /ObjStm /N 1 /First {objectStreamHeader.Length} /Length {objectStreamBytes.Length} /Filter /FlateDecode >>\nstream\n");
		pdf.Write(objectStreamBytes);
		WriteAscii(pdf, "\nendstream\nendobj\n");
		WriteObject(pdf, offsets, 7, coordinates);

		var crossReferenceOffset = pdf.Position;
		var crossReferenceEntries = new byte[9 * 7];
		WriteCrossReferenceEntry(crossReferenceEntries, 0, 0, 0, ushort.MaxValue);
		for (var objectNumber = 1; objectNumber <= 5; objectNumber++)
		{
			WriteCrossReferenceEntry(crossReferenceEntries, objectNumber, 1, (uint)offsets[objectNumber], 0);
		}
		WriteCrossReferenceEntry(crossReferenceEntries, 6, 2, 5, 0);
		WriteCrossReferenceEntry(crossReferenceEntries, 7, 1, (uint)offsets[7], 0);
		WriteCrossReferenceEntry(crossReferenceEntries, 8, 1, (uint)crossReferenceOffset, 0);

		var compressedCrossReference = Compress(crossReferenceEntries);
		WriteAscii(pdf, $"8 0 obj\n<< /Type /XRef /Size 9 /Root 1 0 R /W [1 4 2] /Index [0 9] /Length {compressedCrossReference.Length} /Filter /FlateDecode >>\nstream\n");
		pdf.Write(compressedCrossReference);
		WriteAscii(pdf, $"\nendstream\nendobj\nstartxref\n{crossReferenceOffset}\n%%EOF\n");
		return pdf.ToArray();
	}

	private static byte[] BuildClassicPdf(IReadOnlyList<string> objects)
	{
		using var pdf = new MemoryStream();
		WriteAscii(pdf, "%PDF-1.7\n");
		var offsets = new long[objects.Count + 1];
		for (var i = 0; i < objects.Count; i++)
		{
			offsets[i + 1] = pdf.Position;
			WriteAscii(pdf, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
		}

		var crossReferenceOffset = pdf.Position;
		WriteAscii(pdf, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
		for (var i = 1; i < offsets.Length; i++)
		{
			WriteAscii(pdf, $"{offsets[i].ToString("D10", CultureInfo.InvariantCulture)} 00000 n \n");
		}

		WriteAscii(pdf, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{crossReferenceOffset}\n%%EOF\n");
		return pdf.ToArray();
	}

	private static void WriteObject(Stream pdf, IDictionary<int, long> offsets, int number, string value)
	{
		offsets[number] = pdf.Position;
		WriteAscii(pdf, $"{number} 0 obj\n{value}\nendobj\n");
	}

	private static void WriteCrossReferenceEntry(byte[] entries, int objectNumber, byte type, uint field2, ushort field3)
	{
		var offset = objectNumber * 7;
		entries[offset] = type;
		BinaryPrimitives.WriteUInt32BigEndian(entries.AsSpan(offset + 1, 4), field2);
		BinaryPrimitives.WriteUInt16BigEndian(entries.AsSpan(offset + 5, 2), field3);
	}

	private static byte[] Compress(byte[] input)
	{
		using var output = new MemoryStream();
		using (var compressor = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
		{
			compressor.Write(input);
		}

		return output.ToArray();
	}

	private static void WriteAscii(Stream output, string value) =>
		output.Write(Encoding.ASCII.GetBytes(value));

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
