using System.Xml;
using System.Xml.Serialization;
using WebScheduleGenerator.Init.Serialization.WebSchedule;

namespace WebScheduleGenerator.Init;

public class InitXmlParser
{
	private const long MaximumXmlCharacters = 50L * 1024 * 1024;
	private static readonly XmlSerializer Serializer = new(typeof(InitTimetable));

	public static InitTimetable Deserialize(Stream stream)
	{
		using var reader = XmlReader.Create(stream, CreateXmlReaderSettings());
		return Deserialize(reader);
	}

	public static InitTimetable Deserialize(string xml)
	{
		using var textReader = new StringReader(xml);
		using var reader = XmlReader.Create(textReader, CreateXmlReaderSettings());
		return Deserialize(reader);
	}

	private static InitTimetable Deserialize(XmlReader reader)
	{
		try
		{
			return Serializer.Deserialize(reader) is InitTimetable timetable
				? timetable
				: throw new InvalidDataException("The INIT XML did not contain a timetable.");
		}
		catch (InvalidOperationException ex)
		{
			throw new InvalidDataException("The INIT XML is malformed.", ex);
		}
		catch (XmlException ex)
		{
			throw new InvalidDataException("The INIT XML is malformed.", ex);
		}
	}

	private static XmlReaderSettings CreateXmlReaderSettings() => new()
	{
		DtdProcessing = DtdProcessing.Prohibit,
		XmlResolver = null,
		MaxCharactersInDocument = MaximumXmlCharacters
	};
}
