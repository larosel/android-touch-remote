using System;

namespace AndroidTouchRemote;

internal static class TouchProtocol
{
	public const int NonceLength = 16;

	public static byte[] Frame(byte[] nonce, byte opcode, ushort x = 0, ushort y = 0)
	{
		bool flag = nonce.Length != 16;
		if (!flag)
		{
			flag = ((opcode < 2 || opcode > 6) ? true : false);
		}
		if (flag)
		{
			throw new ArgumentException("Expected a 16-byte nonce plus a valid opcode.");
		}
		if (opcode == 6 && (x > 4095 || y > 4095))
		{
			throw new ArgumentOutOfRangeException("x", "Coordinates must fit two 12-bit axes.");
		}
		int num = ((opcode != 6) ? 1 : 4);
		byte[] array = new byte[num + 16];
		array[0] = opcode;
		if (opcode == 6)
		{
			int num2 = (x << 12) | y;
			array[1] = (byte)(num2 >> 16);
			array[2] = (byte)(num2 >> 8);
			array[3] = (byte)num2;
		}
		nonce.CopyTo(array, num);
		return array;
	}

	public static int ReconnectDelaySeconds(int failures)
	{
		if (failures > 0)
		{
			return failures switch
			{
				1 => 2,
				2 => 4,
				3 => 8,
				_ => 15,
			};
		}
		return 1;
	}
}
