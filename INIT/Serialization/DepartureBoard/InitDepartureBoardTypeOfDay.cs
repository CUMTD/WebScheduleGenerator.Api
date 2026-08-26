using System.Xml.Serialization;

namespace WebScheduleGenerator.Init.Serialization.ShelterBoardSchedule
{
	[Serializable, XmlType("TYPE_OF_DAY")]
	public class InitDepartureBoardTypeOfDay
	{
		[XmlArray("SERVICE_JOURNEYS")]
		[XmlArrayItem("SERVICE_JOURNEY", IsNullable = false)]
		public required InitDepartureBoardServiceJourney[] ServiceJourneys { get; set; }

		[XmlElement("FOOTNOTE_EXPLANATION")]
		public string? FootnoteExplanation { get; set; }

		[XmlElement("FOOTNOTE")]
		public InitDepartureBoardFootnote[]? Footnotes { get; set; }

		[XmlAttribute("typeOfDay")]
		public byte TypeOfDay { get; set; }

		[XmlAttribute("typeOfDaysText")]
		public required string TypeOfDaysText { get; set; }
	}
}
