using System.Xml.Serialization;

namespace WebScheduleGenerator.Init.Serialization.ShelterBoardSchedule
{
	[Serializable, XmlType("STOP")]
	public class InitDepartureBoardStop
	{
		[XmlAttribute("sms")]
		public required string SmsCode { get; set; }

		[XmlAttribute("stopID")]
		public required string StopId { get; set; }

		[XmlAttribute("stopNumber")]
		public int StopNumber { get; set; }

		[XmlAttribute("stopPoint")]
		public bool IsStopPoint { get; set; }

		[XmlAttribute("tpID")]
		public required string TimePointId { get; set; }

		[XmlText]
		public required string Name { get; set; }
	}
}
