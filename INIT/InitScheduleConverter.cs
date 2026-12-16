using System.Text.RegularExpressions;
using WebScheduleGenerator.Core;
using WebScheduleGenerator.Core.Entities.Schedule;
using WebScheduleGenerator.Init.Serialization.WebSchedule;

namespace WebScheduleGenerator.Init;

public partial class InitScheduleConverter() : IScheduleConverter<InitTimetable, ProcessingResult>
{
	[GeneratedRegex(@"\(([^)]*)\)")]
	private static partial Regex ParenthesesRegex();

	public Task<ProcessingResult> ConvertScheduleAsync(InitTimetable schedule, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		ValidateSchedule(schedule);
		var timetables = new List<Timetable>();
		foreach (var direction in schedule.Route.Directions)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var converted = DirectionToTimetable(schedule, direction, cancellationToken);
			timetables.Add(converted);
		}

		return Task.FromResult(new ProcessingResult(timetables));
	}

	private static void ValidateSchedule(InitTimetable schedule)
	{
		if (schedule is null ||
			schedule.Route is null ||
			schedule.Route.RouteInfo is null ||
			schedule.Route.Directions is null)
		{
			throw new InvalidDataException("The INIT timetable is missing required route or direction data.");
		}

		foreach (var direction in schedule.Route.Directions)
		{
			if (direction is null ||
				direction.Daytype is null ||
				direction.Daytype.Stops is null ||
				direction.Daytype.ServiceJournies is null)
			{
				throw new InvalidDataException("The INIT timetable contains incomplete direction data.");
			}

			if (direction.Daytype.ServiceJournies.Any(serviceJourney => serviceJourney is null || serviceJourney.Times is null))
			{
				throw new InvalidDataException("The INIT timetable contains a service journey without times.");
			}
		}
	}

	public Task<ProcessingResult> ConvertScheduleAsync(Stream schedule, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		var timetable = InitXmlParser.Deserialize(schedule);
		return ConvertScheduleAsync(timetable, cancellationToken);
	}

	private Timetable DirectionToTimetable(InitTimetable timetable, InitDirection direction, CancellationToken cancellationToken)
	{
		var stops = DirectionToStops(direction, cancellationToken);

		return new Timetable()
		{
			Route = RouteInfoToRoute(timetable.Route),
			Direction = direction.ShortDirection,
			Stops = stops,
			Rows = DirectionToRows(direction, cancellationToken),
			Footnotes = DirectionToFootnotes(direction)
		};
	}

	private Stop[] DirectionToStops(InitDirection direction, CancellationToken cancellationToken)
	{
		var stops = new List<Stop>();
		foreach (var stop in direction.Daytype.Stops)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var converted = StopToEntityStop(stop);

			stops.Add(converted);
		}
		return [.. stops];
	}

	private Stop StopToEntityStop(InitStop stop) => new()
	{
		Id = stop.Id,
		Name = ParenthesesRegex().Replace(stop.Name, string.Empty).Trim(),
		Parentheses = GetParentheses(stop.Name),
		SmsCode = stop.SmsCode,
		TimePointLetter = stop.TimePointLetter
	};

	private static Route RouteInfoToRoute(InitRoute route) => new()
	{
		HexColor = route.RouteInfo.HexColor,
		HexTextColor = route.RouteInfo.HexTextColor,
		Name = route.RouteInfo.Name
	};

	private static Row[] DirectionToRows(InitDirection direction, CancellationToken cancellationToken)
	{
		var columns = new List<Row>();

		foreach (var sj in direction.Daytype.ServiceJournies)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var times = new List<Time>();
			foreach (var sjt in sj.Times)
			{
				cancellationToken.ThrowIfCancellationRequested();
				var time = TimeToEntityTime(direction.Daytype.AllFootnotes, sjt);
				times.Add(time);
			}

			if (times.Any(t => !string.IsNullOrWhiteSpace(t.Text) || t.Footnotes?.Length > 0 || t.IsDashed))
			{
				columns.Add(Row.Create(times));
			}
			else
			{
				columns.Add(Row.CreateEmpty());
			}
		}

		return [.. columns];
	}

	private static Footnote[] DirectionToFootnotes(InitDirection direction)
	{
		var fns = direction?.Daytype?.AllFootnotes;

		return fns
			?.Footnotes
			?.Select(fn => fn.Symbol)
			.Select(s => SymbolToEntityFootnote(fns, s))
			.Where(s => s != null)
			.ToArray() as Footnote[] ?? [];
	}

	private static Time TimeToEntityTime(InitAllFootnotes footnotes, InitTime time)
	{
		if (string.IsNullOrEmpty(time?.Text))
		{
			return new Time();
		}

		var footNotes = (time.Footnotes ?? Enumerable.Empty<string>())
			.Select(symbol => SymbolToEntityFootnote(footnotes, symbol))
			.Where(fn => fn != null)
			.ToArray() as Footnote[];

		return new Time
		{
			Text = time.Text.Trim('A', 'a', 'P', 'p', '-'),
			Footnotes = footNotes,
			IsAm = time.Text.EndsWith("A", StringComparison.OrdinalIgnoreCase),
			IsPm = time.Text.EndsWith("P", StringComparison.OrdinalIgnoreCase),
			IsHopper = time.IsHopper,
			IsDashed = time
				.Text
				.ToCharArray()
				.All(c => c == '-')
		};
	}

	private static Footnote? SymbolToEntityFootnote(InitAllFootnotes footnotes, string symbol)
	{
		var fn = footnotes?.Footnotes?.FirstOrDefault(s => s.Symbol == symbol);
		if (fn != null)
		{
			var converted = ConvertSymbol(symbol);
			var anchor = GetAnchorFromSymbol(converted);
			return new Footnote
			{
				Anchor = GetAnchorFromSymbol(anchor),
				Symbol = ConvertSymbol(converted),
				Text = fn.Content
			};
		}
		return null;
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

	private static string GetParentheses(string name) => ParenthesesRegex().Match(name).Groups[1].Value;
}
