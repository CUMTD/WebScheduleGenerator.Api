using System.Xml.Serialization;

namespace WebScheduleGenerator.Init.Serialization.ShelterBoardSchedule
{
	[Serializable, XmlType("FOOTNOTE")]
	public class InitDepartureBoardFootnote
	{
		[XmlElement("SYMBOL")]
		public required string Symbol { get; set; }

		[XmlElement("TEXT")]
		public required string Text { get; set; }
	}
}
