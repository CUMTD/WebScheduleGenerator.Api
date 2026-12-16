using Microsoft.Extensions.Options;
using WebScheduleGenerator.Api.Config;

namespace WebScheduleGenerator.Api.Extensions;

internal static class WebApplicationExtensions
{
	public static WebApplication StartApp(this WebApplication app)
	{
		if (app.Environment.IsProduction())
		{
			_ = app.UseHsts();
		}

		_ = app.UseHttpsRedirection();
		_ = app.UseDefaultFiles();
		_ = app.UseStaticFiles();

		_ = app.UseRouting();

		var cors = app.Services.GetRequiredService<IOptions<Cors>>().Value ?? throw new ArgumentException("No Cors options registred");
		_ = app.UseCors(cors.PolicyName);

		_ = app.MapHealthChecks("/healthz");

		_ = app.MapOpenApi("/swagger/{documentName}/swagger.json");

		_ = app.MapControllers();

		return app;
	}


}
