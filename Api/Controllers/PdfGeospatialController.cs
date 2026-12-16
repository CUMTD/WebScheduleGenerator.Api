using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using WebScheduleGenerator.Api.Errors;
using WebScheduleGenerator.Api.Models;
using WebScheduleGenerator.Api;

namespace WebScheduleGenerator.Api.Controllers;

[Route("api/pdf")]
[ApiController]
public partial class PdfGeospatialController(ILogger<PdfGeospatialController> logger) : ControllerBase
{
	[HttpPost, HttpOptions, HttpHead, Consumes("multipart/form-data"), Route("arcgis-bounds")]
	[ProducesResponseType<PdfGeospatialBounds>(StatusCodes.Status200OK, "application/json")]
	[ProducesResponseType<BadRequestError>(StatusCodes.Status400BadRequest, "application/json")]
	[ProducesResponseType<PayloadTooLargeError>(StatusCodes.Status413PayloadTooLarge, "application/json")]
	[ProducesResponseType<ServerError>(StatusCodes.Status500InternalServerError, "application/json")]
	[RequestSizeLimit(RequestLimits.MaximumRequestBodyBytes)]
	public async Task<IActionResult> ExtractArcGisBounds(IFormFile file, CancellationToken cancellationToken)
	{
		if (file == null || file.Length == 0)
		{
			return new ApiErrorResult<BadRequestError>(new BadRequestError
			{
				Message = "A PDF file is required."
			});
		}

		if (file.Length > RequestLimits.MaximumRequestBodyBytes)
		{
			return new ApiErrorResult<PayloadTooLargeError>(new PayloadTooLargeError());
		}

		string pdfContent;
		try
		{
			using var stream = file.OpenReadStream();
			using var reader = new StreamReader(stream, Encoding.Latin1, detectEncodingFromByteOrderMarks: false);
			pdfContent = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			throw;
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "failed to read uploaded PDF");
			return new ApiErrorResult<ServerError>(new ServerError(System.Net.HttpStatusCode.InternalServerError, "Failed to read uploaded PDF"));
		}

		if (!pdfContent.StartsWith("%PDF-", StringComparison.Ordinal))
		{
			return new ApiErrorResult<BadRequestError>(new BadRequestError
			{
				Message = "Uploaded file is not a valid PDF."
			});
		}

		var latitudes = new List<double>();
		var longitudes = new List<double>();

		foreach (Match match in GptsArrayRegex().Matches(pdfContent))
		{
			var coordinatesText = match.Groups["coords"].Value;
			var values = NumberRegex()
				.Matches(coordinatesText)
				.Select(m => m.Value)
				.Select(value => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedValue) ? (double?)parsedValue : null)
				.Where(value => value.HasValue)
				.Select(value => value!.Value)
				.ToArray();

			if (values.Length < 2 || values.Length % 2 != 0)
			{
				continue;
			}

			for (var i = 0; i < values.Length; i += 2)
			{
				latitudes.Add(values[i]);
				longitudes.Add(values[i + 1]);
			}
		}

		if (latitudes.Count == 0 || longitudes.Count == 0)
		{
			return new ApiErrorResult<BadRequestError>(new BadRequestError
			{
				Message = "No ArcGIS geospatial boundary metadata was found in the PDF."
			});
		}

		var result = new PdfGeospatialBounds(
			TopLatitude: latitudes.Max(),
			BottomLatitude: latitudes.Min(),
			RightLongitude: longitudes.Max(),
			LeftLongitude: longitudes.Min());

		return Ok(result);
	}

	[GeneratedRegex(@"/GPTS\s*\[(?<coords>[^\]]+)\]", RegexOptions.CultureInvariant)]
	private static partial Regex GptsArrayRegex();

	[GeneratedRegex(@"[-+]?\d*\.?\d+(?:[eE][-+]?\d+)?", RegexOptions.CultureInvariant)]
	private static partial Regex NumberRegex();
}
