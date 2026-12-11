using System;

internal readonly record struct ListingTime(ListingState State, DateTimeOffset? Begins = null)
{
	public string Label
	{
		get
		{
			switch (State)
			{
			case ListingState.ScheduledNow:
				return "Scheduled now";
			case ListingState.Upcoming:
			{
				DateTimeOffset? begins = Begins;
				if (begins.HasValue)
				{
					DateTimeOffset valueOrDefault = begins.GetValueOrDefault();
					return $"Upcoming {valueOrDefault:ddd HH:mm} UTC";
				}
				break;
			}
			}
			return "Not scheduled now";
		}
	}
}
