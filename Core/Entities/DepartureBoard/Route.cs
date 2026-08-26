namespace WebScheduleGenerator.Core.Entities.DepartureBoard
{
	public class Route
	{
		public string? DirectionLong { get; set; }
		public string? DirectionShort { get; set; }

		public string? Number { get; set; }
		

		public required string Name { get; set; }
		public required string HexColor { get; set; }
		public required string HexTextColor { get; set; }

      public required TimeEntry[] Times { get; set; }
	}
}
