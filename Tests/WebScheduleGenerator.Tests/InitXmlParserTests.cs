using WebScheduleGenerator.Init;
using WebScheduleGenerator.Init.Serialization.WebSchedule;

namespace WebScheduleGenerator.Tests;

public class InitXmlParserTests
{
	[Fact]
	public void DeserializeStringReadsTheRepresentativeRouteSchedule()
	{
		var xml = File.ReadAllText(GetFixturePath("Brown_9_BROWN_WEEKDAY.xml"));

		var timetable = InitXmlParser.Deserialize(xml);

		Assert.Equal("9 BROWN WEEKDAY", timetable.Route.RouteInfo.Name);
		Assert.Equal("20.12.2009", timetable.Route.Validity);
		Assert.Equal(2, timetable.Route.Directions.Length);
		Assert.Equal("CLOCKWISE", timetable.Route.Directions[0].ShortDirection);
		Assert.Equal(11, timetable.Route.Directions[0].Daytype.Stops.Length);
		Assert.Equal(10, timetable.Route.Directions[1].Daytype.Stops.Length);
		Assert.All(timetable.Route.Directions, direction =>
			Assert.All(direction.Daytype.ServiceJournies, journey =>
				Assert.Equal(direction.Daytype.Stops.Length, journey.Times.Length)));
	}

	[Fact]
	public void DeserializeStreamReadsTheRepresentativeRouteSchedule()
	{
		using var stream = File.OpenRead(GetFixturePath("Brown_9_BROWN_WEEKDAY.xml"));

		var timetable = InitXmlParser.Deserialize(stream);

		Assert.Equal("9 BROWN WEEKDAY", timetable.Route.RouteInfo.Name);
		Assert.Equal(2, timetable.Route.Directions.Length);
	}

	[Theory]
	[InlineData("")]
	[InlineData("<UNEXPECTED_ROOT />")]
	[InlineData("<TIMETABLE>")]
	public void DeserializeRejectsInvalidDocuments(string xml)
	{
		Assert.Throws<InvalidDataException>(() => InitXmlParser.Deserialize(xml));
	}

	private static string GetFixturePath(string fileName) =>
		Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName);
}
