namespace WebScheduleGenerator.Core.Entities.DepartureBoard
{
	public class Stop
	{
		public required string Id { get; set; }
		public required string Name { get; set; }
		public string? Parentheses { get; set; }
		public required string SmsCode { get; set; }
		public double? Latitude { get; set; }
		public double? Longitude { get; set; }
		public bool? isIStop { get; set; }
	}
}
