using System.Xml.Serialization;

namespace WebScheduleGenerator.Init.Serialization.ShelterBoardSchedule
{
	[Serializable, XmlType("SJFOOTNOTES")]
	public class InitDepartureBoardServiceJourneyFootnotes
	{
		[XmlElement("SJFOOTNOTE")]
		public string[]? Letters { get; set; }

		public InitDepartureBoardServiceJourneyFootnotes()
		{
			Letters = [];
		}
	}
}
