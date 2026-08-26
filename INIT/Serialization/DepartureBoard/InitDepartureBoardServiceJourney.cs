using System.Xml.Serialization;

namespace WebScheduleGenerator.Init.Serialization.ShelterBoardSchedule
{
	[Serializable, XmlType("SERVICE_JOURNEY")]
	public class InitDepartureBoardServiceJourney
	{
		[XmlElement("ROUTE")]
		public required InitDepartureBoardRoute Route { get; set; }

		[XmlElement("SJFOOTNOTES")]
		public InitDepartureBoardServiceJourneyFootnotes? Footnotes { get; set; }

		[XmlElement("SJTIME")]
		public required InitDepartureBoardTime Time { get; set; }

		[XmlAttribute("serviceJourneyID")]
		public required string ServiceJourneyId { get; set; }

		[XmlAttribute("serviceJourneyNumber")]
		public required string ServiceJourneyNumber { get; set; }
	}
}
