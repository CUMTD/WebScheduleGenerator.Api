
using Mtd.Stopwatch.Core.Entities.Schedule;

namespace WebScheduleGenerator.Core.Entities.DepartureBoard
{
	public class DepartureBoard
	{
		public required Stop Stop { get; set; }
		public required DayType[] DayTypes { get; set; }
		public required Footnote[] Footnotes { get; set; }
		public required string Validity { get; set; }

		public required IReadOnlyCollection<ShelterBoard> ShelterBoards { get; set; }
	}
}
