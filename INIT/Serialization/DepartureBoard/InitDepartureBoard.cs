using System.Xml.Serialization;

namespace WebScheduleGenerator.Init.Serialization.ShelterBoardSchedule
{
	[Serializable, XmlRoot(ElementName = "TIMETABLE", Namespace = "", IsNullable = false)]
	public class InitDepartureBoard
	{
		[XmlElement("DEPARTUREBOARD")]
		public required InitDepartureBoardInfo DepartureBoard { get; set; }
	}
}

