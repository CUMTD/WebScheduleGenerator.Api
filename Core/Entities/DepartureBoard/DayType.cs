namespace WebScheduleGenerator.Core.Entities.DepartureBoard
{
	public class DayType
	{
		public required string DayTypeName { get; set; }

		public required DayTimePart[] DayTimeParts { get; set; }

	}
}
