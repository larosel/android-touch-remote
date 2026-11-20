package kr.bttouch.receiver;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.bluetooth.BluetoothAdapter;
import android.bluetooth.BluetoothDevice;
import android.bluetooth.BluetoothManager;
import android.content.ActivityNotFoundException;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.DialogInterface;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageInfo;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.PersistableBundle;
import android.widget.ArrayAdapter;
import android.widget.Button;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.Spinner;
import android.widget.TextView;
import android.widget.Toast;
import java.io.IOException;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.HashSet;
import org.json.JSONException;

public class MainActivity extends Activity {
    private static final int BT = 8;
    private static final int CONNECTION_TOAST_PERMISSION = 9;
    private static final String ASKED_FOR_CONNECTION_TOAST = "asked_for_connection_toast";
    private Spinner app;
    private Spinner receiveMode;
    private TextView linkStatus;
    private SharedPreferences config;
    private TextView pairingStatus;
    private Spinner pc;
    private TextView status;
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final ArrayList<App> apps = new ArrayList<>();
    private final ArrayList<Pc> pcs = new ArrayList<>();
    private final Runnable statusLoop = new Runnable() {
        @Override
        public void run() {
            TouchService touchService = TouchService.instance;
            MainActivity.this.updateConnectionStatus(touchService);
            MainActivity.this.status.setText("수신 상태: " + (touchService == null ? "접근성 서비스가 연결되지 않았습니다." : touchService.status()));
            MainActivity.this.handler.postDelayed(this, 1000L);
        }
    };

    static final class App {
        final String label;
        final String pkg;

        App(String str, String str2) {
            this.pkg = str;
            this.label = str2;
        }

        public String toString() {
            return this.label;
        }
    }

    static final class Pc {
        final String address;
        final String name;

        Pc(String str, String str2) {
            this.address = str;
            this.name = str2;
        }

        public String toString() {
            return this.address.isEmpty() ? this.name : this.name + " · " + this.address;
        }
    }

    @Override
    public void onCreate(Bundle bundle) {
        super.onCreate(bundle);
        try {
            DiagnosticsLog.get();
        } catch (RuntimeException e) {
        }
        getWindow().addFlags(8192);
        this.config = getSharedPreferences("private", 0);
        if (this.config.contains("secret") || this.config.contains("x") || this.config.contains("y")) {
            this.config.edit().remove("secret").remove("x").remove("y").apply();
        }
        ScrollView scrollView = new ScrollView(this);
        LinearLayout linearLayout = new LinearLayout(this);
        int iRound = Math.round(getResources().getDisplayMetrics().density * 18.0f);
        linearLayout.setPadding(iRound, iRound, iRound, iRound);
        linearLayout.setOrientation(1);
        scrollView.addView(linearLayout);
        setContentView(scrollView);
        LinearLayout linearLayout2 = new LinearLayout(this);
        linearLayout2.setOrientation(0);
        linearLayout2.setGravity(16);
        int iRound2 = Math.round(getResources().getDisplayMetrics().density * 34.0f);
        ImageView imageView = new ImageView(this);
        imageView.setImageResource(getApplicationInfo().icon);
        imageView.setImportantForAccessibility(2);
        LinearLayout.LayoutParams layoutParams = new LinearLayout.LayoutParams(iRound2, iRound2);
        layoutParams.setMarginEnd(Math.round(getResources().getDisplayMetrics().density * 9.0f));
        linearLayout2.addView(imageView, layoutParams);
        TextView textView = new TextView(this);
        textView.setText(R.string.app_name);
        textView.setTextSize(24.0f);
        linearLayout2.addView(textView, new LinearLayout.LayoutParams(0, -2, 1.0f));
        linearLayout.addView(linearLayout2, -1, -2);
        label(linearLayout, "선택한 앱이 전면에 있고 잠금이 풀렸을 때만, 신뢰한 PC 한 대에서 제어할 수 있습니다.");
        button(linearLayout, "접근성 설정 열기", () -> startActivity(new Intent(android.provider.Settings.ACTION_ACCESSIBILITY_SETTINGS)));
        label(linearLayout, "수신 방식 (수신 시작을 누르면 적용)");
        receiveMode = new Spinner(this);
        receiveMode.setAdapter(new ArrayAdapter<>(this, android.R.layout.simple_spinner_dropdown_item,
                new String[]{"BLE", "Bluetooth Classic (RFCOMM)"}));
        receiveMode.setSelection(config.getBoolean("rfcomm", false) ? 1 : 0);
        linearLayout.addView(receiveMode, -1, -2);
        button(linearLayout, "블루투스 권한 확인", this::requestBluetoothIfNeeded);
        button(linearLayout, "새 PC 페어링", this::startPairing);
        label(linearLayout, "신뢰할 페어링된 PC");
        this.pc = new Spinner(this);
        linearLayout.addView(this.pc, -1, -2);
        button(linearLayout, "페어링 목록 새로고침", this::refreshPcs);
        label(linearLayout, "제어할 앱");
        this.app = new Spinner(this);
        loadApps();
        linearLayout.addView(this.app, -1, -2);
        label(linearLayout, "탭 좌표는 PC에서만 설정합니다. 수신을 시작하면 선택한 PC의 지정 좌표와 스와이프를 허용합니다.");
        button(linearLayout, "수신 시작 (PC 지정 터치 허용)", this::start);
        button(linearLayout, "수신 중지", MainActivity::stopReceiver);
        this.pairingStatus = label(linearLayout, "PC 페어링: 확인 중");
        this.linkStatus = label(linearLayout, "블루투스 연결: 확인 중");
        this.status = label(linearLayout, "수신 상태: 확인 중");
        this.status.setAccessibilityLiveRegion(0);
        button(linearLayout, "진단 로그 복사", this::copyDiagnostics);
        addReleaseControls(linearLayout);
    }

    private void updateConnectionStatus(TouchService service) {
        String pairing = "확인 불가";
        String link = "확인 불가";
        Object choice = pc.getSelectedItem();
        String address = choice instanceof Pc ? ((Pc) choice).address : "";
        try {
            if (checkSelfPermission(android.Manifest.permission.BLUETOOTH_CONNECT) != PackageManager.PERMISSION_GRANTED) {
                pairing = link = "권한 없음";
            } else if (address.isEmpty()) {
                pairing = link = "PC 선택 없음";
            } else {
                BluetoothManager manager = getSystemService(BluetoothManager.class);
                BluetoothAdapter adapter = manager == null ? null : manager.getAdapter();
                if (adapter != null && adapter.isEnabled() && BluetoothAdapter.checkBluetoothAddress(address)) {
                    switch (adapter.getRemoteDevice(address).getBondState()) {
                        case BluetoothDevice.BOND_NONE:
                            pairing = "미페어링";
                            break;
                        case BluetoothDevice.BOND_BONDING:
                            pairing = "페어링 중";
                            break;
                        case BluetoothDevice.BOND_BONDED:
                            pairing = "페어링됨";
                            TouchService.PeerLinkStatus status = service == null
                                    ? TouchService.PeerLinkStatus.DISCONNECTED : service.linkStatusForSelectedPeer(address);
                            if (status == TouchService.PeerLinkStatus.CONNECTED) {
                                link = "연결됨";
                            } else if (status == TouchService.PeerLinkStatus.DISCONNECTED) {
                                link = "연결 안 됨";
                            }
                            break;
                    }
                }
            }
        } catch (SecurityException | IllegalArgumentException | IllegalStateException ignored) {
            pairing = link = "확인 불가";
        }
        pairingStatus.setText("PC 페어링: " + pairing);
        linkStatus.setText("블루투스 연결: " + link);
    }

    private void copyDiagnostics() {
        try {
            String strSnapshot = DiagnosticsLog.get().snapshot();
            if (strSnapshot.isEmpty()) {
                toast("복사할 진단 로그가 없습니다.");
                return;
            }
            ClipboardManager clipboardManager = (ClipboardManager) getSystemService(ClipboardManager.class);
            if (clipboardManager == null) {
                toast("클립보드를 열 수 없습니다.");
                return;
            }
            ClipData clipDataNewPlainText = ClipData.newPlainText(getString(R.string.app_name) + " 진단 로그 (UTC)", strSnapshot);
            if (Build.VERSION.SDK_INT >= 33) {
                PersistableBundle persistableBundle = new PersistableBundle();
                persistableBundle.putBoolean("android.content.extra.IS_SENSITIVE", true);
                clipDataNewPlainText.getDescription().setExtras(persistableBundle);
            }
            try {
                clipboardManager.setPrimaryClip(clipDataNewPlainText);
                if (Build.VERSION.SDK_INT < 33) {
                    toast("진단 로그를 복사했습니다.");
                }
            } catch (IllegalStateException | SecurityException e) {
                toast("진단 로그를 복사하지 못했습니다.");
            }
        } catch (RuntimeException e2) {
            toast("진단 로그를 불러오지 못했습니다.");
        }
    }

    private static void stopReceiver() {
        TouchService touchService = TouchService.instance;
        if (touchService != null) {
            touchService.stopManually();
        }
    }

    @Override
    protected void onResume() {
        super.onResume();
        refreshPcs();
        this.handler.post(this.statusLoop);
    }

    @Override
    protected void onPause() {
        super.onPause();
        this.handler.removeCallbacks(this.statusLoop);
    }

    @Override
    public void onRequestPermissionsResult(int i, String[] strArr, int[] iArr) {
        super.onRequestPermissionsResult(i, strArr, iArr);
        if (i == BT) {
            refreshPcs();
        }
    }

    private void addReleaseControls(LinearLayout linearLayout) {
        PackageInfo packageInfo;
        try {
            packageInfo = getPackageManager().getPackageInfo(getPackageName(), 0);
        } catch (PackageManager.NameNotFoundException e) {
            packageInfo = null;
        }
        final long longVersionCode = packageInfo == null ? 0L : packageInfo.getLongVersionCode();
        String str = (packageInfo == null || packageInfo.versionName == null) ? "알 수 없음" : packageInfo.versionName;
        LinearLayout linearLayout2 = new LinearLayout(this);
        linearLayout2.setOrientation(0);
        linearLayout2.setGravity(16);
        linearLayout.addView(linearLayout2, -1, -2);
        final Button button = new Button(this);
        button.setText("업데이트 확인");
        button.setOnClickListener(view -> checkForUpdate(button, longVersionCode, str));
        linearLayout2.addView(button, new LinearLayout.LayoutParams(0, -2, 1.0f));
        TextView textView = new TextView(this);
        textView.setText("현재 버전 " + str);
        textView.setGravity(17);
        textView.setTextSize(15.0f);
        linearLayout2.addView(textView, new LinearLayout.LayoutParams(0, -2, 1.0f));
        button(linearLayout, "사용 설명서", this::openGuide);
    }

    public void openGuide() {
        try {
            startActivity(new Intent("android.intent.action.VIEW", Uri.parse(UpdateInfo.GUIDE_URL)).addCategory("android.intent.category.BROWSABLE"));
        } catch (ActivityNotFoundException e) {
            toast("설명서를 열 웹 브라우저가 없습니다.");
        }
    }

    private void openDownload() {
        try {
            Uri apk = Uri.parse(UpdateInfo.GUIDE_URL + "AndroidTouchRemote.apk");
            startActivity(new Intent(Intent.ACTION_VIEW, apk).addCategory(Intent.CATEGORY_BROWSABLE));
        } catch (ActivityNotFoundException | SecurityException e) {
            toast("다운로드 링크를 열 웹 브라우저가 없습니다.");
        }
    }

    private void checkForUpdate(final Button button, final long j, final String str) {
        if (j <= 0) {
            toast("설치된 앱 버전을 읽을 수 없습니다.");
            return;
        }
        button.setEnabled(false);
        button.setText("확인 중…");
        new Thread(() -> {
            UpdateInfo result;
            try {
                result = UpdateInfo.check();
            } catch (IOException | RuntimeException | JSONException ignored) {
                result = null;
            }
            UpdateInfo response = result;
            handler.post(() -> showUpdateResult(button, response, j, str));
        }, "manual-update-check").start();
    }

    private void showUpdateResult(Button button, UpdateInfo updateInfo, long j, String str) {
        if (isFinishing() || isDestroyed()) {
            return;
        }
        button.setEnabled(true);
        button.setText("업데이트 확인");
        if (updateInfo == null) {
            toast("업데이트를 확인하지 못했습니다. 인터넷 연결을 확인한 뒤 다시 시도해 주세요.");
        } else if (updateInfo.versionCode <= j) {
            toast("현재 버전 " + str + "이 최신입니다.");
        } else {
            new AlertDialog.Builder(this).setTitle("새 버전 " + updateInfo.version + "이 있습니다").setMessage("현재 버전 " + str + "\n브라우저에서 APK 다운로드를 열 수 있습니다.").setPositiveButton("다운로드 열기", (dialog, which) -> openDownload()).setNegativeButton("닫기", (DialogInterface.OnClickListener) null).show();
        }
    }

    private TextView label(LinearLayout linearLayout, String str) {
        TextView textView = new TextView(this);
        textView.setText(str);
        textView.setTextSize(16.0f);
        linearLayout.addView(textView, -1, -2);
        return textView;
    }

    private void button(LinearLayout linearLayout, String str, final Runnable runnable) {
        Button button = new Button(this);
        button.setText(str);
        button.setOnClickListener(view -> runnable.run());
        linearLayout.addView(button, -1, -2);
    }

    private void loadApps() {
        this.apps.add(new App("", "선택하세요"));
        PackageManager packageManager = getPackageManager();
        Intent intentAddCategory = new Intent("android.intent.action.MAIN").addCategory("android.intent.category.LAUNCHER");
        HashSet<String> hashSet = new HashSet<>();
        ArrayList<App> arrayList = new ArrayList<>();
        for (ResolveInfo resolveInfo : packageManager.queryIntentActivities(intentAddCategory, 0)) {
            String str = resolveInfo.activityInfo.packageName;
            if (!getPackageName().equals(str) && !TouchService.deniedPackage(str) && hashSet.add(str)) {
                arrayList.add(new App(str, resolveInfo.loadLabel(packageManager).toString()));
            }
        }
        arrayList.sort(Comparator.comparing(item -> item.label, String.CASE_INSENSITIVE_ORDER));
        this.apps.addAll(arrayList);
        ArrayAdapter<App> arrayAdapter = new ArrayAdapter<>(this, android.R.layout.simple_spinner_item, this.apps);
        arrayAdapter.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item);
        this.app.setAdapter(arrayAdapter);
        String string = this.config.getString("app", "");
        for (int i = 0; i < this.apps.size(); i++) {
            if (this.apps.get(i).pkg.equals(string)) {
                this.app.setSelection(i);
            }
        }
    }

    public void refreshPcs() {
        if (this.pc == null) {
            return;
        }
        Pc pc = (Pc) this.pc.getSelectedItem();
        String string = (pc == null || pc.address.isEmpty()) ? this.config.getString("trusted_pc", "") : pc.address;
        this.pcs.clear();
        this.pcs.add(new Pc("", "선택하세요"));
        BluetoothManager bluetoothManager = (BluetoothManager) getSystemService(BluetoothManager.class);
        BluetoothAdapter adapter = bluetoothManager == null ? null : bluetoothManager.getAdapter();
        ArrayList<Pc> arrayList = new ArrayList<>();
        if (checkSelfPermission("android.permission.BLUETOOTH_CONNECT") == 0 && adapter != null) {
            try {
                if (adapter.isEnabled()) {
                    for (BluetoothDevice bluetoothDevice : adapter.getBondedDevices()) {
                        if (bluetoothDevice.getBondState() == 12) {
                            String alias = bluetoothDevice.getAlias();
                            if (alias == null || alias.trim().isEmpty()) {
                                alias = bluetoothDevice.getName();
                            }
                            String address = bluetoothDevice.getAddress();
                            if (alias == null || alias.trim().isEmpty()) {
                                alias = "이름 없음";
                            }
                            arrayList.add(new Pc(address, alias));
                        }
                    }
                }
            } catch (SecurityException e) {
            }
        }
        arrayList.sort(Comparator.comparing((Pc item) -> item.name, String.CASE_INSENSITIVE_ORDER)
                .thenComparing(item -> item.address));
        this.pcs.addAll(arrayList);
        ArrayAdapter<Pc> arrayAdapter = new ArrayAdapter<>(this, android.R.layout.simple_spinner_item, this.pcs);
        arrayAdapter.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item);
        this.pc.setAdapter(arrayAdapter);
        for (int i = 1; i < this.pcs.size(); i++) {
            if (this.pcs.get(i).address.equals(string)) {
                this.pc.setSelection(i);
                return;
            }
        }
    }

    public void startPairing() {
        if (receiveMode.getSelectedItemPosition() == 1) {
            startActivity(new Intent(android.provider.Settings.ACTION_BLUETOOTH_SETTINGS));
            return;
        }
        TouchService touchService = TouchService.instance;
        if (touchService == null) {
            toast("먼저 접근성 설정에서 이 서비스를 켜 주세요.");
        } else if (bluetoothReady()) {
            touchService.startPairing();
        }
    }

    private boolean bluetoothReady() {
        if (!requestBluetoothIfNeeded()) {
            return false;
        }
        BluetoothManager bluetoothManager = (BluetoothManager) getSystemService(BluetoothManager.class);
        if (bluetoothManager == null || bluetoothManager.getAdapter() == null || !bluetoothManager.getAdapter().isEnabled()) {
            toast("블루투스를 먼저 켜 주세요.");
            return false;
        }
        return true;
    }

    public boolean requestBluetoothIfNeeded() {
        boolean classic = receiveMode.getSelectedItemPosition() == 1;
        boolean canConnect = checkSelfPermission(Manifest.permission.BLUETOOTH_CONNECT) == PackageManager.PERMISSION_GRANTED;
        boolean canAdvertise = checkSelfPermission(Manifest.permission.BLUETOOTH_ADVERTISE) == PackageManager.PERMISSION_GRANTED;
        if (canConnect && (classic || canAdvertise)) return true;
        requestPermissions(classic ? new String[]{Manifest.permission.BLUETOOTH_CONNECT}
                : new String[]{Manifest.permission.BLUETOOTH_CONNECT, Manifest.permission.BLUETOOTH_ADVERTISE}, BT);
        return false;
    }

    public void start() {
        TouchService touchService = TouchService.instance;
        if (touchService == null) {
            toast("먼저 접근성 설정에서 이 서비스를 켜 주세요.");
            return;
        }
        if (bluetoothReady()) {
            Pc pc = (Pc) this.pc.getSelectedItem();
            if (pc == null || pc.address.isEmpty()) {
                toast("페어링된 PC를 선택해 주세요.");
                return;
            }
            App app = (App) this.app.getSelectedItem();
            if (app == null || app.pkg.isEmpty()) {
                toast("제어할 앱을 선택해 주세요.");
            } else {
                boolean rfcomm = receiveMode.getSelectedItemPosition() == 1;
                if (!touchService.start(app.pkg, pc.address, pc.name, rfcomm)) return;
                this.config.edit().putString("app", app.pkg).putString("trusted_pc", pc.address)
                        .putBoolean("rfcomm", rfcomm).apply();
                requestConnectionToastPermissionOnce();
            }
        }
    }

    private void requestConnectionToastPermissionOnce() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU
                && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
                && !config.getBoolean(ASKED_FOR_CONNECTION_TOAST, false)) {
            // Android can suppress background text toasts while app notifications are disabled.
            config.edit().putBoolean(ASKED_FOR_CONNECTION_TOAST, true).apply();
            requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS}, CONNECTION_TOAST_PERMISSION);
        }
    }

    private void toast(String str) {
        Toast.makeText(this, str, 1).show();
    }
}
