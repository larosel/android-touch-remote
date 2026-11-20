using System;
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace GalaxyTouch;

internal sealed class RfcommConnection : IDisposable
{
    private const AddressFamily Bluetooth = (AddressFamily)32;
    private const ProtocolType Rfcomm = (ProtocolType)3;
    private const SocketOptionLevel RfcommLevel = (SocketOptionLevel)3;
    private const SocketOptionName RequireAuthentication = (SocketOptionName)unchecked((int)0x80000001);
    private const SocketOptionName RequireEncryption = (SocketOptionName)2;
    private static readonly Guid Service = new Guid("4fa7173a-a392-45c5-b485-6bc58acb0503");
    private static readonly byte[] ChallengeRequest = { 0 };

    private readonly Socket socket;
    private readonly NetworkStream stream;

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

    public async Task<byte[]> ReadChallengeAsync(CancellationToken token)
    {
        await stream.WriteAsync(ChallengeRequest, token);
        byte[] nonce = new byte[TouchProtocol.NonceLength];
        await stream.ReadExactlyAsync(nonce, token);
        return nonce;
    }

    public async Task<byte> SendAsync(byte[] frame, CancellationToken token)
    {
        await stream.WriteAsync(frame, token);
        byte[] reply = new byte[1];
        await stream.ReadExactlyAsync(reply, token);
        return reply[0];
    }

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
