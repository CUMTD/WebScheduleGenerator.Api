using System.Text.Json.Serialization;

namespace WebScheduleGenerator.Core.Entities.DepartureBoard
{
	[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
	[JsonDerivedType(typeof(Time), "time")]
	[JsonDerivedType(typeof(RepeatingTime), "repeating")]
	public abstract class TimeEntry
	{
	}
}
