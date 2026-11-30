using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AndroidTouchRemote;

internal static class Bindings
{
	private sealed record Document(int Version, Binding[] Entries);

	public const int Maximum = 128;

	public const int CoordinateScale = 10000;

	public const int ActionCount = 10;

	private static readonly JsonSerializerOptions WriteOptions = new JsonSerializerOptions
	{
		WriteIndented = true
	};

	public static string ActionLabel(byte action)
	{
		return action switch
		{
			1 => "좌표 지정 필요 (이전 탭)",
			2 => "왼쪽 스와이프",
			3 => "오른쪽 스와이프",
			4 => "위 스와이프",
			5 => "아래 스와이프",
			6 => "직접 지정한 좌표 터치",
			7 => "위쪽 포인트 터치",
			8 => "아래쪽 포인트 터치",
			9 => "왼쪽 포인트 터치",
			10 => "오른쪽 포인트 터치",
			_ => "잘못된 동작",
		};
	}

	public static Binding[] Defaults()
	{
		return Hotkeys.Defaults().Select((Hotkey h, int i) => new Binding(h, (byte)(i + 1))).ToArray();
	}

	public static string? Validate(Binding[]? values)
	{
		if (values == null || values.Length > 128)
		{
			return $"단축키는 최대 {128}개까지 저장할 수 있습니다.";
		}
		HashSet<Hotkey> hashSet = new HashSet<Hotkey>();
		for (int i = 0; i < values.Length; i++)
		{
			Binding binding = values[i];
			string text = $"{i + 1}번째 단축키";
			byte action = binding.Action;
			if (action < 1 || action > 10)
			{
				return text + ": 사용할 수 없는 동작입니다.";
			}
			int x = binding.X;
			bool flag = ((x < 0 || x > 10000) ? true : false);
			if (!flag)
			{
				int y = binding.Y;
				flag = ((y < 0 || y > 10000) ? true : false);
			}
			if (flag)
			{
				return text + ": 좌표를 0~100% 사이에서 지정하세요.";
			}
			string text2 = Hotkeys.ValidateShortcut(binding.Shortcut);
			if (text2 != null)
			{
				return text + ": " + text2;
			}
			if (!hashSet.Add(binding.Shortcut))
			{
				return text + ": " + binding.Shortcut.Label + " 키가 다른 항목과 중복됩니다.";
			}
		}
		return null;
	}

	public static ushort ToWireAxis(int basisPoints)
	{
		if (basisPoints < 0 || basisPoints > 10000)
		{
			throw new ArgumentOutOfRangeException("basisPoints");
		}
		return (ushort)((basisPoints * 4095 + 5000) / 10000);
	}

	public static Binding[] Read(string path)
	{
		Document document = JsonSerializer.Deserialize<Document>(File.ReadAllText(path));
		if ((object)document != null && document.Version == 1)
		{
			Binding[] entries = document.Entries;
			if (entries != null && Validate(entries) == null)
			{
				return entries;
			}
		}
		throw new InvalidDataException("Invalid shortcut list.");
	}

	public static Binding[] Migrate(string legacyPath)
	{
		Binding[] array = Hotkeys.Read(legacyPath).Select((Hotkey h, int i) => new Binding(h, (byte)(i + 1))).ToArray();
		if (Validate(array) != null)
		{
			throw new InvalidDataException("Invalid previous shortcuts.");
		}
		return array;
	}

	public static void Write(string path, Binding[] values)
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
			File.WriteAllText(text2, JsonSerializer.Serialize(new Document(1, values), WriteOptions));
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
}
