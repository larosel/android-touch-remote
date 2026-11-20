package kr.bttouch.receiver;

import android.bluetooth.BluetoothAdapter;
import android.bluetooth.BluetoothDevice;
import android.bluetooth.BluetoothServerSocket;
import android.bluetooth.BluetoothSocket;
import android.os.SystemClock;
import java.io.Closeable;
import java.io.DataInputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.util.UUID;
import java.util.concurrent.CompletableFuture;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.TimeoutException;

final class RfcommReceiver implements Closeable {
    private static final UUID SERVICE = UUID.fromString("4fa7173a-a392-45c5-b485-6bc58acb0503");
    private static final int LEGACY_CHALLENGE = 0;
    private static final int START_SESSION = 1;
    private final BluetoothServerSocket server;
    private final String trustedAddress;
    private final Listener listener;
    private BluetoothSocket client;
    private boolean closed;

    interface Listener {
        void authenticated(BluetoothSocket peer);
        void disconnected();
        void gesture(BluetoothSocket peer, byte[] frame, CompletableFuture<Integer> result);
        void failed();
    }

    RfcommReceiver(BluetoothAdapter adapter, String name, String trustedAddress, Listener listener) throws IOException {
        this.trustedAddress = trustedAddress;
        this.listener = listener;
        server = adapter.listenUsingRfcommWithServiceRecord(name, SERVICE);
    }

    void start() {
        new Thread(this::accept, "TouchRemote-RFCOMM").start();
    }

    private void accept() {
        try {
            while (!isClosed()) {
                BluetoothSocket peer = server.accept();
                boolean accepted = false;
                try {
                    BluetoothDevice device = peer.getRemoteDevice();
                    if (!trustedAddress.equalsIgnoreCase(device.getAddress())
                            || device.getBondState() != BluetoothDevice.BOND_BONDED) continue;
                    synchronized (this) {
                        if (closed) return;
                        client = peer;
                        accepted = true;
                    }
                    receive(peer);
                } catch (IOException ignored) {
                    // An interrupted client does not stop the listener.
                    if (accepted && !isClosed()) DiagnosticsLog.get().record(DiagnosticsLog.Event.RfcommIoFailed);
                } finally {
                    synchronized (this) {
                        if (client == peer) client = null;
                    }
                    closeQuietly(peer);
                    if (accepted) listener.disconnected();
                }
            }
        } catch (IOException | SecurityException error) {
            if (!isClosed()) listener.failed();
        } finally {
            close();
        }
    }

    private void receive(BluetoothSocket peer) throws IOException {
        DataInputStream input = new DataInputStream(peer.getInputStream());
        OutputStream output = peer.getOutputStream();
        byte[] nonce = null;
        long issuedAt = 0;
        boolean authenticated = false;
        boolean session = false;
        DiagnosticsLog log = DiagnosticsLog.get();
        for (int opcode; !isClosed() && (opcode = input.read()) != -1; ) {
            if ((opcode == LEGACY_CHALLENGE && !session) || (opcode == START_SESSION && !authenticated)) {
                session = opcode == START_SESSION;
                nonce = Protocol.random();
                issuedAt = SystemClock.elapsedRealtime();
                output.write(nonce);
                output.flush();
                log.record(session ? DiagnosticsLog.Event.RfcommSessionStarted
                        : DiagnosticsLog.Event.RfcommLegacyChallengeSent);
                if (!authenticated) {
                    authenticated = true;
                    listener.authenticated(peer);
                }
                continue;
            }
            if (opcode < 2 || opcode > Protocol.COORDINATE_TAP) return;
            int arguments = opcode == Protocol.COORDINATE_TAP ? 3 : 0;
            byte[] frame = new byte[1 + arguments + Protocol.SIZE];
            frame[0] = (byte) opcode;
            input.readFully(frame, 1, frame.length - 1);
            long receivedAt = SystemClock.elapsedRealtime();
            byte[] issued = nonce;
            nonce = null;
            // On the secure session, each nonce is valid once on this socket, including after idle.
            boolean verified = session ? Protocol.matchesNonce(issued, frame) : Protocol.verifies(issued, frame, receivedAt - issuedAt);
            if (!verified) {
                log.record(DiagnosticsLog.Event.RfcommNonceRejected);
                if (session) return;
            }
            int status = verified ? dispatch(peer, frame) : 128;
            if (session) {
                nonce = Protocol.random();
                byte[] reply = new byte[1 + Protocol.SIZE];
                reply[0] = (byte) status;
                System.arraycopy(nonce, 0, reply, 1, Protocol.SIZE);
                output.write(reply);
            } else {
                output.write(status);
            }
            output.flush();
            log.recordRfcommReply(status, SystemClock.elapsedRealtime() - receivedAt);
        }
    }

    private int dispatch(BluetoothSocket peer, byte[] frame) throws IOException {
        CompletableFuture<Integer> result = new CompletableFuture<>();
        listener.gesture(peer, frame, result);
        try {
            return result.get(3, TimeUnit.SECONDS);
        } catch (InterruptedException error) {
            Thread.currentThread().interrupt();
            throw new IOException(error);
        } catch (ExecutionException | TimeoutException error) {
            throw new IOException(error);
        } finally {
            result.cancel(false);
        }
    }

    synchronized boolean isCurrent(BluetoothSocket peer) {
        return !closed && client == peer;
    }

    private synchronized boolean isClosed() {
        return closed;
    }

    @Override
    public void close() {
        BluetoothSocket peer;
        synchronized (this) {
            if (closed) return;
            closed = true;
            peer = client;
        }
        closeQuietly(peer);
        closeQuietly(server);
    }

    private static void closeQuietly(Closeable resource) {
        if (resource == null) return;
        try {
            resource.close();
        } catch (IOException ignored) {
        }
    }
}
