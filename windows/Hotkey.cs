using System.Text.Json.Serialization;

namespace AndroidTouchRemote;

internal readonly record struct Hotkey(uint Modifiers, uint Key)
{
	[JsonIgnore]
	public string Label => (((Modifiers & 2) != 0) ? "Ctrl+" : "") + (((Modifiers & 1) != 0) ? "Alt+" : "") + (((Modifiers & 4) != 0) ? "Shift+" : "") + Hotkeys.KeyLabel(Key);
}
