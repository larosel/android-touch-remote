package kr.bttouch.receiver;

import android.accessibilityservice.AccessibilityService;
import android.accessibilityservice.GestureDescription;
import android.app.KeyguardManager;
import android.bluetooth.BluetoothAdapter;
import android.bluetooth.BluetoothDevice;
import android.bluetooth.BluetoothGatt;
import android.bluetooth.BluetoothProfile;
import android.bluetooth.BluetoothSocket;
import android.bluetooth.BluetoothGattCharacteristic;
import android.bluetooth.BluetoothGattServer;
import android.bluetooth.BluetoothGattServerCallback;
import android.bluetooth.BluetoothGattService;
import android.bluetooth.BluetoothManager;
import android.bluetooth.le.AdvertiseCallback;
import android.bluetooth.le.AdvertiseData;
import android.bluetooth.le.AdvertiseSettings;
import android.bluetooth.le.BluetoothLeAdvertiser;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.graphics.Path;
import android.graphics.Rect;
import android.hardware.display.DisplayManager;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.ParcelUuid;
import android.os.PowerManager;
import android.os.SystemClock;
import android.util.DisplayMetrics;
import android.view.Display;
import android.view.accessibility.AccessibilityEvent;
import android.view.accessibility.AccessibilityNodeInfo;
import android.view.accessibility.AccessibilityWindowInfo;
import android.widget.Toast;
import java.io.IOException;
import java.util.Locale;
import java.util.UUID;
import java.util.concurrent.CompletableFuture;
import java.util.function.IntConsumer;

public class TouchService extends AccessibilityService {
    private static final int APP_BUSY = 129;
    private static final int APP_REJECTED = 128;
    private static final int ATT_INSUFFICIENT_AUTHORIZATION = 8;
    private static final long PAIRING_MS = 120000;
    static TouchService instance;
    private BluetoothLeAdvertiser advertiser;
    private AdvertiseCallback advertising;
    private boolean armed;
    private Challenge challenge;
    private Toast connectionToast;
    private int generation;
    private int height;
    private long pairingUntil;
    private boolean receiverRegistered;
    private int rotation;
    private BluetoothGattServer server;
    private RfcommReceiver rfcommReceiver;
    private boolean rfcommMode;
    private boolean tapPending;
    private String target;
    private String trustedAddress;
    private String trustedLabel;
    private int width;
    private static final UUID SERVICE = UUID.fromString("1082b712-016b-4acf-95ef-816545ad2100");
    private static final UUID COMMAND = UUID.fromString("5f1a9f77-86b2-4914-8485-6f4c02be04d4");
    private PeerLinkStatus lastTrustedPeerLink = PeerLinkStatus.UNKNOWN;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final Runnable pairingTimeout = this::expirePairing;
    private final BroadcastReceiver bluetoothEvents = new BroadcastReceiver() {
        @Override
        public void onReceive(Context context, Intent intent) {
            String action = intent.getAction();
            if (!"android.bluetooth.device.action.BOND_STATE_CHANGED".equals(action) || !TouchService.this.armed || !TouchService.this.radioEnabled() || TouchService.this.adapterBonded(TouchService.this.trustedAddress)) {
                if ("android.bluetooth.adapter.action.STATE_CHANGED".equals(action)) {
                    TouchService.this.diagnosticRadioState(intent);
                    if (!TouchService.this.listeningRequested()) {
                        return;
                    }
                    if (TouchService.this.radioEnabled()) {
                        if (TouchService.this.server == null && TouchService.this.rfcommReceiver == null) {
                            if (!TouchService.this.armed || TouchService.this.adapterBonded(TouchService.this.trustedAddress)) {
                                TouchService.this.openTransport();
                                return;
                            } else {
                                TouchService.this.diagnostic(DiagnosticsLog.Event.TrustedBondMissingAfterRadioOn);
                                TouchService.this.stop("신뢰한 PC를 확인할 수 없어 수신을 중지했습니다.");
                                return;
                            }
                        }
                        return;
                    }
                    TouchService.this.closeTransport();
                    TouchService.this.state = "블루투스 연결을 기다리는 중입니다.";
                    return;
                }
                return;
            }
            TouchService.this.diagnostic(DiagnosticsLog.Event.TrustedBondLost);
            TouchService.this.stop("신뢰한 PC의 페어링이 해제되어 수신을 중지했습니다.");
        }
    };
    private long lastTap = -Protocol.MIN_GESTURE_SPACING_MS;
    private String state = "수신 중지 상태입니다.";
    private String lastRejection = "";

    enum PeerLinkStatus {
        CONNECTED,
        DISCONNECTED,
        UNKNOWN;

    }

    public void diagnostic(DiagnosticsLog.Event event) {
        try {
            DiagnosticsLog.get().record(event);
        } catch (RuntimeException e) {
        }
    }

    public void diagnosticStatus(DiagnosticsLog.StatusEvent statusEvent, int i) {
        try {
            DiagnosticsLog.get().recordStatus(statusEvent, i);
        } catch (RuntimeException e) {
        }
    }

    public void diagnosticRadioState(Intent intent) {
        try {
            switch (intent.getIntExtra("android.bluetooth.adapter.extra.STATE", Integer.MIN_VALUE)) {
                case 10:
                    diagnostic(DiagnosticsLog.Event.RadioOff);
                    break;
                case 11:
                    diagnostic(DiagnosticsLog.Event.RadioTurningOn);
                    break;
                case 12:
                    diagnostic(DiagnosticsLog.Event.RadioOn);
                    break;
                case 13:
                    diagnostic(DiagnosticsLog.Event.RadioTurningOff);
                    break;
                default:
                    diagnostic(DiagnosticsLog.Event.RadioUnknown);
                    break;
            }
        } catch (RuntimeException e) {
        }
    }

    private void expirePairing() {
        diagnostic(DiagnosticsLog.Event.PairingExpired);
        stop("페어링 대기 시간이 끝났습니다.");
    }

    private static final class Challenge {
        final long issued;
        final byte[] nonce;

        private Challenge() {
            this.nonce = Protocol.random();
            this.issued = SystemClock.elapsedRealtime();
        }

    }

    static boolean deniedPackage(String str) {
        if (str == null) {
            return true;
        }
        String lowerCase = str.toLowerCase(Locale.ROOT);
        if (lowerCase.equals("android") || lowerCase.equals("com.android.settings") || lowerCase.equals("com.android.systemui") || lowerCase.contains("permissioncontroller") || lowerCase.contains("packageinstaller") || lowerCase.contains("launcher") || lowerCase.contains("keyguard") || lowerCase.equals("com.sec.android.app.launcher")) {
            return true;
        }
        return false;
    }

    @Override
    protected void onServiceConnected() {
        diagnostic(DiagnosticsLog.Event.AccessibilityConnected);
        instance = this;
        if (!this.receiverRegistered) {
            IntentFilter intentFilter = new IntentFilter("android.bluetooth.adapter.action.STATE_CHANGED");
            intentFilter.addAction("android.bluetooth.device.action.BOND_STATE_CHANGED");
            if (Build.VERSION.SDK_INT >= 33) {
                registerReceiver(this.bluetoothEvents, intentFilter, 2);
            } else {
                registerReceiver(this.bluetoothEvents, intentFilter);
            }
            this.receiverRegistered = true;
        }
    }

    @Override
    public void onAccessibilityEvent(AccessibilityEvent accessibilityEvent) {
    }

    @Override
    public void onInterrupt() {
        diagnostic(DiagnosticsLog.Event.AccessibilityInterrupted);
        this.challenge = null;
    }

    @Override
    public boolean onUnbind(Intent intent) {
        diagnostic(DiagnosticsLog.Event.AccessibilityUnbound);
        stop("접근성 서비스가 꺼졌습니다.");
        if (instance == this) {
            instance = null;
        }
        return super.onUnbind(intent);
    }

    @Override
    public void onDestroy() {
        diagnostic(DiagnosticsLog.Event.AccessibilityDestroyed);
        stop("접근성 서비스가 종료되었습니다.");
        if (instance == this) {
            instance = null;
        }
        if (this.receiverRegistered) {
            unregisterReceiver(this.bluetoothEvents);
        }
        this.receiverRegistered = false;
        super.onDestroy();
    }

    private Display display() {
        DisplayManager displayManager = (DisplayManager) getSystemService(DisplayManager.class);
        if (displayManager == null) {
            return null;
        }
        return displayManager.getDisplay(0);
    }

    boolean start(String str, String str2, String str3, boolean rfcomm) {
        diagnostic(listeningRequested() ? DiagnosticsLog.Event.ManualRestartRequested : DiagnosticsLog.Event.ManualStartRequested);
        stop("다시 연결하는 중입니다.");
        if (deniedPackage(str) || getPackageName().equals(str) || !adapterBonded(str2)) {
            diagnostic(DiagnosticsLog.Event.StartRejectedSelection);
            this.state = "허용된 앱과 페어링된 PC를 선택해 주세요.";
            return false;
        }
        Display display = display();
        DisplayMetrics displayMetrics = new DisplayMetrics();
        if (display != null) {
            display.getRealMetrics(displayMetrics);
        }
        if (display == null || displayMetrics.widthPixels <= 0 || displayMetrics.heightPixels <= 0) {
            diagnostic(DiagnosticsLog.Event.StartRejectedDisplay);
            this.state = "현재 화면 크기를 확인할 수 없습니다.";
            return false;
        }
        this.target = str;
        this.rotation = display.getRotation();
        this.width = displayMetrics.widthPixels;
        this.height = displayMetrics.heightPixels;
        this.trustedAddress = str2;
        this.trustedLabel = str3;
        this.armed = true;
        this.rfcommMode = rfcomm;
        return openTransport();
    }

    boolean startPairing() {
        diagnostic(listeningRequested() ? DiagnosticsLog.Event.PairingRestartRequested : DiagnosticsLog.Event.PairingRequested);
        stop("페어링 대기를 시작하는 중입니다.");
        this.pairingUntil = SystemClock.elapsedRealtime() + PAIRING_MS;
        if (!openTransport()) {
            return false;
        }
        this.main.postDelayed(this.pairingTimeout, PAIRING_MS);
        return true;
    }

    public boolean openTransport() {
        if (!listeningRequested()) {
            return false;
        }
        BluetoothManager bluetoothManager = (BluetoothManager) getSystemService(BluetoothManager.class);
        BluetoothLeAdvertiser bluetoothLeAdvertiser = null;
        BluetoothAdapter adapter = bluetoothManager == null ? null : bluetoothManager.getAdapter();
        if (rfcommMode) return openRfcomm(adapter);
        if (adapter != null) {
            try {
                bluetoothLeAdvertiser = adapter.getBluetoothLeAdvertiser();
            } catch (IllegalStateException | SecurityException e) {
                diagnostic(DiagnosticsLog.Event.AdvertiserLookupFailed);
                stop("블루투스가 사용 중지되었거나 권한이 없습니다.");
                return false;
            }
        }
        this.advertiser = bluetoothLeAdvertiser;
        if (this.advertiser == null) {
            diagnostic(DiagnosticsLog.Event.AdvertiserUnavailable);
            stop("이 기기에서 BLE 수신을 시작할 수 없습니다.");
            return false;
        }
        this.state = this.armed ? "BLE 수신을 시작하는 중입니다." : "페어링 대기를 시작하는 중입니다.";
        try {
            this.server = bluetoothManager.openGattServer(this, callbacks(this.generation));
            if (this.server == null) {
                diagnostic(DiagnosticsLog.Event.GattServerUnavailable);
                stop("BLE GATT 서버를 열 수 없습니다.");
                return false;
            }
            BluetoothGattCharacteristic bluetoothGattCharacteristic = new BluetoothGattCharacteristic(COMMAND,
                    BluetoothGattCharacteristic.PROPERTY_READ | BluetoothGattCharacteristic.PROPERTY_WRITE,
                    BluetoothGattCharacteristic.PERMISSION_READ_ENCRYPTED_MITM | BluetoothGattCharacteristic.PERMISSION_WRITE_ENCRYPTED_MITM);
            BluetoothGattService bluetoothGattService = new BluetoothGattService(SERVICE, BluetoothGattService.SERVICE_TYPE_PRIMARY);
            bluetoothGattService.addCharacteristic(bluetoothGattCharacteristic);
            try {
                if (this.server.addService(bluetoothGattService)) {
                    return true;
                }
                diagnostic(DiagnosticsLog.Event.GattServiceSubmissionFailed);
                stop("BLE 서비스를 등록할 수 없습니다.");
                return false;
            } catch (RuntimeException e2) {
                diagnostic(DiagnosticsLog.Event.GattServiceSubmissionException);
                throw e2;
            }
        } catch (RuntimeException e3) {
            diagnostic(DiagnosticsLog.Event.GattServerOpenException);
            throw e3;
        }
    }

    PeerLinkStatus linkStatusForSelectedPeer(String str) {
        if (this.server == null && rfcommReceiver == null) {
            return PeerLinkStatus.DISCONNECTED;
        }
        if (!this.armed || this.trustedAddress == null || !this.trustedAddress.equals(str)) {
            return PeerLinkStatus.UNKNOWN;
        }
        return this.lastTrustedPeerLink;
    }

    static PeerLinkStatus linkStatusFromCallback(int i, int i2) {
        return i2 == 0 ? PeerLinkStatus.DISCONNECTED : (i2 == 2 && i == 0) ? PeerLinkStatus.CONNECTED : PeerLinkStatus.UNKNOWN;
    }

    String status() {
        if (this.armed) {
            return this.state + " 신뢰한 PC: " + this.trustedLabel + " · PC 지정 좌표 허용 중" + (this.lastRejection.isEmpty() ? "" : "\n" + this.lastRejection);
        }
        if (this.pairingUntil > SystemClock.elapsedRealtime()) {
            return this.state + " 제스처 금지 (" + (((this.pairingUntil - SystemClock.elapsedRealtime()) + 999) / 1000) + "초 남음)";
        }
        return this.state;
    }

    void stopManually() {
        diagnostic(DiagnosticsLog.Event.ManualStopRequested);
        stop("수신을 중지했습니다.");
    }

    void stop(String str) {
        this.main.removeCallbacks(this.pairingTimeout);
        this.pairingUntil = 0L;
        this.armed = false;
        this.rfcommMode = false;
        this.trustedLabel = null;
        this.trustedAddress = null;
        this.target = null;
        this.state = str;
        this.lastRejection = "";
        closeTransport();
    }

    public void closeTransport() {
        if (this.server != null || rfcommReceiver != null) {
            diagnostic(DiagnosticsLog.Event.ReceiverStopped);
        }
        this.generation++;
        this.lastTrustedPeerLink = PeerLinkStatus.UNKNOWN;
        clearConnectionToast();
        this.challenge = null;
        this.tapPending = false;
        if (rfcommReceiver != null) {
            rfcommReceiver.close();
            rfcommReceiver = null;
        }
        if (this.advertising != null && this.advertiser != null) {
            try {
                this.advertiser.stopAdvertising(this.advertising);
            } catch (IllegalStateException | SecurityException e) {
            }
        }
        this.advertising = null;
        this.advertiser = null;
        if (this.server != null) {
            try {
                this.server.close();
            } catch (IllegalStateException | SecurityException e2) {
            }
        }
        this.server = null;
    }

    public boolean listeningRequested() {
        return this.armed || this.pairingUntil > SystemClock.elapsedRealtime();
    }

    public boolean active(int i) {
        return i == this.generation && (this.server != null || rfcommReceiver != null) && listeningRequested();
    }

    private boolean openRfcomm(BluetoothAdapter adapter) {
        int run = generation;
        try {
            if (adapter == null || !adapter.isEnabled()) throw new IOException("Bluetooth is disabled");
            rfcommReceiver = new RfcommReceiver(adapter, getString(R.string.app_name), trustedAddress,
                    new RfcommReceiver.Listener() {
                        @Override
                        public void authenticated(BluetoothSocket peer) {
                            main.post(() -> {
                                if (!active(run) || !rfcommReceiver.isCurrent(peer)) return;
                                lastTrustedPeerLink = PeerLinkStatus.CONNECTED;
                                diagnostic(DiagnosticsLog.Event.PeerConnected);
                                showConnectionToast();
                            });
                        }

                        @Override
                        public void disconnected() {
                            main.post(() -> {
                                if (!active(run)) return;
                                lastTrustedPeerLink = PeerLinkStatus.DISCONNECTED;
                                diagnostic(DiagnosticsLog.Event.PeerDisconnected);
                                clearConnectionToast();
                            });
                        }

                        @Override
                        public void gesture(BluetoothSocket peer, byte[] frame, CompletableFuture<Integer> result) {
                            main.post(() -> {
                                if (result.isDone()) return;
                                if (!active(run) || !rfcommReceiver.isCurrent(peer)
                                        || !selected(peer.getRemoteDevice())) {
                                    result.complete(APP_REJECTED);
                                    return;
                                }
                                diagnostic(DiagnosticsLog.Event.RequestReceived);
                                dispatchVerifiedGesture(run, frame, result::complete);
                            });
                        }

                        @Override
                        public void failed() {
                            main.post(() -> {
                                if (active(run)) stop("RFCOMM 수신이 중단됐습니다. 수신 시작을 다시 누르세요.");
                            });
                        }
                    });
            lastTrustedPeerLink = PeerLinkStatus.DISCONNECTED;
            rfcommReceiver.start();
            state = "RFCOMM 수신 중입니다. 선택한 앱을 여세요.";
            diagnostic(DiagnosticsLog.Event.ReceiverStarted);
            return true;
        } catch (IOException | IllegalStateException | SecurityException error) {
            stop("RFCOMM 수신을 시작할 수 없습니다. 블루투스 상태와 권한을 확인하세요.");
            return false;
        }
    }

    public void advertise(final int i) {
        if (active(i)) {
            this.advertising = new AdvertiseCallback() {
                @Override
                public void onStartSuccess(AdvertiseSettings advertiseSettings) {
                    if (TouchService.this.active(i)) {
                        if (TouchService.this.armed) {
                            TouchService.this.diagnostic(DiagnosticsLog.Event.ReceiverStarted);
                        }
                        TouchService.this.state = TouchService.this.armed ? "수신 중입니다. 선택한 앱을 여세요." : "PC에서 페어링을 시작해 주세요.";
                    }
                }

                @Override
                public void onStartFailure(int i2) {
                    if (TouchService.this.active(i)) {
                        TouchService.this.diagnosticStatus(DiagnosticsLog.StatusEvent.AdvertisingStartFailed, i2);
                        TouchService.this.stop("BLE 광고 시작 실패: " + i2);
                    }
                }
            };
            try {
                this.advertiser.startAdvertising(new AdvertiseSettings.Builder().setConnectable(true).setAdvertiseMode(1).setTimeout(this.armed ? 0 : (int) Math.max(1L, this.pairingUntil - SystemClock.elapsedRealtime())).setTxPowerLevel(2).build(), new AdvertiseData.Builder().addServiceUuid(new ParcelUuid(SERVICE)).build(), this.advertising);
            } catch (IllegalStateException | SecurityException e) {
                diagnostic(DiagnosticsLog.Event.AdvertisingStartException);
                stop("BLE 광고 권한 또는 상태를 확인해 주세요.");
            }
        }
    }

    private BluetoothGattServerCallback callbacks(final int run) {
        return new BluetoothGattServerCallback() {
            @Override
            public void onServiceAdded(int status, BluetoothGattService service) {
                main.post(() -> {
                    if (!active(run)) return;
                    if (status == BluetoothGatt.GATT_SUCCESS && SERVICE.equals(service.getUuid())) {
                        advertise(run);
                        return;
                    }
                    if (status == BluetoothGatt.GATT_SUCCESS) {
                        diagnostic(DiagnosticsLog.Event.GattUnexpectedService);
                    } else {
                        diagnosticStatus(DiagnosticsLog.StatusEvent.GattServiceRegistrationFailed, status);
                    }
                    stop("BLE 서비스 등록에 실패했습니다.");
                });
            }

            @Override
            public void onConnectionStateChange(BluetoothDevice device, int status, int newState) {
                if (newState != BluetoothProfile.STATE_CONNECTED && newState != BluetoothProfile.STATE_DISCONNECTED) return;
                main.post(() -> {
                    if (!active(run) || !selected(device)) return;
                    challenge = null;
                    lastTrustedPeerLink = linkStatusFromCallback(status, newState);
                    if (newState == BluetoothProfile.STATE_DISCONNECTED) clearConnectionToast();
                    diagnostic(newState == BluetoothProfile.STATE_CONNECTED
                            ? DiagnosticsLog.Event.PeerConnected : DiagnosticsLog.Event.PeerDisconnected);
                });
            }

            @Override
            public void onCharacteristicReadRequest(BluetoothDevice device, int requestId, int offset,
                                                    BluetoothGattCharacteristic characteristic) {
                main.post(() -> {
                    if (!active(run)) return;
                    if (!armed || !selected(device)) {
                        diagnostic(DiagnosticsLog.Event.RejectedPeer);
                        response(device, requestId, ATT_INSUFFICIENT_AUTHORIZATION, null);
                        return;
                    }
                    diagnostic(DiagnosticsLog.Event.ChallengeRead);
                    if (!COMMAND.equals(characteristic.getUuid()) || offset != 0) {
                        diagnostic(DiagnosticsLog.Event.RejectedProtocol);
                        response(device, requestId, APP_REJECTED, null);
                        return;
                    }
                    challenge = new Challenge();
                    diagnostic(DiagnosticsLog.Event.ChallengeIssued);
                    if (response(device, requestId, BluetoothGatt.GATT_SUCCESS, challenge.nonce)) showConnectionToast();
                });
            }

            @Override
            public void onCharacteristicWriteRequest(BluetoothDevice device, int requestId,
                    BluetoothGattCharacteristic characteristic, boolean prepared, boolean responseNeeded,
                    int offset, byte[] value) {
                byte[] frame = value == null ? null : value.clone();
                main.post(() -> write(run, device, requestId, characteristic, prepared, responseNeeded, offset, frame));
            }

            @Override
            public void onExecuteWrite(BluetoothDevice device, int requestId, boolean execute) {
                main.post(() -> {
                    if (active(run)) response(device, requestId, APP_REJECTED, null);
                });
            }
        };
    }

    public boolean selected(BluetoothDevice bluetoothDevice) {
        if (bluetoothDevice != null) {
            try {
                if (this.trustedAddress != null && this.trustedAddress.equals(bluetoothDevice.getAddress())) {
                    if (bluetoothDevice.getBondState() == 12) {
                        return true;
                    }
                }
            } catch (SecurityException e) {
                return false;
            }
        }
        return false;
    }

    public boolean radioEnabled() {
        BluetoothManager bluetoothManager = (BluetoothManager) getSystemService(BluetoothManager.class);
        BluetoothAdapter adapter = bluetoothManager == null ? null : bluetoothManager.getAdapter();
        if (adapter != null) {
            try {
                if (adapter.isEnabled()) {
                    return true;
                }
            } catch (SecurityException e) {
                return false;
            }
        }
        return false;
    }

    public boolean adapterBonded(String str) {
        if (str == null || !BluetoothAdapter.checkBluetoothAddress(str)) {
            return false;
        }
        BluetoothManager bluetoothManager = (BluetoothManager) getSystemService(BluetoothManager.class);
        BluetoothAdapter adapter = bluetoothManager == null ? null : bluetoothManager.getAdapter();
        if (adapter == null || !adapter.isEnabled()) {
            return false;
        }
        try {
            for (BluetoothDevice bluetoothDevice : adapter.getBondedDevices()) {
                if (str.equals(bluetoothDevice.getAddress()) && bluetoothDevice.getBondState() == 12) {
                    return true;
                }
            }
        } catch (SecurityException e) {
        }
        return false;
    }

    private void showConnectionToast() {
        if (connectionToast == null) {
            connectionToast = Toast.makeText(this, R.string.pc_connected, Toast.LENGTH_SHORT);
            connectionToast.show();
        }
    }

    private void clearConnectionToast() {
        if (connectionToast != null) {
            connectionToast.cancel();
            connectionToast = null;
        }
    }

    private boolean response(BluetoothDevice device, int requestId, int status, byte[] value) {
        if (server == null) return false;
        try {
            if (server.sendResponse(device, requestId, status, 0, value)) return true;
        } catch (IllegalStateException | SecurityException ignored) {
        }
        diagnostic(DiagnosticsLog.Event.ResponseFailed);
        return false;
    }

    private void write(int run, BluetoothDevice device, int requestId, BluetoothGattCharacteristic characteristic,
                       boolean prepared, boolean responseNeeded, int offset, byte[] frame) {
        if (!active(run)) return;
        diagnostic(DiagnosticsLog.Event.RequestReceived);
        if (!armed || !selected(device)) {
            diagnostic(DiagnosticsLog.Event.RejectedPeer);
            if (responseNeeded) response(device, requestId, APP_REJECTED, null);
            return;
        }

        Challenge issued = challenge;
        challenge = null;
        long now = SystemClock.elapsedRealtime();
        if (!responseNeeded || prepared || offset != 0 || !COMMAND.equals(characteristic.getUuid())
                || issued == null || !Protocol.verifies(issued.nonce, frame, now - issued.issued)) {
            diagnostic(DiagnosticsLog.Event.RejectedProtocol);
            if (responseNeeded) response(device, requestId, APP_REJECTED, null);
            return;
        }

        dispatchVerifiedGesture(run, frame, status -> response(device, requestId, status, null));
    }

    private void dispatchVerifiedGesture(int run, byte[] frame, IntConsumer reply) {
        int command = frame[0] & 0xff;
        boolean tap = command == Protocol.COORDINATE_TAP;
        int startX, startY, endX, endY;
        if (tap) {
            startX = endX = Protocol.toPixel(Protocol.normalizedX(frame), width);
            startY = endY = Protocol.toPixel(Protocol.normalizedY(frame), height);
        } else if (command == 2 || command == 3) {
            startY = endY = height / 2;
            startX = width * (command == 2 ? 7 : 3) / 10;
            endX = width * (command == 2 ? 3 : 7) / 10;
        } else {
            startX = endX = width / 2;
            startY = height * (command == 4 ? 7 : 3) / 10;
            endY = height * (command == 4 ? 3 : 7) / 10;
        }
        if (!gestureAllowed(startX, startY, endX, endY)) {
            diagnostic(DiagnosticsLog.Event.RejectedTarget);
            lastRejection = "현재 선택한 앱의 화면, 방향, 좌표를 확인해 주세요.";
            reply.accept(APP_REJECTED);
            return;
        }
        long dispatchTime = SystemClock.elapsedRealtime();
        if (Protocol.gestureBusy(tapPending, dispatchTime - lastTap)) {
            diagnostic(DiagnosticsLog.Event.RejectedRate);
            reply.accept(APP_BUSY);
            return;
        }

        Path path = new Path();
        path.moveTo(startX, startY);
        if (!tap) path.lineTo(endX, endY);
        GestureDescription gesture = new GestureDescription.Builder()
                .addStroke(new GestureDescription.StrokeDescription(path, 0, tap ? 45 : 300))
                .setDisplayId(Display.DEFAULT_DISPLAY)
                .build();
        lastRejection = "";
        tapPending = true;
        lastTap = dispatchTime;
        boolean accepted = dispatchGesture(gesture, new GestureResultCallback() {
            @Override
            public void onCompleted(GestureDescription gesture) {
                if (!active(run)) return;
                tapPending = false;
                diagnostic(DiagnosticsLog.Event.DispatchCompleted);
                reply.accept(BluetoothGatt.GATT_SUCCESS);
            }

            @Override
            public void onCancelled(GestureDescription gesture) {
                if (!active(run)) return;
                tapPending = false;
                diagnostic(DiagnosticsLog.Event.DispatchRejected);
                reply.accept(APP_REJECTED);
            }
        }, main);
        if (accepted) {
            diagnostic(DiagnosticsLog.Event.DispatchAccepted);
        } else {
            tapPending = false;
            diagnostic(DiagnosticsLog.Event.DispatchRejected);
            reply.accept(APP_REJECTED);
        }
    }

    private boolean gestureAllowed(int startX, int startY, int endX, int endY) {
        PowerManager power = getSystemService(PowerManager.class);
        KeyguardManager keyguard = getSystemService(KeyguardManager.class);
        Display display = display();
        if (power == null || !power.isInteractive() || keyguard == null || keyguard.isKeyguardLocked()
                || display == null || display.getState() != Display.STATE_ON || display.getRotation() != rotation) {
            return false;
        }
        DisplayMetrics metrics = new DisplayMetrics();
        display.getRealMetrics(metrics);
        if (metrics.widthPixels != width || metrics.heightPixels != height) return false;

        Rect gesture = new Rect(Math.min(startX, endX), Math.min(startY, endY),
                Math.max(startX, endX) + 1, Math.max(startY, endY) + 1);
        AccessibilityWindowInfo top = null;
        Rect topBounds = null;
        for (AccessibilityWindowInfo window : getWindows()) {
            Rect bounds = new Rect();
            window.getBoundsInScreen(bounds);
            if (Rect.intersects(gesture, bounds) && (top == null || window.getLayer() > top.getLayer())) {
                top = window;
                topBounds = bounds;
            }
        }
        if (top == null || !topBounds.contains(gesture) || !top.isActive()
                || top.getType() != AccessibilityWindowInfo.TYPE_APPLICATION
                || top.getDisplayId() != Display.DEFAULT_DISPLAY) return false;
        AccessibilityNodeInfo root = top.getRoot();
        if (root == null || target == null) return false;
        CharSequence foregroundPackage = root.getPackageName();
        return foregroundPackage != null && target.contentEquals(foregroundPackage);
    }
}
