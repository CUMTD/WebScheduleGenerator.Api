namespace WebScheduleGenerator.Core.Entities.DepartureBoard
{
	public class Time : TimeEntry
	{
		private string? _text;

		public string? Text
		{
			get => _text;
			set => _text = string.IsNullOrEmpty(value) ? null : value;
		}

		public Footnote[]? Footnotes { get; set; }
		public bool IsHopper { get; set; }
		public bool IsDashed { get; set; }
		public bool IsAm { get; set; }
		public bool IsPm { get; set; }
		public bool UiOnly { get; set; }

		public int Hours { get; set; }
		public int Minutes { get; set; }

	}
}
