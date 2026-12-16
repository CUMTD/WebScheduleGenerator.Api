using System.Text;
using System.Xml;
using System.Xml.Serialization;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.Net.Http.Headers;

namespace WebScheduleGenerator.Api.Formatters;

public class XmlInputFormatter<T> : TextInputFormatter where T : class
{
	private static readonly XmlSerializer Serializer = new(typeof(T));

	public XmlInputFormatter()
	{
		SupportedMediaTypes.Add(MediaTypeHeaderValue.Parse("application/xml"));
		SupportedMediaTypes.Add(MediaTypeHeaderValue.Parse("text/xml"));

		SupportedEncodings.Add(Encoding.Default);
		SupportedEncodings.Add(Encoding.UTF8);
		SupportedEncodings.Add(Encoding.Unicode);
		SupportedEncodings.Add(Encoding.ASCII);
	}

	public override bool CanRead(InputFormatterContext context) =>
		typeof(T).IsAssignableFrom(context.ModelType) && base.CanRead(context);

	public async override Task<InputFormatterResult> ReadRequestBodyAsync(InputFormatterContext context, Encoding encoding)
	{
		var httpContext = context.HttpContext;
		var cancellationToken = httpContext.RequestAborted;

		try
		{
			using var streamReader = new StreamReader(
				httpContext.Request.Body,
				encoding,
				detectEncodingFromByteOrderMarks: true,
				bufferSize: 1024,
				leaveOpen: true);
			var xmlString = await streamReader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
			using var stringReader = new StringReader(xmlString);
			using var xmlReader = XmlReader.Create(stringReader, new XmlReaderSettings
			{
				Async = false,
				DtdProcessing = DtdProcessing.Prohibit,
				XmlResolver = null,
				MaxCharactersInDocument = RequestLimits.MaximumRequestBodyBytes
			});

			var result = Serializer.Deserialize(xmlReader) as T;
			return await InputFormatterResult.SuccessAsync(result).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			throw;
		}
		catch (Exception ex) when (ex is InvalidOperationException or XmlException)
		{
			context.ModelState.TryAddModelError(context.ModelName, "The XML request is malformed.");
			return await InputFormatterResult.FailureAsync().ConfigureAwait(false);
		}
	}
}
