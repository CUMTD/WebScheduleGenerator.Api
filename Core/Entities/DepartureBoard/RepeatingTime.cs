namespace WebScheduleGenerator.Core.Entities.DepartureBoard
{
	public class RepeatingTime : TimeEntry
	{
		public required TimeEntry Begin { get; set; }
		public required TimeEntry End { get; set; }
       public bool UiOnly { get; set; }
		public int? IntervalMinutes { get; set; }
		public required RepeatingMinute[] Minutes { get; set; }
	}
}
