using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GalaxyTouch;

internal static class ReleaseCheck
{
	internal sealed record Update(int Code, string Version);

	public const string Site = "https://galaxy-bluetooth-touch.sungwook-ji433821.chatgpt.site/";

	public const string Manifest = "https://galaxy-bluetooth-touch.sungwook-ji433821.chatgpt.site/app-version.json";

	public const int MaxBytes = 4096;

	private static readonly HttpClient Client = new HttpClient(new HttpClientHandler
	{
		AllowAutoRedirect = false,
		UseCookies = false,
		UseDefaultCredentials = false,
		AutomaticDecompression = DecompressionMethods.None
	})
	{
		Timeout = Timeout.InfiniteTimeSpan
	};

	public static async Task<Update> FetchAsync(CancellationToken cancellationToken)
	{
		using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeout.CancelAfter(TimeSpan.FromSeconds(6.0));
		using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, Manifest);
		request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
		request.Headers.CacheControl = new CacheControlHeaderValue
		{
			NoCache = true
		};
		using HttpResponseMessage response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
		response.EnsureSuccessStatusCode();
		long? contentLength = response.Content.Headers.ContentLength;
		if (contentLength.HasValue)
		{
			long valueOrDefault = contentLength.GetValueOrDefault();
			if (valueOrDefault < 2 || valueOrDefault > 4096)
			{
				throw new InvalidDataException("Invalid release manifest size.");
			}
		}
		Update result;
		await using (Stream stream = await response.Content.ReadAsStreamAsync(timeout.Token))
		{
			result = Parse(await ReadBoundedAsync(stream, timeout.Token));
		}
		return result;
	}

	public static async Task<byte[]> ReadBoundedAsync(Stream stream, CancellationToken cancellationToken)
	{
		byte[] buffer = new byte[4097];
		int offset;
		int num;
		for (offset = 0; offset < buffer.Length; offset += num)
		{
			num = await stream.ReadAsync(buffer.AsMemory(offset), cancellationToken);
			if (num == 0)
			{
				break;
			}
		}
		if ((offset < 2 || offset > 4096) ? true : false)
		{
			throw new InvalidDataException("Invalid release manifest size.");
		}
		return buffer[..offset];
	}

	public static Update Parse(byte[] bytes)
	{
		int num = bytes.Length;
		if (num < 2 || num > 4096)
		{
			throw new InvalidDataException("Invalid release manifest size.");
		}
		using JsonDocument jsonDocument = JsonDocument.Parse(bytes, new JsonDocumentOptions
		{
			MaxDepth = 8
		});
		JsonElement rootElement = jsonDocument.RootElement;
		JsonElement value = default(JsonElement);
		int value2 = 0;
		JsonElement value3;
		bool flag = rootElement.ValueKind != JsonValueKind.Object || !rootElement.TryGetProperty("windows", out value) || value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("version_code", out value3) || value3.ValueKind != JsonValueKind.Number || !value3.TryGetInt32(out value2);
		if (!flag)
		{
			flag = ((value2 < 1 || value2 > 1000000) ? true : false);
		}
		if (!flag && value.TryGetProperty("version", out var value4) && value4.ValueKind == JsonValueKind.String)
		{
			string text = value4.GetString();
			if (text != null)
			{
				num = text.Length;
				if (num >= 3 && num <= 20 && text.All(delegate(char c)
				{
					switch (c)
					{
					case '.':
					case '0':
					case '1':
					case '2':
					case '3':
					case '4':
					case '5':
					case '6':
					case '7':
					case '8':
					case '9':
						return true;
					default:
						return false;
					}
				}) && Version.TryParse(text, out Version _))
				{
					return new Update(value2, text);
				}
			}
		}
		throw new InvalidDataException("Invalid Windows release manifest.");
	}
}
