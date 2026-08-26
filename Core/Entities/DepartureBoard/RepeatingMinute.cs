namespace WebScheduleGenerator.Core.Entities.DepartureBoard
{
	public class RepeatingMinute
	{
		public required int Minute { get; set; }
		public required bool IsHopper { get; set; }
      public bool UiOnly { get; set; }
		public required Footnote[] Footnotes { get; set; }
	}
}
