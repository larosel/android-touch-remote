using System;
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace AndroidTouchRemote;

internal sealed class RfcommConnection : IDisposable
{
    private const AddressFamily Bluetooth = (AddressFamily)32;
    private const ProtocolType Rfcomm = (ProtocolType)3;
    private const SocketOptionLevel RfcommLevel = (SocketOptionLevel)3;
    private const SocketOptionName RequireAuthentication = (SocketOptionName)unchecked((int)0x80000001);
    private const SocketOptionName RequireEncryption = (SocketOptionName)2;
    private static readonly Guid Service = new Guid("4fa7173a-a392-45c5-b485-6bc58acb0503");
    private static readonly byte[] LegacyChallengeRequest = { 0 };
    private static readonly byte[] SessionChallengeRequest = { 1 };

    private readonly Socket socket;
    private readonly NetworkStream stream;
    private byte[]? nextNonce;

    public bool UsesSessionNonce { get; private set; }
    public long LastReplyAt { get; private set; }
    public byte[] SessionNonce => nextNonce ?? throw new IOException("Missing RFCOMM session nonce.");

    private RfcommConnection(Socket socket)
    {
        this.socket = socket;
        stream = new NetworkStream(socket, ownsSocket: true);
    }

    public static async Task<RfcommConnection> OpenAsync(ulong address, CancellationToken token)
    {
        Socket socket = new Socket(Bluetooth, SocketType.Stream, Rfcomm);
        try
        {
            socket.SetSocketOption(RfcommLevel, RequireAuthentication, 1);
            socket.SetSocketOption(RfcommLevel, RequireEncryption, 1);
            using var cancellation = token.Register(socket.Dispose);
            // Use Winsock connect for AF_BTH. ConnectEx support is provider-dependent.
            await Task.Run(() => socket.Connect(new BluetoothEndpoint(address)), token);
            token.ThrowIfCancellationRequested();
            return new RfcommConnection(socket);
        }
        catch
        {
            socket.Dispose();
            token.ThrowIfCancellationRequested();
            throw;
        }
    }

    public bool IsClosed()
    {
        try
        {
            return socket.Poll(0, SelectMode.SelectRead) && socket.Available == 0;
        }
        catch (SocketException)
        {
            return true;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    public async Task StartSessionAsync(CancellationToken token)
    {
        nextNonce = await ReadChallengeAsync(SessionChallengeRequest, token);
        UsesSessionNonce = true;
    }

    public Task<byte[]> ReadLegacyChallengeAsync(CancellationToken token)
        => ReadChallengeAsync(LegacyChallengeRequest, token);

    private async Task<byte[]> ReadChallengeAsync(byte[] request, CancellationToken token)
    {
        await stream.WriteAsync(request, token);
        byte[] nonce = new byte[TouchProtocol.NonceLength];
        await stream.ReadExactlyAsync(nonce, token);
        LastReplyAt = Environment.TickCount64;
        return nonce;
    }

    public async Task<byte> SendAsync(byte[] frame, CancellationToken token)
    {
        nextNonce = null;
        await stream.WriteAsync(frame, token);
        byte[] reply = new byte[UsesSessionNonce ? 1 + TouchProtocol.NonceLength : 1];
        await stream.ReadExactlyAsync(reply, token);
        if (UsesSessionNonce) nextNonce = reply[1..];
        LastReplyAt = Environment.TickCount64;
        return reply[0];
    }

    public static bool PeerClosedDuringHandshake(IOException error)
        => error is EndOfStreamException || error.InnerException is SocketException
        {
            SocketErrorCode: SocketError.ConnectionReset or SocketError.ConnectionAborted or SocketError.Shutdown
        };

    public void Dispose() => stream.Dispose();

    private sealed class BluetoothEndpoint(ulong address) : EndPoint
    {
        public override AddressFamily AddressFamily => Bluetooth;

        public override SocketAddress Serialize()
        {
            // Packed SOCKADDR_BTH: address family, Bluetooth address, service GUID, channel.
            var result = new SocketAddress(Bluetooth, 30);
            Span<byte> payload = stackalloc byte[28];
            payload.Clear();
            BinaryPrimitives.WriteUInt64LittleEndian(payload, address);
            Service.TryWriteBytes(payload[8..24]);
            for (int i = 0; i < payload.Length; i++)
                result[i + 2] = payload[i];
            return result;
        }

        public override EndPoint Create(SocketAddress socketAddress)
        {
            if (socketAddress.Family != Bluetooth || socketAddress.Size < 30)
                throw new ArgumentException("Invalid Bluetooth endpoint.", nameof(socketAddress));
            Span<byte> bytes = stackalloc byte[8];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = socketAddress[i + 2];
            return new BluetoothEndpoint(BinaryPrimitives.ReadUInt64LittleEndian(bytes));
        }
    }
}
