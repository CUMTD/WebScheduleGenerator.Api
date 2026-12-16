using Microsoft.AspNetCore.Mvc;
using Mtd.Stopwatch.Core.Entities.Schedule;
using Mtd.Stopwatch.Core.Repositories.Schedule;
using WebScheduleGenerator.Api.Errors;
using WebScheduleGenerator.Api;
using WebScheduleGenerator.Core;
using WebScheduleGenerator.Core.Entities.DepartureBoard;
using WebScheduleGenerator.Init.Serialization.ShelterBoardSchedule;

namespace WebScheduleGenerator.Api.Controllers;

[Route("api/shelterboard/generate")]
[ApiController]
public class ShelterboardScheduleController(IScheduleConverter<InitDepartureBoard, DepartureBoard> scheduleConverter, IDaytypeRepository<IReadOnlyCollection<Daytype>> daytypeRepository, ILogger<ShelterboardScheduleController> logger) : ControllerBase
{
	private readonly IDaytypeRepository<IReadOnlyCollection<Daytype>> _daytypeRepository = daytypeRepository ?? throw new ArgumentNullException(nameof(daytypeRepository));
	// todo: group by publicroutegroup for hopper
	// todo: warn when an alt stoptime is found with no footnotes
	[HttpPost, HttpOptions, HttpHead, Consumes("multipart/form-data"), Route("file")]
	[ProducesResponseType<DepartureBoard>(StatusCodes.Status200OK, "application/json")]
	[ProducesResponseType<UnauthorizedError>(StatusCodes.Status401Unauthorized, "application/json")]
	[ProducesResponseType<BadRequestError>(StatusCodes.Status400BadRequest, "application/json")]
	[ProducesResponseType<PayloadTooLargeError>(StatusCodes.Status413PayloadTooLarge, "application/json")]
	[ProducesResponseType<ServerError>(StatusCodes.Status500InternalServerError, "application/json")]
	[RequestSizeLimit(RequestLimits.MaximumRequestBodyBytes)]
	public async Task<IActionResult> ProcessShelterBoardXml(IFormFile file, CancellationToken cancellationToken)
	{
		if (file == null || file.Length == 0)
		{
			return new ApiErrorResult<BadRequestError>(new BadRequestError());
		}

		if (file.Length > RequestLimits.MaximumRequestBodyBytes)
		{
			return new ApiErrorResult<PayloadTooLargeError>(new PayloadTooLargeError());
		}

		DepartureBoard result;
		try
		{
			using var stream = file.OpenReadStream();
			result = await scheduleConverter.ConvertScheduleAsync(stream, cancellationToken).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			throw;
		}
		catch (InvalidDataException ex)
		{
			logger.LogWarning(ex, "invalid shelter board XML upload");
			return new ApiErrorResult<BadRequestError>(new BadRequestError { Message = "The uploaded XML is invalid." });
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "failed to convert XML");
			return new ApiErrorResult<ServerError>(new ServerError(System.Net.HttpStatusCode.InternalServerError, "Failed to convert XML"));
		}

		return Ok(result);
	}

	[HttpPost, HttpOptions, HttpHead, Consumes("application/xml"), Route("xml")]
	[ProducesResponseType(typeof(DepartureBoard), StatusCodes.Status200OK, contentType: "application/json")]
	[ProducesResponseType(typeof(UnauthorizedError), StatusCodes.Status401Unauthorized, contentType: "application/json")]
	[ProducesResponseType(typeof(BadRequestError), StatusCodes.Status400BadRequest, contentType: "application/json")]
	[ProducesResponseType(typeof(PayloadTooLargeError), StatusCodes.Status413PayloadTooLarge, contentType: "application/json")]
	[ProducesResponseType(typeof(ServerError), StatusCodes.Status500InternalServerError, contentType: "application/json")]
	[RequestSizeLimit(RequestLimits.MaximumRequestBodyBytes)]
	public async Task<IActionResult> ProcessShelterBoardXml([FromBody] InitDepartureBoard xml, CancellationToken cancellationToken)
	{
		if (xml == null)
		{
			return new ApiErrorResult<BadRequestError>(new BadRequestError());
		}

		DepartureBoard result;
		try
		{
			result = await scheduleConverter.ConvertScheduleAsync(xml, cancellationToken).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			throw;
		}
		catch (InvalidDataException ex)
		{
			logger.LogWarning(ex, "invalid shelter board XML body");
			return new ApiErrorResult<BadRequestError>(new BadRequestError { Message = "The XML request is invalid." });
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "failed to convert XML");
			return new ApiErrorResult<ServerError>(new ServerError(System.Net.HttpStatusCode.InternalServerError, "Failed to convert XML"));
		}

		return Ok(result);
	}

	[HttpGet("daytypes")]
	[ProducesResponseType(typeof(IReadOnlyCollection<Daytype>), StatusCodes.Status200OK, contentType: "application/json")]
	public async Task<IActionResult> GetDaytypes(CancellationToken cancellationToken)
	{
		var daytypes = await _daytypeRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
		return Ok(daytypes);
	}
}
