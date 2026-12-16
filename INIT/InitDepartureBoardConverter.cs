using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Serialization;
using Microsoft.Extensions.Logging;
using Mtd.Stopwatch.Core.Entities.Schedule;
using Mtd.Stopwatch.Core.Entities.Transit;
using Mtd.Stopwatch.Core.Repositories.Schedule;
using Mtd.Stopwatch.Core.Repositories.Transit;
using WebScheduleGenerator.Core;
using WebScheduleGenerator.Core.Entities.DepartureBoard;
using WebScheduleGenerator.Init.Serialization.ShelterBoardSchedule;

namespace WebScheduleGenerator.Init;

public partial class InitDepartureBoardConverter(IShelterBoardRepository<IReadOnlyCollection<ShelterBoard>> shelterBoardRepository, IParentStopRepository<IReadOnlyCollection<ParentStop>> parentStopRepository, IRouteRepository<IReadOnlyCollection<Mtd.Stopwatch.Core.Entities.Transit.Route>> routeRepository, IDirectionRepository<IReadOnlyCollection<Direction>> directionRepository, IPublicRouteRepository<IReadOnlyCollection<PublicRoute>> publicRouteRepository, IDaytypeRepository<IReadOnlyCollection<Mtd.Stopwatch.Core.Entities.Schedule.Daytype>> daytypeRepository, IStopRepository<Mtd.Stopwatch.Core.Entities.Transit.Stop, IReadOnlyCollection<Mtd.Stopwatch.Core.Entities.Transit.Stop>> stopRepository, ILogger<InitDepartureBoardConverter> logger) : IScheduleConverter<InitDepartureBoard, DepartureBoard>
{
	private readonly IRouteRepository<IReadOnlyCollection<Mtd.Stopwatch.Core.Entities.Transit.Route>> _routeRepository = routeRepository ?? throw new ArgumentNullException(nameof(routeRepository));
	private readonly IPublicRouteRepository<IReadOnlyCollection<PublicRoute>> _publicRouteRepository = publicRouteRepository ?? throw new ArgumentNullException(nameof(publicRouteRepository));
	private readonly IDaytypeRepository<IReadOnlyCollection<Mtd.Stopwatch.Core.Entities.Schedule.Daytype>> _dayTypeRepository = daytypeRepository ?? throw new ArgumentNullException(nameof(daytypeRepository));
	private readonly IStopRepository<Mtd.Stopwatch.Core.Entities.Transit.Stop, IReadOnlyCollection<Mtd.Stopwatch.Core.Entities.Transit.Stop>> _stopRepository = stopRepository ?? throw new ArgumentNullException(nameof(stopRepository));
	private readonly IDirectionRepository<IReadOnlyCollection<Mtd.Stopwatch.Core.Entities.Schedule.Direction>> _directionRepository = directionRepository ?? throw new ArgumentNullException(nameof(directionRepository));
	private readonly IParentStopRepository<IReadOnlyCollection<ParentStop>> _parentStopRepository = parentStopRepository ?? throw new ArgumentNullException(nameof(parentStopRepository));
	private readonly IShelterBoardRepository<IReadOnlyCollection<ShelterBoard>> _shelterBoardRepository = shelterBoardRepository ?? throw new ArgumentNullException(nameof(shelterBoardRepository));

	private readonly ILogger<InitDepartureBoardConverter> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

	private static readonly XmlSerializer Serializer = new(typeof(InitDepartureBoard));

	private static readonly Regex ParenthesesRegex = new(@"\(([^)]*)\)");

	public Task<DepartureBoard> ConvertScheduleAsync(Stream schedule, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		var timetable = Deserialize(schedule);
		return ConvertScheduleAsync(timetable, cancellationToken);
	}

	public async Task<DepartureBoard> ConvertScheduleAsync(InitDepartureBoard schedule, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		ValidateSchedule(schedule);
		return await DepartureBoardToTimetablesAsync(schedule.DepartureBoard, cancellationToken);
	}

	private static void ValidateSchedule(InitDepartureBoard schedule)
	{
		if (schedule is null ||
			schedule.DepartureBoard is null ||
			schedule.DepartureBoard.Stop is null ||
			string.IsNullOrWhiteSpace(schedule.DepartureBoard.Stop.StopId) ||
			string.IsNullOrWhiteSpace(schedule.DepartureBoard.Validity) ||
			schedule.DepartureBoard.TypeOfDays is null)
		{
			throw new InvalidDataException("The INIT shelter-board XML is missing required departure-board data.");
		}

		if (schedule.DepartureBoard.TypeOfDays.Any(typeOfDay =>
			typeOfDay is null ||
			typeOfDay.ServiceJourneys is null ||
			typeOfDay.ServiceJourneys.Any(serviceJourney =>
				serviceJourney is null ||
				serviceJourney.Route is null ||
				string.IsNullOrWhiteSpace(serviceJourney.Route.Name))))
		{
			throw new InvalidDataException("The INIT shelter-board XML contains incomplete service-journey data.");
		}
	}

	private async Task<DepartureBoard> DepartureBoardToTimetablesAsync(InitDepartureBoardInfo departureBoard, CancellationToken cancellationToken)
	{

		var dbParentStopId = departureBoard.Stop.StopId.Contains(":") ? departureBoard.Stop.StopId.Substring(0, departureBoard.Stop.StopId.IndexOf(":")) : departureBoard.Stop.StopId;

		var dbStop = await _stopRepository.GetByIdentityAsync(departureBoard.Stop.StopId, cancellationToken);
		var dbParentStop = await _parentStopRepository.GetByIdentityOrDefaultAsync(dbParentStopId, cancellationToken);

		var stop = StopToEntityStop(departureBoard.Stop, dbStop, dbParentStop);
		var dayTypeGroups = new Dictionary<string, Dictionary<string, DayTimePartGroup>>(StringComparer.OrdinalIgnoreCase);
		var dayTypesById = new Dictionary<string, Mtd.Stopwatch.Core.Entities.Schedule.Daytype>(StringComparer.OrdinalIgnoreCase);
		var mergedFootnotes = new Dictionary<string, Footnote>(StringComparer.OrdinalIgnoreCase);


		foreach (var typeOfDay in departureBoard.TypeOfDays)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var routeContexts = new Dictionary<string, RouteContext>(StringComparer.OrdinalIgnoreCase);
			var routeDirectionToPublicRouteId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

			// populate route context dict

			foreach (var routeName in typeOfDay.ServiceJourneys
				.Select(sj => (Name: sj.Route.Name, Direction: sj.Route.Direction?.Trim() ?? string.Empty))
				.DistinctBy(route => GetRouteDirectionKey(route.Name, route.Direction), StringComparer.OrdinalIgnoreCase))
			{
				cancellationToken.ThrowIfCancellationRequested();
				// bye bye school trips
				if (routeName.Name.Contains("ALT", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}

				var dbRoute = await _routeRepository.GetByIdentityOrDefaultAsync(routeName.Name, cancellationToken);
				if (dbRoute is null)
				{
					_logger.LogWarning("Skipping service journeys for unknown route: {routeName}", routeName.Name);
					continue;
				}

				var publicRouteId = dbRoute.PublicRouteId
					?? throw new InvalidOperationException($"Route '{routeName.Name}' has no public route ID.");
				var dbPublicRoute = await _publicRouteRepository.GetByIdentityWithRouteGroupAsync(publicRouteId, cancellationToken);

				var dbPublicRouteGroupDirection = await _directionRepository.GetByIdentityOrDefaultAsync(dbPublicRoute.PublicRouteGroup.DirectionId, cancellationToken)
					?? throw new InvalidOperationException($"Public route '{publicRouteId}' has no direction.");
				dbPublicRoute.PublicRouteGroup.Direction = dbPublicRouteGroupDirection;

				var dayTypeId = dbPublicRoute.DaytypeId;
				var dayTypeKey = dayTypeId?.ToString();
				Mtd.Stopwatch.Core.Entities.Schedule.Daytype? dbDayType = null;
				if (dayTypeId is not null && !string.IsNullOrWhiteSpace(dayTypeKey) && !dayTypesById.ContainsKey(dayTypeKey))
				{
					dbDayType = await _dayTypeRepository.GetByIdentityAsync(dayTypeId, cancellationToken);
					dayTypesById[dayTypeKey] = dbDayType;
				}
				else if (!string.IsNullOrWhiteSpace(dayTypeKey))
				{
					_ = dayTypesById.TryGetValue(dayTypeKey, out dbDayType);
				}

				var publicRouteKey = GetRouteContextKey(dbRoute.PublicRouteId, dayTypeId?.ToString(), routeName.Direction);
				var isHopper = routeName.Name.Contains("HOPPER", StringComparison.OrdinalIgnoreCase);
				routeDirectionToPublicRouteId[GetRouteDirectionKey(routeName.Name, routeName.Direction)] = publicRouteKey;

				if (routeContexts.TryGetValue(publicRouteKey, out var existingContext))
				{
					if (!isHopper)
					{
						existingContext.PublicRoute = dbPublicRoute;
						existingContext.DayType = dbDayType;
					}
				}
				else
				{
					routeContexts[publicRouteKey] = new RouteContext
					{
						PublicRoute = dbPublicRoute,
						DayType = dbDayType
					};
				}
			}

			// populate route contexts with journeys
			foreach (var serviceJourney in typeOfDay.ServiceJourneys)
			{
				var routeName = serviceJourney.Route.Name;

				if (routeName.Contains("ALT", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}

				var routeDirectionKey = GetRouteDirectionKey(routeName, serviceJourney.Route.Direction);
				if (!routeDirectionToPublicRouteId.TryGetValue(routeDirectionKey, out var publicRouteKey))
				{
					_logger.LogWarning("Skipping service journey with unknown route: {routeName} ({direction})", routeName, serviceJourney.Route.Direction);
					continue;
				}

				if (!routeContexts.TryGetValue(publicRouteKey, out var routeContext))
				{
					_logger.LogWarning("Skipping service journey with unknown public route ID: {publicRouteId} (route: {routeName})", publicRouteKey, routeName);
					continue;
				}

				routeContext.Journeys.Add(serviceJourney);
			}



			foreach (var routeContext in routeContexts.Values)
			{
				if (routeContext.Journeys.Count == 0)
				{
					continue;
				}

				var route = routeContext.Journeys
					.Select(journey => journey.Route)
					.FirstOrDefault(journeyRoute => !journeyRoute.Name.Contains("HOPPER", StringComparison.OrdinalIgnoreCase))
					?? routeContext.Journeys[0].Route;
				var publicRoute = routeContext.PublicRoute;
				var dbDayType = routeContext.DayType;
				if (dbDayType == null)
				{
					_logger.LogWarning("Skipping route with unknown day type: {routeName}", route.Name);
					continue;
				}

				var deduplicatedTimes = new List<AggregatedTime>();
				var duplicateTimeIndexByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

				foreach (var serviceJourney in routeContext.Journeys.OrderBy(GetSortableServiceJourneyValue))
				{
					cancellationToken.ThrowIfCancellationRequested();
					var time = ServiceJourneyToTime(typeOfDay, serviceJourney, serviceJourney.Route.Name.Contains("HOPPER", StringComparison.OrdinalIgnoreCase));
					var duplicateTimeKey = GetDuplicateTimeKey(serviceJourney);

					if (duplicateTimeIndexByKey.TryGetValue(duplicateTimeKey, out var existingIndex))
					{
						var existing = deduplicatedTimes[existingIndex];
						existing.Time.Footnotes = MergeFootnotes(existing.Time.Footnotes, time.Footnotes);
						existing.ServiceJourneyIds = MergeServiceJourneyIds(existing.ServiceJourneyIds, serviceJourney.ServiceJourneyId);
						existing.Time.UiOnly = IsUiOnlyServiceJourneyIdList(existing.ServiceJourneyIds);
						continue;
					}

					duplicateTimeIndexByKey[duplicateTimeKey] = deduplicatedTimes.Count;
					deduplicatedTimes.Add(new AggregatedTime
					{
						Time = time,
						ServiceJourneyIds = NormalizeServiceJourneyIds(serviceJourney.ServiceJourneyId)
					});
				}

				var times = deduplicatedTimes.Select(entry => entry.Time).ToArray();

				var compressedTimes = CompressTimes(times);

				var directionNumber = GetDirectionNumber(route.Direction);

				var publicRouteDirection = publicRoute.PublicRouteGroup.Direction;
				var directionLong = directionNumber switch
				{
					0 => publicRouteDirection?.ZeroName,
					1 => publicRouteDirection?.OneName,
					_ => null
				};
				var directionShort = directionNumber switch
				{
					0 => publicRouteDirection?.ZeroShortName,
					1 => publicRouteDirection?.OneShortName,
					_ => null
				};
				var routeEntry = new WebScheduleGenerator.Core.Entities.DepartureBoard.Route
				{
					Name = publicRoute.PublicRouteGroup.RouteName,
					Number = publicRoute.RouteNumber,
					DirectionLong = directionLong,
					DirectionShort = directionShort,
					HexColor = publicRoute.PublicRouteGroup.HexColor,
					HexTextColor = publicRoute.PublicRouteGroup.HexTextColor,
					Times = compressedTimes
				};

				var dayTypeName = dbDayType.Daypart?.ToString() ?? string.Empty;
				var dayTimePartName = (dbDayType.Timepart?.ToString() ?? string.Empty)
					.Replace("Night", "Evening", StringComparison.OrdinalIgnoreCase);
				if (string.IsNullOrWhiteSpace(dayTypeName) || string.IsNullOrWhiteSpace(dayTimePartName))
				{
					_logger.LogWarning("Skipping route with incomplete day type information: {routeName}", route.Name);
					continue;
				}

				if (!dayTypeGroups.TryGetValue(dayTypeName, out var dayTimeParts))
				{
					dayTimeParts = new Dictionary<string, DayTimePartGroup>(StringComparer.OrdinalIgnoreCase);
					dayTypeGroups[dayTypeName] = dayTimeParts;
				}

				if (!dayTimeParts.TryGetValue(dayTimePartName, out var routes))
				{
					routes = new DayTimePartGroup
					{
						Id = dbDayType.Id.ToString(),
						SortOrder = dbDayType.SortOrder,
						Routes = []
					};
					dayTimeParts[dayTimePartName] = routes;
				}

				routes.Routes.Add((routeEntry, publicRoute.PublicRouteGroup.SortNumber));
			}




			MergeFootnotes(mergedFootnotes, typeOfDay.Footnotes);
		}

		var dayTypes = dayTypeGroups
			.Select(dayTypeGroup => new DayType
			{
				DayTypeName = dayTypeGroup.Key,
				DayTimeParts = dayTypeGroup.Value
					.OrderBy(dayTimePartGroup => dayTimePartGroup.Value.SortOrder ?? int.MaxValue)
					.ThenBy(dayTimePartGroup => dayTimePartGroup.Key, StringComparer.OrdinalIgnoreCase)
					.Select(dayTimePartGroup => new DayTimePart
					{
						Id = dayTimePartGroup.Value.Id,
						DayTimePartName = dayTimePartGroup.Key,
						Routes = dayTimePartGroup.Value.Routes
							.OrderBy(route => route.SortNumber ?? int.MaxValue)
							.Select(route => route.Route)
							.ToArray()
					}).ToArray()
			})
			.ToArray();

		var shelterBoards = await _shelterBoardRepository.GetAllAsync(cancellationToken);

		shelterBoards = shelterBoards
			.Where(sb => sb.StopId == stop.Id)
			.Select(sb =>
			{
				sb.Stop = null;
				return sb;
			})
			.ToArray();



		return new DepartureBoard
		{
			Stop = stop,
			DayTypes = dayTypes,
			Footnotes = mergedFootnotes.Values.ToArray(),
			Validity = departureBoard.Validity,
			ShelterBoards = shelterBoards
		};
	}

	private static Core.Entities.DepartureBoard.Stop StopToEntityStop(InitDepartureBoardStop stop, Mtd.Stopwatch.Core.Entities.Transit.Stop dbStop, ParentStop? dbParentStop)
	{
		var stopName = dbStop.Name ?? stop.Name;
		var smsCode = dbStop.SmsCode ?? stop.SmsCode;

		return new Core.Entities.DepartureBoard.Stop
		{
			Id = stop.StopId,
			Name = RemoveParentheses(stopName),
			Parentheses = GetParentheses(stopName),
			SmsCode = smsCode,
			Latitude = dbStop.Latitude,
			Longitude = dbStop.Longitude,
			isIStop = dbParentStop?.IsIStop
		};
	}

	private static Time ServiceJourneyToTime(InitDepartureBoardTypeOfDay typeOfDay, InitDepartureBoardServiceJourney serviceJourney, bool isHopper)
	{
		var time = TimeToEntityTime(typeOfDay, serviceJourney);
		time.IsHopper = isHopper;
		time.UiOnly = IsUiOnlyServiceJourney(serviceJourney);
		return time;
	}

	internal static Time TimeToEntityTime(InitDepartureBoardTypeOfDay typeOfDay, InitDepartureBoardServiceJourney serviceJourney)
	{
		var timeText = serviceJourney.Time?.Text;
		if (string.IsNullOrWhiteSpace(timeText))
		{
			return new Time();
		}

		var footnotes = (serviceJourney.Footnotes?.Letters ?? Enumerable.Empty<string>())
			.Select(symbol => SymbolToEntityFootnote(typeOfDay.Footnotes, symbol))
			.Where(fn => fn != null)
			.ToArray() as Footnote[];

		var isDashed = timeText
			.ToCharArray()
			.All(c => c == '-');

		if (isDashed)
		{
			return new Time
			{
				Text = timeText,
				Footnotes = footnotes,
				IsAm = false,
				IsPm = false,
				IsDashed = true,
				Hours = 0,
				Minutes = 0,
			};
		}

		var trimmedTimeText = timeText.Trim().Trim('A', 'a', 'P', 'p', '-');
		var timeParts = trimmedTimeText.Split(".");
		if (timeParts.Length != 2 ||
			!int.TryParse(timeParts[0], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var hours30) ||
			!int.TryParse(timeParts[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var minutes) ||
			hours30 < 0 ||
			minutes is < 0 or > 59)
		{
			throw new InvalidDataException($"Invalid INIT time value '{timeText}'.");
		}

		var hours24 = hours30 % 24;
		var normalizedTimeText = timeText.Trim();
		var hasAmSuffix = normalizedTimeText.EndsWith("A", StringComparison.OrdinalIgnoreCase);
		var hasPmSuffix = normalizedTimeText.EndsWith("P", StringComparison.OrdinalIgnoreCase);
		var isAm = hasAmSuffix || (!hasPmSuffix && hours24 < 12);
		var isPm = !isAm;

		var hours12 = hours24 switch
		{
			0 => 12,
			> 12 => hours24 - 12,
			_ => hours24
		};

		var formattedText = $"{hours12}:{minutes:D2}";

		return new Time
		{
			Text = formattedText,
			Footnotes = footnotes,
			IsAm = isAm,
			IsPm = isPm,
			IsDashed = false,
			Hours = hours12,
			Minutes = minutes,
		};
	}

	private static int GetSortableTimeValue(Time time)
	{
		if (time.IsDashed)
		{
			return int.MaxValue;
		}

		var hours24 = time.Hours switch
		{
			12 when time.IsAm => 0,
			12 when time.IsPm => 12,
			_ when time.IsPm => time.Hours + 12,
			_ => time.Hours
		};

		return hours24 * 60 + time.Minutes;
	}

	internal static int GetSortableServiceJourneyValue(InitDepartureBoardServiceJourney serviceJourney)
	{
		var timeText = serviceJourney.Time?.Text;
		if (string.IsNullOrWhiteSpace(timeText))
		{
			return int.MaxValue;
		}

		var isDashed = timeText
			.ToCharArray()
			.All(c => c == '-');

		if (isDashed)
		{
			return int.MaxValue;
		}

		var normalizedTimeText = timeText.Trim();
		var hasAmSuffix = normalizedTimeText.EndsWith("A", StringComparison.OrdinalIgnoreCase);
		var hasPmSuffix = normalizedTimeText.EndsWith("P", StringComparison.OrdinalIgnoreCase);
		var trimmedTimeText = hasAmSuffix || hasPmSuffix
			? normalizedTimeText[..^1].TrimEnd()
			: normalizedTimeText;
		var timeParts = trimmedTimeText.Split('.');

		if (timeParts.Length != 2 ||
			!int.TryParse(timeParts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours) ||
			!int.TryParse(timeParts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes) ||
			hours < 0 ||
			minutes is < 0 or > 59)
		{
			return int.MaxValue;
		}

		var sortableHours = hours >= 13
			? hours
			: hasPmSuffix
				? hours == 12 ? 12 : hours + 12
				: hasAmSuffix && hours == 12
					? 0
					: hours;

		return (sortableHours * 60) + minutes;
	}

	internal static string GetRouteDirectionKey(string? routeName, string? direction) =>
		$"{routeName?.Trim()}|{direction?.Trim()}";

	internal static string GetRouteContextKey(string? publicRouteId, string? dayTypeId, string? direction) =>
		$"{publicRouteId}|{dayTypeId}|{direction?.Trim()}";

	internal static string GetDuplicateTimeKey(InitDepartureBoardServiceJourney serviceJourney)
	{
		var routeName = serviceJourney.Route.Name?.Trim() ?? string.Empty;
		var direction = serviceJourney.Route.Direction?.Trim() ?? string.Empty;
		var timeText = serviceJourney.Time?.Text?.Trim() ?? string.Empty;
		return $"{routeName}|{direction}|{timeText}";
	}

	private static Footnote[] MergeFootnotes(Footnote[]? existingFootnotes, Footnote[]? incomingFootnotes)
	{
		if ((existingFootnotes == null || existingFootnotes.Length == 0) && (incomingFootnotes == null || incomingFootnotes.Length == 0))
		{
			return [];
		}

		if (existingFootnotes == null || existingFootnotes.Length == 0)
		{
			return incomingFootnotes ?? [];
		}

		if (incomingFootnotes == null || incomingFootnotes.Length == 0)
		{
			return existingFootnotes;
		}

		return existingFootnotes
			.Concat(incomingFootnotes)
			.Where(fn => !string.IsNullOrWhiteSpace(fn.Symbol))
			.GroupBy(fn => fn.Symbol, StringComparer.OrdinalIgnoreCase)
			.Select(group => group.First())
			.ToArray();
	}

	private static bool IsUiOnlyServiceJourney(InitDepartureBoardServiceJourney serviceJourney) =>
		   IsUiOnlyServiceJourneyIdList(serviceJourney.ServiceJourneyId);

	internal static bool IsUiOnlyServiceJourneyIdList(string? serviceJourneyIds)
	{
		if (string.IsNullOrWhiteSpace(serviceJourneyIds))
		{
			return false;
		}

		var journeyIds = serviceJourneyIds
			.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

		return journeyIds.Length > 0 && journeyIds.All(journeyId =>
			journeyId.Contains("UI", StringComparison.OrdinalIgnoreCase) &&
			!journeyId.Contains("NONUI", StringComparison.OrdinalIgnoreCase) &&
			!journeyId.Contains("NOUI", StringComparison.OrdinalIgnoreCase));
	}

	private static string NormalizeServiceJourneyIds(string? serviceJourneyIds)
	{
		if (string.IsNullOrWhiteSpace(serviceJourneyIds))
		{
			return string.Empty;
		}

		return string.Join(", ", serviceJourneyIds
			.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
			.Distinct(StringComparer.OrdinalIgnoreCase));
	}

	private static string MergeServiceJourneyIds(string? existingServiceJourneyIds, string? incomingServiceJourneyIds)
	{
		var merged = new List<string>();

		void AddIds(string? ids)
		{
			if (string.IsNullOrWhiteSpace(ids))
			{
				return;
			}

			foreach (var id in ids.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
			{
				if (!merged.Contains(id, StringComparer.OrdinalIgnoreCase))
				{
					merged.Add(id);
				}
			}
		}

		AddIds(existingServiceJourneyIds);
		AddIds(incomingServiceJourneyIds);

		return string.Join(", ", merged);
	}

	internal static TimeEntry[] CompressTimes(IReadOnlyList<Time> times)
	{
		if (times.Count < 3)
		{
			return times.Cast<TimeEntry>().ToArray();
		}

		var compressed = new List<TimeEntry>();
		var index = 0;

		while (index < times.Count)
		{
			var patternMatch = FindRepeatingPattern(times, index);

			if (patternMatch != null && patternMatch.Count >= 3)
			{
				var sequence = times.Skip(index).Take(patternMatch.Count * patternMatch.Pattern.Length).ToArray();
				var intervalMinutes = CalculateInterval(patternMatch.Pattern);

				compressed.Add(new RepeatingTime
				{
					Begin = sequence[0],
					End = sequence[^1],
					UiOnly = sequence.All(time => time.UiOnly),
					IntervalMinutes = intervalMinutes,
					Minutes = patternMatch.Pattern
				});

				index += sequence.Length;
			}
			else
			{
				compressed.Add(times[index]);
				index++;
			}
		}

		return compressed.ToArray();
	}

	private static PatternMatch? FindRepeatingPattern(IReadOnlyList<Time> times, int startIndex)
	{
		if (startIndex >= times.Count || !IsCompressibleTime(times[startIndex]))
		{
			return null;
		}

		var candidates = new List<RepeatingMinute[]>();

		for (var patternLength = 1; patternLength <= 20 && startIndex + patternLength * 3 <= times.Count; patternLength++)
		{
			var firstPattern = ExtractMinutePattern(times, startIndex, patternLength);
			if (firstPattern == null)
			{
				continue;
			}

			var repetitions = CountPatternRepetitions(times, startIndex, firstPattern);

			if (repetitions >= 3)
			{
				candidates.Add(firstPattern);
			}
		}

		if (candidates.Count == 0)
		{
			return null;
		}

		var longestPattern = candidates.OrderByDescending(p => p.Length).First();
		var count = CountPatternRepetitions(times, startIndex, longestPattern);

		return new PatternMatch
		{
			Pattern = longestPattern,
			Count = count
		};
	}

	private static RepeatingMinute[]? ExtractMinutePattern(IReadOnlyList<Time> times, int startIndex, int length)
	{
		if (startIndex + length > times.Count)
		{
			return null;
		}

		var pattern = new List<RepeatingMinute>();
		var currentHour = times[startIndex];

		for (var i = 0; i < length; i++)
		{
			var time = times[startIndex + i];

			if (!IsCompressibleTime(time) || !IsSameHour(currentHour, time))
			{
				return null;
			}

			pattern.Add(new RepeatingMinute
			{
				Minute = time.Minutes,
				IsHopper = time.IsHopper,
				UiOnly = time.UiOnly,
				Footnotes = time.Footnotes ?? []
			});
		}

		return pattern.ToArray();
	}

	private static int CountPatternRepetitions(IReadOnlyList<Time> times, int startIndex, RepeatingMinute[] pattern)
	{
		var count = 0;
		var index = startIndex;
		Time? previousGroupStart = null;

		while (index + pattern.Length <= times.Count)
		{
			var groupStart = times[index];
			if (!IsCompressibleTime(groupStart) ||
				(previousGroupStart != null && !AreExactlyOneHourApart(previousGroupStart, groupStart)))
			{
				break;
			}

			var matches = true;

			for (var i = 0; i < pattern.Length; i++)
			{
				var time = times[index + i];

				if (!IsCompressibleTime(time) ||
					!IsSameHour(groupStart, time) ||
					time.Minutes != pattern[i].Minute ||
					time.IsHopper != pattern[i].IsHopper ||
				  time.UiOnly != pattern[i].UiOnly ||
					!FootnotesEqual(time.Footnotes, pattern[i].Footnotes))
				{
					matches = false;
					break;
				}
			}

			if (!matches)
			{
				break;
			}

			count++;
			previousGroupStart = groupStart;
			index += pattern.Length;
		}

		return count;
	}

	private static int? CalculateInterval(RepeatingMinute[] pattern)
	{
		if (pattern.Length < 2)
		{
			return null;
		}

		var firstInterval = pattern[1].Minute - pattern[0].Minute;
		for (var i = 2; i < pattern.Length; i++)
		{
			if (pattern[i].Minute - pattern[i - 1].Minute != firstInterval)
			{
				return null;
			}
		}

		return (60 - pattern[^1].Minute + pattern[0].Minute) == firstInterval ? firstInterval : null;
	}

	private sealed class PatternMatch
	{
		public required RepeatingMinute[] Pattern { get; init; }
		public required int Count { get; init; }
	}

	private static bool IsCompressibleTime(Time time) =>
		!string.IsNullOrWhiteSpace(time.Text)
		&& !time.IsDashed;

	private static bool IsSameHour(Time left, Time right) =>
		left.Hours == right.Hours &&
		left.IsAm == right.IsAm &&
		left.IsPm == right.IsPm;

	private static bool AreExactlyOneHourApart(Time previous, Time next)
	{
		var elapsedMinutes = GetSortableTimeValue(next) - GetSortableTimeValue(previous);
		if (elapsedMinutes <= 0)
		{
			elapsedMinutes += 24 * 60;
		}

		return elapsedMinutes == 60;
	}

	private static bool FootnotesEqual(Footnote[]? left, Footnote[]? right)
	{
		var leftSymbols = GetFootnoteSymbols(left);
		var rightSymbols = GetFootnoteSymbols(right);
		return leftSymbols.SequenceEqual(rightSymbols, StringComparer.OrdinalIgnoreCase);
	}

	private static string[] GetFootnoteSymbols(Footnote[]? footnotes) =>
		footnotes == null
			? []
			: footnotes
				.Select(footnote => footnote.Symbol)
				.Where(symbol => !string.IsNullOrWhiteSpace(symbol))
				.OrderBy(symbol => symbol, StringComparer.OrdinalIgnoreCase)
				.ToArray();

	private static Footnote? SymbolToEntityFootnote(InitDepartureBoardFootnote[]? footnotes, string symbol)
	{
		var footnote = footnotes?.FirstOrDefault(s => s.Symbol == symbol);
		if (footnote == null)
		{
			return null;
		}

		var converted = ConvertSymbol(symbol);
		var anchor = GetAnchorFromSymbol(converted);
		return new Footnote
		{
			Anchor = GetAnchorFromSymbol(anchor),
			Symbol = ConvertSymbol(converted),
			Text = (footnote.Text ?? string.Empty).Replace("&amp;", "&", StringComparison.Ordinal)
		};
	}

	private static string GetAnchorFromSymbol(string symbol) => symbol switch
	{
		"🞛" => "eor",
		_ => symbol,
	};

	private static string ConvertSymbol(string symbol) => symbol switch
	{
		"#" => "🞛",
		_ => symbol,
	};

	private static string GetParentheses(string name) => !name.Contains('(') ? "" : ParenthesesRegex.Match(name).Groups[1].Value;

	private static string RemoveParentheses(string name) =>
		string.IsNullOrWhiteSpace(name)
			? name
			: ParenthesesRegex.Replace(name, string.Empty).Trim();

	private static int GetDirectionNumber(string? direction) => direction switch
	{
		"EAST" or "NORTH" or "CHAMPAIGN" or "C" or "CLOCKWISE" or "A" => 0,
		"WEST" or "SOUTH" or "URBANA" or "U" or "COUNTER-CLOCKWISE" or "COUNTERCLOCKWISE" or "B" => 1,
		_ => -1,
	};

	private sealed class RouteContext
	{
		public required PublicRoute PublicRoute { get; set; }
		public Mtd.Stopwatch.Core.Entities.Schedule.Daytype? DayType { get; set; }
		public List<InitDepartureBoardServiceJourney> Journeys { get; } = [];
	}

	private sealed class DayTimePartGroup
	{
		public required string Id { get; set; }
		public int? SortOrder { get; set; }
		public required List<(WebScheduleGenerator.Core.Entities.DepartureBoard.Route Route, int? SortNumber)> Routes { get; init; }
	}

	private sealed class AggregatedTime
	{
		public required Time Time { get; set; }
		public required string ServiceJourneyIds { get; set; }
	}

	private static void MergeFootnotes(IDictionary<string, Footnote> footnotes, InitDepartureBoardFootnote[]? sourceFootnotes)
	{
		if (sourceFootnotes == null)
		{
			return;
		}

		foreach (var symbol in sourceFootnotes.Select(fn => fn.Symbol))
		{
			var converted = SymbolToEntityFootnote(sourceFootnotes, symbol);
			if (converted != null)
			{
				footnotes.TryAdd(converted.Symbol, converted);
			}
		}
	}

	internal static InitDepartureBoard Deserialize(Stream stream)
	{
		using var reader = XmlReader.Create(stream, new XmlReaderSettings
		{
			DtdProcessing = DtdProcessing.Prohibit,
			XmlResolver = null,
			MaxCharactersInDocument = 50L * 1024 * 1024
		});

		try
		{
			return Serializer.Deserialize(reader) is InitDepartureBoard timetable
				? timetable
				: throw new InvalidDataException("The INIT shelter-board XML did not contain a timetable.");
		}
		catch (InvalidOperationException ex)
		{
			throw new InvalidDataException("The INIT shelter-board XML is malformed.", ex);
		}
		catch (XmlException ex)
		{
			throw new InvalidDataException("The INIT shelter-board XML is malformed.", ex);
		}
	}

}
