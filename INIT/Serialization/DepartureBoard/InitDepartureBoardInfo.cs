using System.Xml.Serialization;

namespace WebScheduleGenerator.Init.Serialization.ShelterBoardSchedule
{
	[Serializable, XmlType("DEPARTUREBOARD")]
	public class InitDepartureBoardInfo
	{
		[XmlElement("VALIDITY")]
		public required string Validity { get; set; }

		[XmlElement("STOP")]
		public required InitDepartureBoardStop Stop { get; set; }

		[XmlElement("TYPE_OF_DAY")]
		public required InitDepartureBoardTypeOfDay[] TypeOfDays { get; set; }
	}
}
