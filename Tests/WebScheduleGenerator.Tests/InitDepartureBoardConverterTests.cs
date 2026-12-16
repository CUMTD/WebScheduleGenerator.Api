using System.Text;
using WebScheduleGenerator.Core.Entities.DepartureBoard;
using WebScheduleGenerator.Init;
using WebScheduleGenerator.Init.Serialization.ShelterBoardSchedule;

namespace WebScheduleGenerator.Tests;

public class InitDepartureBoardConverterTests
{
	[Fact]
	public void DeserializeReadsTheRepresentativeShelterBoard()
	{
		using var stream = File.OpenRead(GetFixturePath("CONWYCRL_ShelterBoard_CONWYCRL_1.xml"));

		var timetable = InitDepartureBoardConverter.Deserialize(stream);

		Assert.Equal("21.12.2025", timetable.DepartureBoard.Validity);
		Assert.Equal("CONWYCRL:1", timetable.DepartureBoard.Stop.StopId);
		Assert.Equal("Congressional Way at Carle", timetable.DepartureBoard.Stop.Name);
		var typeOfDay = Assert.Single(timetable.DepartureBoard.TypeOfDays);
		Assert.Equal("MF", typeOfDay.TypeOfDaysText);
		Assert.Equal(22, typeOfDay.ServiceJourneys.Length);
		Assert.Equal("06.45A", typeOfDay.ServiceJourneys[0].Time.Text);
	}

	[Fact]
	public void DeserializeReadsHighVolumeShelterBoardExports()
	{
		using var stream = File.OpenRead(GetFixturePath("WRTCHAL_WRTCHAL_4.xml"));

		var timetable = InitDepartureBoardConverter.Deserialize(stream);

		Assert.Equal(990, timetable.DepartureBoard.TypeOfDays.Sum(day => day.ServiceJourneys.Length));
	}

	[Fact]
	public void TimeConversionHandlesEveryJourneyInTheHighVolumeExport()
	{
		using var stream = File.OpenRead(GetFixturePath("WRTCHAL_WRTCHAL_4.xml"));
		var timetable = InitDepartureBoardConverter.Deserialize(stream);
		var converted = timetable.DepartureBoard.TypeOfDays
			.SelectMany(typeOfDay => typeOfDay.ServiceJourneys
				.Select(journey => InitDepartureBoardConverter.TimeToEntityTime(typeOfDay, journey)))
			.ToArray();

		Assert.Equal(990, converted.Length);
		Assert.All(converted, time =>
			Assert.True(time.IsDashed || time.Text is not null && time.Hours is >= 1 and <= 12 && time.Minutes is >= 0 and <= 59));
	}

	[Fact]
	public void DeserializeReadsMinimalAlternateRouteShelterBoard()
	{
		using var stream = File.OpenRead(GetFixturePath("NEILCD_NEILCD_1.xml"));

		var timetable = InitDepartureBoardConverter.Deserialize(stream);

		var journey = Assert.Single(Assert.Single(timetable.DepartureBoard.TypeOfDays).ServiceJourneys);
		Assert.Equal("YELLOW ALT", journey.Route.Name);
		Assert.Equal("15.12P", journey.Time.Text);
	}

	[Theory]
	[InlineData("12.00A", "12:00", true, false, 12, 0)]
	[InlineData("12.00P", "12:00", false, true, 12, 0)]
	[InlineData("13.10P", "1:10", false, true, 1, 10)]
	[InlineData("00.15", "12:15", true, false, 12, 15)]
	public void TimeParserNormalizesClockValues(
		string input,
		string expectedText,
		bool expectedAm,
		bool expectedPm,
		int expectedHours,
		int expectedMinutes)
	{
		var time = InitDepartureBoardConverter.TimeToEntityTime(
			CreateTypeOfDay(),
			CreateServiceJourney(input));

		Assert.Equal(expectedText, time.Text);
		Assert.Equal(expectedAm, time.IsAm);
		Assert.Equal(expectedPm, time.IsPm);
		Assert.Equal(expectedHours, time.Hours);
		Assert.Equal(expectedMinutes, time.Minutes);
	}

	[Fact]
	public void TimeParserPreservesDashedTimes()
	{
		var time = InitDepartureBoardConverter.TimeToEntityTime(
			CreateTypeOfDay(),
			CreateServiceJourney("-----"));

		Assert.Equal("-----", time.Text);
		Assert.True(time.IsDashed);
		Assert.False(time.IsAm);
		Assert.False(time.IsPm);
	}

	[Theory]
	[InlineData("7:15 PM")]
	[InlineData("7.60P")]
	[InlineData("noon")]
	public void TimeParserRejectsMalformedValues(string input)
	{
		Assert.Throws<InvalidDataException>(() =>
			InitDepartureBoardConverter.TimeToEntityTime(CreateTypeOfDay(), CreateServiceJourney(input)));
	}

	[Fact]
	public void TimeParserResolvesMatchingFootnotesAndIgnoresUnknownSymbols()
	{
		var typeOfDay = CreateTypeOfDay();
		typeOfDay.Footnotes =
		[
			new InitDepartureBoardFootnote { Symbol = "A", Text = "School days only" }
		];
		var journey = CreateServiceJourney("7.15P");
		journey.Footnotes = new InitDepartureBoardServiceJourneyFootnotes { Letters = ["A", "?"] };

		var time = InitDepartureBoardConverter.TimeToEntityTime(typeOfDay, journey);

		Assert.Collection(
			time.Footnotes!,
			footnote =>
			{
				Assert.Equal("A", footnote.Symbol);
				Assert.Equal("School days only", footnote.Text);
			});
	}

	[Fact]
	public void DeserializeRejectsMalformedAndUnsafeXml()
	{
		Assert.Throws<InvalidDataException>(() =>
			InitDepartureBoardConverter.Deserialize(new MemoryStream(Encoding.UTF8.GetBytes("<TIMETABLE>"))));
		Assert.Throws<InvalidDataException>(() =>
			InitDepartureBoardConverter.Deserialize(new MemoryStream(Encoding.UTF8.GetBytes(
				"<!DOCTYPE TIMETABLE [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><TIMETABLE>&x;</TIMETABLE>"))));
	}

	private static InitDepartureBoardTypeOfDay CreateTypeOfDay() => new()
	{
		ServiceJourneys = [],
		TypeOfDaysText = "weekday"
	};

	private static InitDepartureBoardServiceJourney CreateServiceJourney(string timeText) => new()
	{
		Route = new InitDepartureBoardRoute
		{
			HexColor = "#000000",
			Direction = "NORTH",
			HexTextColor = "#FFFFFF",
			Line = "1",
			Name = "Route"
		},
		Time = new InitDepartureBoardTime { Text = timeText },
		ServiceJourneyId = "journey",
		ServiceJourneyNumber = "1"
	};

	private static string GetFixturePath(string fileName) =>
		Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName);
}
