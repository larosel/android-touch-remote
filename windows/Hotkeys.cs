using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AndroidTouchRemote;

internal static class Hotkeys
{
	public sealed record KeyOption(uint Code, string Name)
	{
		public override string ToString()
		{
			return Name;
		}
	}

	public const uint Alt = 1u;

	public const uint Control = 2u;

	public const uint Shift = 4u;

	public const uint ModNoRepeat = 16384u;

	public const int Count = 5;

	public static readonly string[] Actions;

	public static readonly KeyOption[] Keys;

	public static string KeyLabel(uint key)
	{
		return Keys.FirstOrDefault((KeyOption x) => x.Code == key)?.Name ?? "?";
	}

	public static Hotkey[] Defaults()
	{
		return new Hotkey[5]
		{
			new Hotkey(3u, 84u),
			new Hotkey(3u, 37u),
			new Hotkey(3u, 39u),
			new Hotkey(3u, 38u),
			new Hotkey(3u, 40u)
		};
	}

	public static string? Validate(Hotkey[]? values)
	{
		if (values == null || values.Length != 5)
		{
			return "다섯 동작의 단축키가 필요합니다.";
		}
		HashSet<Hotkey> hashSet = new HashSet<Hotkey>();
		for (int i = 0; i < values.Length; i++)
		{
			Hotkey hotkey = values[i];
			string text = ValidateShortcut(hotkey);
			if (text != null)
			{
				return Actions[i] + ": " + text;
			}
			if (!hashSet.Add(hotkey))
			{
				return Actions[i] + ": " + hotkey.Label + " 키가 다른 동작과 중복됩니다.";
			}
		}
		return null;
	}

	public static string? ValidateShortcut(Hotkey h)
	{
		if ((h.Modifiers & 0xFFFFFFF8u) != 0)
		{
			return "지원하지 않는 조합키입니다. Ctrl, Alt, Shift만 선택할 수 있습니다.";
		}
		if (!Keys.Any((KeyOption x) => x.Code == h.Key))
		{
			return "사용할 수 없는 키입니다.";
		}
		if (IsReserved(h))
		{
			return h.Label + " 키는 Windows에서 예약되었거나 시스템 동작에 사용합니다.";
		}
		return null;
	}

	private static bool IsReserved(Hotkey h)
	{
		switch (h.Key)
		{
		case 9u:
			switch (h.Modifiers)
			{
			case 1u:
			case 3u:
			case 5u:
			case 7u:
				return true;
			}
			break;
		case 27u:
		{
			uint modifiers2 = h.Modifiers;
			if (modifiers2 - 1 <= 1 || modifiers2 - 5 <= 1)
			{
				return true;
			}
			break;
		}
		case 115u:
			if (h.Modifiers == 1)
			{
				return true;
			}
			break;
		case 46u:
		{
			uint modifiers = h.Modifiers;
			if (modifiers == 3 || modifiers == 7)
			{
				return true;
			}
			break;
		}
		}
		return false;
	}

	public static Hotkey[] Read(string path)
	{
		Hotkey[] array = JsonSerializer.Deserialize<Hotkey[]>(File.ReadAllText(path));
		if (array == null || Validate(array) != null)
		{
			throw new InvalidDataException("Invalid shortcut settings.");
		}
		return array;
	}

	public static void Write(string path, Hotkey[] values)
	{
		string text = Validate(values);
		if (text != null)
		{
			throw new InvalidDataException(text);
		}
		Directory.CreateDirectory(Path.GetDirectoryName(path));
		string text2 = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
		try
		{
			File.WriteAllText(text2, JsonSerializer.Serialize(values, new JsonSerializerOptions
			{
				WriteIndented = true
			}));
			File.Move(text2, path, overwrite: true);
		}
		finally
		{
			if (File.Exists(text2))
			{
				File.Delete(text2);
			}
		}
	}

	static Hotkeys()
	{
		Actions = new string[5] { "터치", "왼쪽 스와이프", "오른쪽 스와이프", "위 스와이프", "아래 스와이프" };
		List<KeyOption> list = new List<KeyOption>();
		list.AddRange(from x in Enumerable.Range(65, 26)
			select new KeyOption((uint)x, ((char)x).ToString()));
		list.AddRange(from x in Enumerable.Range(48, 10)
			select new KeyOption((uint)x, ((char)x).ToString()));
		list.AddRange(from x in Enumerable.Range(112, 24)
			where x != 123
			select new KeyOption((uint)x, $"F{x - 111}"));
		list.Add(new KeyOption(37u, "←"));
		list.Add(new KeyOption(39u, "→"));
		list.Add(new KeyOption(38u, "↑"));
		list.Add(new KeyOption(40u, "↓"));
		list.Add(new KeyOption(8u, "Backspace"));
		list.Add(new KeyOption(9u, "Tab"));
		list.Add(new KeyOption(13u, "Enter"));
		list.Add(new KeyOption(27u, "Esc"));
		list.Add(new KeyOption(32u, "Space"));
		list.Add(new KeyOption(33u, "Page Up"));
		list.Add(new KeyOption(34u, "Page Down"));
		list.Add(new KeyOption(35u, "End"));
		list.Add(new KeyOption(36u, "Home"));
		list.Add(new KeyOption(45u, "Insert"));
		list.Add(new KeyOption(46u, "Delete"));
		Keys = list.ToArray();
	}
}
