using System.Xml.Serialization;

namespace WebScheduleGenerator.Init.Serialization.ShelterBoardSchedule
{
	[Serializable, XmlType("ROUTE")]
	public class InitDepartureBoardRoute
	{
		[XmlAttribute("color")]
		public required string HexColor { get; set; }

		[XmlAttribute("direction")]
		public required string Direction { get; set; }

		[XmlAttribute("fontcol")]
		public required string HexTextColor { get; set; }

		[XmlAttribute("line")]
		public required string Line { get; set; }

		[XmlText]
		public required string Name { get; set; }
	}
}
