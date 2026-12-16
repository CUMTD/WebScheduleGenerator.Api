namespace WebScheduleGenerator.Core.Entities.DepartureBoard
{
	public class DayTimePart
	{
		public required string Id { get; set; }
		public required string DayTimePartName { get; set; }
		public required Route[] Routes { get; set; }
	}
}
