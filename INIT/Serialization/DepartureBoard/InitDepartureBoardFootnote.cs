using System.Xml.Serialization;

namespace WebScheduleGenerator.Init.Serialization.ShelterBoardSchedule;

[Serializable, XmlType("FOOTNOTE")]
public class InitDepartureBoardFootnote
{
	/*
	// Currently provided but not used
	[XmlAttribute("direction")]
	public required string Direction { get; set; }

	[XmlAttribute("routenum")]
	public required string RouteNum { get; set; }
	*/

	[XmlElement("SYMBOL")]
	public required string Symbol { get; set; }

	[XmlElement("TEXT")]
	public required string Text { get; set; }
}
