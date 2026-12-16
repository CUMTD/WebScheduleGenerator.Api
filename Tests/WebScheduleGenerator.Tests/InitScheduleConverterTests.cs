using WebScheduleGenerator.Core.Entities.Schedule;
using WebScheduleGenerator.Init;
using WebScheduleGenerator.Init.Serialization.WebSchedule;

namespace WebScheduleGenerator.Tests;

public class InitScheduleConverterTests
{
	[Fact]
	public async Task ConvertStreamPreservesTheRealSchedulesDirectionsStopsAndJourneyRows()
	{
		var converter = new InitScheduleConverter();
		var parsed = InitXmlParser.Deserialize(File.ReadAllText(GetFixturePath("Brown_9_BROWN_WEEKDAY.xml")));
		using var stream = File.OpenRead(GetFixturePath("Brown_9_BROWN_WEEKDAY.xml"));

		var result = await converter.ConvertScheduleAsync(stream, CancellationToken.None);

		Assert.Equal(2, result.Count);
		var clockwise = result.First();
		Assert.Equal("9 BROWN WEEKDAY", clockwise.Route.Name);
		Assert.Equal("#825622", clockwise.Route.HexColor);
		Assert.Equal("CLOCKWISE", clockwise.Direction);
		Assert.Equal(11, clockwise.Stops.Length);
		Assert.Equal(parsed.Route.Directions[0].Daytype.ServiceJournies.Length, clockwise.Rows.Length);
		Assert.Equal("Parkland College", clockwise.Stops[0].Name);
		Assert.Equal(11, clockwise.Rows[0].Times.Length);
		Assert.Equal("6:11", clockwise.Rows[0].Times[8].Text);
		Assert.True(clockwise.Rows[0].Times[8].IsAm);

		var counterclockwise = result.Last();
		Assert.Equal("COUNTER-CLOCKWISE", counterclockwise.Direction);
		Assert.Equal(10, counterclockwise.Stops.Length);
		Assert.Equal(parsed.Route.Directions[1].Daytype.ServiceJournies.Length, counterclockwise.Rows.Length);
	}

	[Fact]
	public async Task ConvertScheduleCleansStopNamesAndMapsTimeFlagsAndFootnotes()
	{
		var schedule = CreateSchedule(
			new InitTime
			{
				Text = "8:05A",
				Footnotes = ["A", "#", "unknown"],
				ForegroundColor = "000000"
			},
			new InitTime { Text = "-----" },
			new InitTime { Text = "9:15p" });

		var result = await new InitScheduleConverter().ConvertScheduleAsync(schedule, CancellationToken.None);
		var timetable = Assert.Single(result);

		Assert.Equal("Central Station", timetable.Stops[0].Name);
		Assert.Equal("Platform 2", timetable.Stops[0].Parentheses);
		Assert.Equal("8:05", timetable.Rows[0].Times[0].Text);
		Assert.True(timetable.Rows[0].Times[0].IsAm);
		Assert.True(timetable.Rows[0].Times[0].IsHopper);
		Assert.Collection(
			timetable.Rows[0].Times[0].Footnotes!,
			footnote =>
			{
				Assert.Equal("A", footnote.Symbol);
				Assert.Equal("School days only", footnote.Text);
				Assert.Equal("A", footnote.Anchor);
			},
			footnote =>
			{
				Assert.Equal("🞛", footnote.Symbol);
				Assert.Equal("eor", footnote.Anchor);
			});
		Assert.True(timetable.Rows[0].Times[1].IsDashed);
		Assert.Null(timetable.Rows[0].Times[1].Text);
		Assert.Equal("9:15", timetable.Rows[0].Times[2].Text);
		Assert.True(timetable.Rows[0].Times[2].IsPm);
		Assert.Equal(["A", "🞛"], timetable.Footnotes.Select(footnote => footnote.Symbol));
	}

	[Fact]
	public async Task ConvertScheduleCreatesAnEmptyRowWhenAllTimesAreBlank()
	{
		var schedule = CreateSchedule(new InitTime { Text = null });

		var result = await new InitScheduleConverter().ConvertScheduleAsync(schedule, CancellationToken.None);
		var row = Assert.Single(Assert.Single(result).Rows);

		Assert.Empty(row.Times);
	}

	[Fact]
	public async Task ConvertScheduleRejectsIncompleteJourneyData()
	{
		var schedule = CreateSchedule(new InitTime { Text = "8:05A" });
		schedule.Route.Directions[0].Daytype.ServiceJournies[0].Times = null!;

		await Assert.ThrowsAsync<InvalidDataException>(
			() => new InitScheduleConverter().ConvertScheduleAsync(schedule, CancellationToken.None));
	}

	[Fact]
	public async Task ConvertSchedulePropagatesCancellation()
	{
		using var cancellation = new CancellationTokenSource();
		await cancellation.CancelAsync();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(
			() => new InitScheduleConverter().ConvertScheduleAsync(CreateSchedule(new InitTime { Text = "8:05A" }), cancellation.Token));
	}

	private static InitTimetable CreateSchedule(params InitTime[] times) => new()
	{
		Route = new InitRoute
		{
			RouteInfo = new InitRouteInfo
			{
				Name = "Test Route",
				HexColor = "#123456",
				HexTextColor = "#FFFFFF"
			},
			Validity = "01.01.2026",
			Directions =
			[
				new InitDirection
				{
					LongDirection = "Test Direction",
					ShortDirection = "NORTH",
					Daytype = new InitDaytype
					{
						ColumnInfo = new InitColumnInfo { Columns = [] },
						Stops =
						[
							new InitStop
							{
								Id = "CENTRAL",
								Name = "Central Station (Platform 2)",
								SmsCode = "1234",
								TimePointLetter = "A"
							}
						],
						SmsCodes = ["1234"],
						ServiceJournies =
						[
							new InitServiceJourney { Times = times }
						],
						AllFootnotes = new InitAllFootnotes
						{
							Footnotes =
							[
								new InitFootnote { Symbol = "A", Content = "School days only" },
								new InitFootnote { Symbol = "#", Content = "End of route" }
							]
						}
					}
				}
			]
		}
	};

	private static string GetFixturePath(string fileName) =>
		Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName);
}
