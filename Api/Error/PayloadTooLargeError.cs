namespace WebScheduleGenerator.Api.Errors;

public sealed class PayloadTooLargeError : ApiError
{
	public override int StatusCode => StatusCodes.Status413PayloadTooLarge;
	public override string Message { get; set; } = "The request exceeds the maximum allowed size.";
}
