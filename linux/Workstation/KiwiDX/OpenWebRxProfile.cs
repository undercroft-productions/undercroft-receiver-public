namespace KiwiDX;

internal sealed record OpenWebRxProfile(string Id, string Name)
{
	public override string ToString()
	{
		return Name;
	}
}
