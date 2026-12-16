using Microsoft.AspNetCore.Mvc;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Exceptions;
using UglyToad.PdfPig.Tokens;
using WebScheduleGenerator.Api.Errors;
using WebScheduleGenerator.Api.Models;
using WebScheduleGenerator.Api;

namespace WebScheduleGenerator.Api.Controllers;

[Route("api/pdf")]
[ApiController]
public class PdfGeospatialController(ILogger<PdfGeospatialController> logger) : ControllerBase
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

		var pdfStream = new MemoryStream((int)file.Length);
		try
		{
			using var stream = file.OpenReadStream();
			await stream.CopyToAsync(pdfStream, cancellationToken).ConfigureAwait(false);
			pdfStream.Position = 0;
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			pdfStream.Dispose();
			throw;
		}
		catch (Exception ex)
		{
			pdfStream.Dispose();
			logger.LogError(ex, "failed to read uploaded PDF");
			return new ApiErrorResult<ServerError>(new ServerError(System.Net.HttpStatusCode.InternalServerError, "Failed to read uploaded PDF"));
		}

		using (pdfStream)
		{
			var latitudes = new List<double>();
			var longitudes = new List<double>();
			try
			{
				using var document = PdfDocument.Open(pdfStream);
				var structure = document.Structure;
				var pageTree = GetResolved<DictionaryToken>(structure.Catalog.CatalogDictionary, "Pages", structure);
				if (pageTree is null)
				{
					return new ApiErrorResult<BadRequestError>(new BadRequestError
					{
						Message = "No ArcGIS geospatial boundary metadata was found in the PDF."
					});
				}

				foreach (var pageDictionary in EnumeratePageDictionaries(pageTree, structure))
				{
					var viewports = GetResolved<ArrayToken>(pageDictionary, "VP", structure);
					if (viewports is null)
					{
						continue;
					}

					foreach (var viewportToken in viewports.Data)
					{
						var viewport = ResolveToken(viewportToken, structure) as DictionaryToken;
						var measure = viewport is null
							? null
							: GetResolved<DictionaryToken>(viewport, "Measure", structure);
						var subtype = measure is null
							? null
							: GetResolved<NameToken>(measure, "Subtype", structure);
						if (measure is null || subtype?.Data != "GEO")
						{
							continue;
						}

						var coordinates = GetResolved<ArrayToken>(measure, "GPTS", structure);
						if (coordinates is null)
						{
							continue;
						}

						if (coordinates.Length < 2 || coordinates.Length % 2 != 0)
						{
							return new ApiErrorResult<BadRequestError>(new BadRequestError
							{
								Message = "ArcGIS coordinate metadata in the PDF is malformed."
							});
						}

						var values = new double[coordinates.Length];
						for (var i = 0; i < coordinates.Length; i++)
						{
							var coordinateToken = ResolveToken(coordinates[i], structure);
							if (coordinateToken is not NumericToken numeric || !double.IsFinite(numeric.Double))
							{
								return new ApiErrorResult<BadRequestError>(new BadRequestError
								{
									Message = "ArcGIS coordinate metadata in the PDF contains an invalid coordinate."
								});
							}

							values[i] = numeric.Double;
						}

						for (var i = 0; i < values.Length; i += 2)
						{
							var latitude = values[i];
							var longitude = values[i + 1];
							if (latitude is < -90 or > 90 || longitude is < -180 or > 180)
							{
								return new ApiErrorResult<BadRequestError>(new BadRequestError
								{
									Message = "ArcGIS coordinate metadata in the PDF contains a coordinate outside the valid latitude/longitude ranges."
								});
							}

							latitudes.Add(latitude);
							longitudes.Add(longitude);
						}
					}
				}
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				throw;
			}
			catch (PdfDocumentFormatException ex)
			{
				logger.LogWarning(ex, "uploaded file is not a readable PDF");
				return new ApiErrorResult<BadRequestError>(new BadRequestError
				{
					Message = "Uploaded file is not a valid PDF."
				});
			}
			catch (PdfDocumentEncryptedException ex)
			{
				logger.LogWarning(ex, "uploaded PDF is encrypted");
				return new ApiErrorResult<BadRequestError>(new BadRequestError
				{
					Message = "Encrypted PDFs are not supported."
				});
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
	}

	private static IEnumerable<DictionaryToken> EnumeratePageDictionaries(DictionaryToken pageTree, Structure structure)
	{
		var pending = new Stack<DictionaryToken>();
		var visited = new HashSet<DictionaryToken>(ReferenceEqualityComparer.Instance);
		pending.Push(pageTree);

		while (pending.TryPop(out var dictionary))
		{
			if (!visited.Add(dictionary))
			{
				continue;
			}

			var type = GetResolved<NameToken>(dictionary, "Type", structure);
			if (type?.Data == "Page")
			{
				yield return dictionary;
				continue;
			}

			var children = GetResolved<ArrayToken>(dictionary, "Kids", structure);
			if (children is null)
			{
				continue;
			}

			foreach (var child in children.Data)
			{
				if (ResolveToken(child, structure) is DictionaryToken childDictionary)
				{
					pending.Push(childDictionary);
				}
			}
		}
	}

	private static T? GetResolved<T>(DictionaryToken dictionary, string key, Structure structure)
		where T : class, IToken =>
		dictionary.TryGet(NameToken.Create(key), out var token)
			? ResolveToken(token, structure) as T
			: null;

	private static IToken ResolveToken(IToken token, Structure structure)
	{
		var visited = new HashSet<IndirectReference>();
		while (true)
		{
			if (token is IndirectReferenceToken reference)
			{
				if (!visited.Add(reference.Data))
				{
					return token;
				}

				token = structure.GetObject(reference.Data);
			}
			else if (token is ObjectToken objectToken)
			{
				token = objectToken.Data;
			}
			else
			{
				return token;
			}
		}
	}
}
