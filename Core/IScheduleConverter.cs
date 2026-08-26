namespace WebScheduleGenerator.Core
{
	public interface IScheduleConverter<TSchedule, TResult> where TSchedule : class
	{
		Task<TResult> ConvertScheduleAsync(TSchedule schedule, CancellationToken cancellationToken);
		Task<TResult> ConvertScheduleAsync(Stream schedule, CancellationToken cancellationToken);


	}
}
