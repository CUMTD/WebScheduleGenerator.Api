using System.Xml.Serialization;

namespace WebScheduleGenerator.Init.Serialization.ShelterBoardSchedule;

[Serializable, XmlType("TYPE_OF_DAY")]
public class InitDepartureBoardTypeOfDay
{
	[XmlArray("SERVICE_JOURNEYS")]
	[XmlArrayItem("SERVICE_JOURNEY", IsNullable = false)]
	public required InitDepartureBoardServiceJourney[] ServiceJourneys { get; set; }

	/*
	// For "v1" XML files:
	[XmlArray("FOOTNOTE_EXPLANATION")]
	[XmlArrayItem("FOOTNOTE")]
	public InitDepartureBoardFootnote[]? Footnotes { get; set; }
	*/

	/*
	// All the relevant data is already captured by FOOTNOTE elements, so we don't need the
	// FOOTNOTE_EXPLANATION too. If it becomes needed, this will need to be rewritten: its
	// children are FOOTNOTEs, not strings.
	[XmlElement("FOOTNOTE_EXPLANATION")]
	public string? FootnoteExplanation { get; set; }
	*/

	[XmlElement("FOOTNOTE")]
	public InitDepartureBoardFootnote[]? Footnotes { get; set; }

	[XmlAttribute("typeOfDay")]
	public byte TypeOfDay { get; set; }

	[XmlAttribute("typeOfDaysText")]
	public required string TypeOfDaysText { get; set; }
}
