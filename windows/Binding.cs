using System.Text.Json.Serialization;

namespace AndroidTouchRemote;

internal readonly record struct Binding(Hotkey Shortcut, byte Action, int X = 5000, int Y = 5000)
{
	[JsonIgnore]
	public string ActionLabel => Bindings.ActionLabel(Action);

	[JsonIgnore]
	public bool IsDispatchable
	{
		get
		{
			byte action = Action;
			if (action >= 2)
			{
				return action <= 10;
			}
			return false;
		}
	}

	[JsonIgnore]
	public byte WireAction
	{
		get
		{
			byte action = Action;
			if (action < 7 || action > 10)
			{
				return Action;
			}
			return 6;
		}
	}

	[JsonIgnore]
	public (int X, int Y) EffectivePosition => Action switch
	{
		7 => (X: 5000, Y: 1000),
		8 => (X: 5000, Y: 9000),
		9 => (X: 1000, Y: 5000),
		10 => (X: 9000, Y: 5000),
		_ => (X: X, Y: Y),
	};

	[JsonIgnore]
	public string PositionLabel
	{
		get
		{
			if (WireAction != 6)
			{
				return "";
			}
			return $"{(decimal)EffectivePosition.X / 100m:0.##}% · {(decimal)EffectivePosition.Y / 100m:0.##}%";
		}
	}
}
