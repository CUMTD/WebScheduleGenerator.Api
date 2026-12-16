using System.Reflection;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Mtd.Stopwatch.Core.Entities.Schedule;
using Mtd.Stopwatch.Core.Repositories.Schedule;
using Mtd.Stopwatch.Core.Repositories.Transit;
using DbChildStop = Mtd.Stopwatch.Core.Entities.Transit.ChildStop;
using DbParentStop = Mtd.Stopwatch.Core.Entities.Transit.ParentStop;
using DbRoute = Mtd.Stopwatch.Core.Entities.Transit.Route;
using DbStop = Mtd.Stopwatch.Core.Entities.Transit.Stop;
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
	[InlineData("1.30P", "1:30", false, true, 1, 30)]
	[InlineData("12.10A", "12:10", true, false, 12, 10)]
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

	[Theory]
	[InlineData("12.10A", 10)]
	[InlineData("8.15A", 495)]
	[InlineData("11.00A", 660)]
	[InlineData("1.00P", 780)]
	[InlineData("1.30P", 810)]
	[InlineData("24.02A", 1442)]
	public void ServiceJourneySortKeyHonorsSuffixesAndExtendedHours(string timeText, int expectedMinutes)
	{
		var actual = InitDepartureBoardConverter.GetSortableServiceJourneyValue(CreateServiceJourney(timeText));

		Assert.Equal(expectedMinutes, actual);
	}

	[Fact]
	public void RouteGroupingAndDeduplicationKeysIncludeDirection()
	{
		var northbound = CreateServiceJourney("8.15A");
		var southbound = CreateServiceJourney("8.15A");
		southbound.Route.Direction = "SOUTH";

		Assert.NotEqual(
			InitDepartureBoardConverter.GetRouteDirectionKey(northbound.Route.Name, northbound.Route.Direction),
			InitDepartureBoardConverter.GetRouteDirectionKey(southbound.Route.Name, southbound.Route.Direction));
		Assert.NotEqual(
			InitDepartureBoardConverter.GetRouteContextKey("1", "weekday", northbound.Route.Direction),
			InitDepartureBoardConverter.GetRouteContextKey("1", "weekday", southbound.Route.Direction));
		Assert.NotEqual(
			InitDepartureBoardConverter.GetDuplicateTimeKey(northbound),
			InitDepartureBoardConverter.GetDuplicateTimeKey(southbound));
	}

	[Fact]
	public async Task RouteRepositoryFailuresPropagateInsteadOfDroppingJourneys()
	{
		using var stream = File.OpenRead(GetFixturePath("CONWYCRL_ShelterBoard_CONWYCRL_1.xml"));
		var schedule = InitDepartureBoardConverter.Deserialize(stream);
		var dbStop = new DbChildStop("test-stop", "Test stop", "Champaign", 0, 0, "test-parent", DateTime.UtcNow, "America/Chicago", false, true);
		var stopRepository = CreateProxy<IStopRepository<DbStop, IReadOnlyCollection<DbStop>>>(
			method => method.Name == "GetByIdentityAsync"
				? Task.FromResult<DbStop>(dbStop)
				: throw new InvalidOperationException($"Unexpected repository call: {method.Name}"));
		var parentStopRepository = CreateProxy<IParentStopRepository<IReadOnlyCollection<DbParentStop>>>(
			method => method.Name == "GetByIdentityOrDefaultAsync"
				? Task.FromResult<DbParentStop?>(null)
				: throw new InvalidOperationException($"Unexpected repository call: {method.Name}"));
		var routeRepository = CreateProxy<IRouteRepository<IReadOnlyCollection<DbRoute>>>(
			_ => throw new InvalidOperationException("Database unavailable."));

		var converter = new InitDepartureBoardConverter(
			CreateProxy<IShelterBoardRepository<IReadOnlyCollection<ShelterBoard>>>(_ => throw new InvalidOperationException()),
			parentStopRepository,
			routeRepository,
			CreateProxy<IDirectionRepository<IReadOnlyCollection<Direction>>>(_ => throw new InvalidOperationException()),
			CreateProxy<IPublicRouteRepository<IReadOnlyCollection<PublicRoute>>>(_ => throw new InvalidOperationException()),
			CreateProxy<IDaytypeRepository<IReadOnlyCollection<Daytype>>>(_ => throw new InvalidOperationException()),
			stopRepository,
			NullLogger<InitDepartureBoardConverter>.Instance);

		var exception = await Assert.ThrowsAsync<InvalidOperationException>(
			() => converter.ConvertScheduleAsync(schedule, CancellationToken.None));

		Assert.Equal("Database unavailable.", exception.Message);
	}

	[Fact]
	public async Task MergingUiOnlyAndUntaggedJourneysKeepsDepartureNonUiOnly()
	{
		var uiJourney = CreateServiceJourney("8.15A");
		uiJourney.ServiceJourneyId = "2155__I1_UIMF";
		var untaggedJourney = CreateServiceJourney("8.15A");
		untaggedJourney.ServiceJourneyId = string.Empty;
		var schedule = new InitDepartureBoard
		{
			DepartureBoard = new InitDepartureBoardInfo
			{
				Validity = "21.12.2025",
				Stop = new InitDepartureBoardStop
				{
					SmsCode = "1234",
					StopId = "test-stop",
					TimePointId = "test-stop",
					Name = "Test stop"
				},
				TypeOfDays =
				[
					new InitDepartureBoardTypeOfDay
					{
						ServiceJourneys = [uiJourney, untaggedJourney],
						TypeOfDaysText = "MF"
					}
				]
			}
		};
		var stop = new DbChildStop("test-stop", "Test stop", "Champaign", 0, 0, "test-parent", DateTime.UtcNow, "America/Chicago", false, true);
		var dbRoute = new DbRoute(
			"route-id",
			"agency-id",
			"1",
			"Route",
			"",
			"#000000",
			"#FFFFFF",
			DateTime.UtcNow,
			Mtd.Stopwatch.Core.Entities.Transit.RouteType.Bus,
			null,
			true)
		{
			PublicRouteId = "public-route-id"
		};
		var direction = new Direction("Northbound", "NB", "Southbound", "SB")
		{
			Id = "direction-id",
			ZeroName = "Northbound",
			ZeroShortName = "NB",
			OneName = "Southbound",
			OneShortName = "SB",
			Show = true
		};
		var routeGroup = new PublicRouteGroup(1, "Route", "#000000", "#FFFFFF", "direction-id")
		{
			Id = "route-group-id",
			SortNumber = 1,
			RouteName = "Route",
			HexColor = "#000000",
			HexTextColor = "#FFFFFF",
			DirectionId = "direction-id",
			Direction = direction
		};
		var daytype = new Daytype("Weekday", "Morning", 1)
		{
			Id = "daytype-id",
			Daypart = "Weekday",
			Timepart = "Morning",
			SortOrder = 1,
			DaysOfWeekString = "MTWTF"
		};
		var publicRoute = new PublicRoute("1", "daytype-id", "route-group-id")
		{
			Id = "public-route-id",
			RouteNumber = "1",
			DaytypeId = "daytype-id",
			PublicRouteGroupId = "route-group-id",
			FirstTrip = DateTime.UtcNow,
			LastTrip = DateTime.UtcNow,
			LastTripAfterMidnight = false,
			Active = true,
			Daytype = daytype,
			PublicRouteGroup = routeGroup
		};

		var converter = new InitDepartureBoardConverter(
			CreateProxy<IShelterBoardRepository<IReadOnlyCollection<ShelterBoard>>>(
				method => method.Name == "GetAllAsync"
					? Task.FromResult<IReadOnlyCollection<ShelterBoard>>([])
					: throw new InvalidOperationException($"Unexpected repository call: {method.Name}")),
			CreateProxy<IParentStopRepository<IReadOnlyCollection<DbParentStop>>>(
				method => method.Name == "GetByIdentityOrDefaultAsync"
					? Task.FromResult<DbParentStop?>(null)
					: throw new InvalidOperationException($"Unexpected repository call: {method.Name}")),
			CreateProxy<IRouteRepository<IReadOnlyCollection<DbRoute>>>(
				method => method.Name == "GetByIdentityOrDefaultAsync"
					? Task.FromResult<DbRoute?>(dbRoute)
					: throw new InvalidOperationException($"Unexpected repository call: {method.Name}")),
			CreateProxy<IDirectionRepository<IReadOnlyCollection<Direction>>>(
				method => method.Name == "GetByIdentityOrDefaultAsync"
					? Task.FromResult<Direction?>(direction)
					: throw new InvalidOperationException($"Unexpected repository call: {method.Name}")),
			CreateProxy<IPublicRouteRepository<IReadOnlyCollection<PublicRoute>>>(
				method => method.Name == "GetByIdentityWithRouteGroupAsync"
					? Task.FromResult(publicRoute)
					: throw new InvalidOperationException($"Unexpected repository call: {method.Name}")),
			CreateProxy<IDaytypeRepository<IReadOnlyCollection<Daytype>>>(
				method => method.Name == "GetByIdentityAsync"
					? Task.FromResult(daytype)
					: throw new InvalidOperationException($"Unexpected repository call: {method.Name}")),
			CreateProxy<IStopRepository<DbStop, IReadOnlyCollection<DbStop>>>(
				method => method.Name == "GetByIdentityAsync"
					? Task.FromResult<DbStop>(stop)
					: throw new InvalidOperationException($"Unexpected repository call: {method.Name}")),
			NullLogger<InitDepartureBoardConverter>.Instance);

		var result = await converter.ConvertScheduleAsync(schedule, CancellationToken.None);

		var route = Assert.Single(Assert.Single(Assert.Single(result.DayTypes).DayTimeParts).Routes);
		var mergedTime = Assert.IsType<WebScheduleGenerator.Core.Entities.DepartureBoard.Time>(Assert.Single(route.Times));
		Assert.False(mergedTime.UiOnly);
	}

	[Theory]
	[InlineData("5253__SV4_NOSCH_NOUI", false)]
	[InlineData("2155__I1_UIMF, 5309__I1_THURS", false)]
	[InlineData("2155__I1_UIMF", true)]
	[InlineData("2155__I1_UIMF, 2156__I1_UIP", true)]
	[InlineData("2155__I1_UIMF, 5309__I1_NONUI", false)]
	public void UiOnlyClassificationRequiresEveryJourneyToQualify(string serviceJourneyIds, bool expected)
	{
		Assert.Equal(expected, InitDepartureBoardConverter.IsUiOnlyServiceJourneyIdList(serviceJourneyIds));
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

	private static T CreateProxy<T>(Func<MethodInfo, object?> handler)
		where T : class
	{
		var proxy = DispatchProxy.Create<T, RepositoryProxy>();
		((RepositoryProxy)(object)proxy).Handler = handler;
		return proxy;
	}

	public class RepositoryProxy : DispatchProxy
	{
		public Func<MethodInfo, object?> Handler { get; set; } = null!;

		protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
			Handler(targetMethod ?? throw new InvalidOperationException("Repository method was unavailable."));
	}
}
