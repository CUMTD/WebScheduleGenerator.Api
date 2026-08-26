using System.Xml.Serialization;

namespace WebScheduleGenerator.Init.Serialization.ShelterBoardSchedule
{
	[Serializable, XmlType("SJTIME")]
	public class InitDepartureBoardTime
	{
		[XmlText]
		public required string Text { get; set; }
	}
}
