using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace GalaxyTouch;

internal sealed partial class TouchForm : Form
{
	private sealed record Peer(ulong Address, BluetoothAddressType AddressType, string Name, string? ClassicId = null)
	{
		public override string ToString()
		{
			return ClassicId != null ? (string.IsNullOrWhiteSpace(Name) ? "블루투스 기기" : Name)
				: $"{(string.IsNullOrWhiteSpace(Name) ? "BLE 기기" : Name)} ({Address:X12})";
		}
	}

	private sealed class PairingRequiredException : InvalidOperationException
	{
		public PairingRequiredException(string message)
			: base(message)
		{
		}
	}

	private sealed class PhoneApprovalException : InvalidOperationException
	{
		public PhoneApprovalException()
			: base("페어링을 확인했습니다. 안드로이드 앱에서 이 PC를 선택하고 수신 시작을 누른 뒤, Windows에서 연결을 다시 누르세요.")
		{
		}
	}

	private sealed class LinkState
	{
		// A disconnect can be reported on a Bluetooth thread before its UI callback runs.
		public volatile bool WasDisconnected;
	}

	private sealed class LinkAttempt
	{
		public DiagnosticPhase Stage { get; private set; }

		public DiagnosticCacheLane? CacheLane { get; set; }

		public GattCommunicationStatus? GattStatus { get; set; }

		public byte? ProtocolError { get; set; }

		public void Enter(DiagnosticPhase stage)
		{
			Stage = stage;
			GattStatus = null;
			ProtocolError = null;
		}
	}

	private sealed class GattUnavailableException : InvalidOperationException
	{
		internal GattUnavailableException(string message)
			: base(message)
		{
		}
	}

	private static readonly Guid ServiceUuid = new Guid("1082b712-016b-4acf-95ef-816545ad2100");

	private static readonly Guid CommandUuid = new Guid("5f1a9f77-86b2-4914-8485-6f4c02be04d4");

	private const DevicePairingProtectionLevel PairingProtection = DevicePairingProtectionLevel.EncryptionAndAuthentication;

	private const GattProtectionLevel AttributeProtection = GattProtectionLevel.EncryptionAndAuthenticationRequired;

	private const int FirstHotkeyId = 9242;

	private const int LastHotkeyId = 49151;

	private const int WmHotkey = 786;

	private static readonly string SettingsDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GalaxyTouch");

	private readonly DiagnosticsLog diagnostics = new DiagnosticsLog();

	private static readonly string SettingsPath = Path.Combine(SettingsDirectory, "bindings.json");

	private static readonly string RememberedPeerPath = Path.Combine(SettingsDirectory, "confirmed-peer.id");

	private static readonly string LegacySettingsPath = Path.Combine(SettingsDirectory, "shortcuts.json");

	private Binding[] bindings = Array.Empty<Binding>();

	private int nextHotkeyId = 9242;

	private readonly ComboBox peers = new ComboBox
	{
		DropDownStyle = ComboBoxStyle.DropDownList,
		Dock = DockStyle.Fill
	};

	private readonly Label status = new Label
	{
		AutoSize = true,
		Dock = DockStyle.Top,
		Text = "안드로이드 앱에서 PC 페어링 또는 수신을 시작한 뒤 검색하세요."
	};

	private readonly Label pairHint = new Label
	{
		AutoSize = true,
		Text = "기기를 선택한 후 ‘연결’을 누르면 Windows가 페어링 상태를 확인합니다."
	};

	private readonly Label adapterHeading = new Label
	{
		AutoSize = true,
		Text = "이 PC의 기본 블루투스 어댑터 주소"
	};

	private readonly TextBox adapterValue = new TextBox
	{
		ReadOnly = true,
		ShortcutsEnabled = true,
		Dock = DockStyle.Fill,
		AccessibleName = "이 PC의 기본 블루투스 어댑터 주소",
		PlaceholderText = "주소가 표시됩니다."
	};

	private readonly Button copyAdapter = new Button
	{
		AutoSize = true,
		Enabled = false,
		Text = "복사"
	};

	private readonly Label adapterInfo = new Label
	{
		AutoSize = true,
		Text = "기본 어댑터를 확인하는 중입니다.",
		AccessibleName = "블루투스 어댑터 확인 결과"
	};

	private bool readingAdapter;

	private readonly System.Windows.Forms.Panel mainScrollBody = new System.Windows.Forms.Panel
	{
		Dock = DockStyle.Fill,
		AutoScroll = true,
		Margin = Padding.Empty,
		TabStop = false
	};

	private readonly TableLayoutPanel mainContent = new TableLayoutPanel
	{
		ColumnCount = 2,
		RowCount = 9,
		Dock = DockStyle.Top,
		AutoSize = true,
		AutoSizeMode = AutoSizeMode.GrowAndShrink,
		Padding = new Padding(12),
		Margin = Padding.Empty
	};

	private readonly System.Windows.Forms.Panel mainStatusArea = new System.Windows.Forms.Panel
	{
		Dock = DockStyle.Fill,
		AutoScroll = true,
		Margin = Padding.Empty,
		Padding = new Padding(12, 8, 12, 8),
		AccessibleName = "연결 및 업데이트 상태"
	};

	private readonly TableLayoutPanel mainShell = new TableLayoutPanel
	{
		ColumnCount = 1,
		RowCount = 2,
		Dock = DockStyle.Fill,
		Margin = Padding.Empty
	};

	private bool reflowingMain;

	private readonly Button scan = new Button
	{
		AutoSize = true,
		Text = "검색"
	};

	private readonly Button connect = new Button
	{
		AutoSize = true,
		Text = "연결"
	};

	private readonly Button disconnect = new Button
	{
		AutoSize = true,
		Text = "연결 해제"
	};

	private readonly Button settings = new Button
	{
		AutoSize = true,
		Text = "단축키 설정"
	};

	private readonly Button checkUpdate = new Button
	{
		AutoSize = true,
		Text = "업데이트 확인"
	};

	private readonly Button guide = new Button
	{
		AutoSize = true,
		Text = "사용 설명서"
	};

	private readonly Button copyDiagnostics = new Button
	{
		AutoSize = true,
		Text = "진단 로그 복사",
		AccessibleDescription = "이번 실행의 최근 블루투스 진단 기록을 클립보드에 복사합니다."
	};

	private readonly CancellationTokenSource lifetime = new CancellationTokenSource();

	private readonly Icon? brandedIcon = ReadBrandIcon();

	private readonly NotifyIcon tray = new NotifyIcon();

	private readonly ContextMenuStrip trayMenu = new ContextMenuStrip();

	private readonly Label summary = new Label
	{
		AutoSize = true,
		Dock = DockStyle.Fill
	};

	private BluetoothLEDevice? device;

	private GattDeviceService? service;

	private GattCharacteristic? command;

	private LinkState? linkIdentity;

	private CancellationTokenSource? connectionIntent;

	private readonly LiveGestureQueue<Binding> gestureQueue = new LiveGestureQueue<Binding>();

	private CancellationTokenSource? gesturePump;

	private long nextGestureAt;

	private Peer? selectedPeer;

	private string? selectedDeviceId;

	private CancellationTokenSource? shortcutRecovery;

	private bool sessionCanRecover;

	private TypedEventHandler<BluetoothLEDevice, object>? onLinkStatusChanged;

	private GattSession? observedSession;

	private TypedEventHandler<GattSession, GattSessionStatusChangedEventArgs>? onSessionStatusChanged;

	private bool firstSearchAttempted;

	private bool busy;

	private bool closing;

	private bool editing;

	private bool exiting;

	private readonly Dictionary<int, Binding> registered = new Dictionary<int, Binding>();

	private const string WeakBondMessage = "이 블루투스 연결은 인증된 페어링을 지원하지 않거나 기존 연결이 약한 방식입니다. 양쪽에서 기존 페어링을 삭제한 뒤 다시 페어링하세요. 약한 방식으로 연결하지 않습니다.";

	private static byte? ReadOptionalProtocol(Func<byte?> get)
	{
		try
		{
			return get();
		}
		catch (Exception)
		{
			return null;
		}
	}

	private void RecordAttemptFailure(DiagnosticEvent code, LinkAttempt attempt, Exception? error = null)
	{
		diagnostics.RecordFailure(code, attempt.Stage, error, attempt.GattStatus, attempt.ProtocolError, attempt.CacheLane);
	}

	public TouchForm()
	{
		diagnostics.Record(DiagnosticEvent.AppStarted);
		Text = AppInfo.Name;
		base.Icon = brandedIcon ?? SystemIcons.Application;
		base.AutoScaleDimensions = new SizeF(96f, 96f);
		base.AutoScaleMode = AutoScaleMode.Dpi;
		base.ClientSize = new Size(650, 370);
		base.FormBorderStyle = FormBorderStyle.Sizable;
		base.StartPosition = FormStartPosition.CenterScreen;
		mainContent.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
		mainContent.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
		for (int i = 0; i < mainContent.RowCount; i++)
		{
			mainContent.RowStyles.Add(new RowStyle(SizeType.AutoSize));
		}
		mainContent.Controls.Add(summary, 0, 0);
		mainContent.SetColumnSpan(summary, 2);
		mainContent.Controls.Add(adapterHeading, 0, 1);
		mainContent.SetColumnSpan(adapterHeading, 2);
		mainContent.Controls.Add(adapterValue, 0, 2);
		mainContent.Controls.Add(copyAdapter, 1, 2);
		mainContent.Controls.Add(adapterInfo, 0, 3);
		mainContent.SetColumnSpan(adapterInfo, 2);
		InitializeTransportPicker();
		mainContent.Controls.Add(peers, 0, 5);
		mainContent.Controls.Add(scan, 1, 5);
		mainContent.Controls.Add(pairHint, 0, 6);
		mainContent.Controls.Add(connect, 1, 6);
		FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel
		{
			AutoSize = true,
			AutoSizeMode = AutoSizeMode.GrowAndShrink,
			Dock = DockStyle.Fill,
			WrapContents = true
		};
		flowLayoutPanel.Controls.AddRange(new Control[2] { disconnect, settings });
		mainContent.Controls.Add(flowLayoutPanel, 0, 7);
		mainContent.SetColumnSpan(flowLayoutPanel, 2);
		FlowLayoutPanel flowLayoutPanel2 = new FlowLayoutPanel
		{
			AutoSize = true,
			AutoSizeMode = AutoSizeMode.GrowAndShrink,
			Dock = DockStyle.Fill,
			WrapContents = true
		};
		flowLayoutPanel2.Controls.AddRange(new Control[4]
		{
			new Label
			{
				Text = "현재 버전 " + AppInfo.Version,
				AutoSize = true,
				Anchor = AnchorStyles.Left
			},
			checkUpdate,
			guide,
			copyDiagnostics
		});
		mainContent.Controls.Add(flowLayoutPanel2, 0, 8);
		mainContent.SetColumnSpan(flowLayoutPanel2, 2);
		mainScrollBody.Controls.Add(mainContent);
		mainStatusArea.Controls.Add(status);
		mainShell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
		mainShell.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
		mainShell.RowStyles.Add(new RowStyle(SizeType.Absolute, 46f));
		mainShell.Controls.Add(mainScrollBody, 0, 0);
		mainShell.Controls.Add(mainStatusArea, 0, 1);
		base.Controls.Add(mainShell);
		mainShell.ClientSizeChanged += delegate
		{
			ReflowMain();
		};
		mainScrollBody.ClientSizeChanged += delegate
		{
			ReflowMain();
		};
		mainStatusArea.ClientSizeChanged += delegate
		{
			ReflowMain();
		};
		scan.Click += async delegate
		{
			_ = ReadAdapterAddressAsync();
			await ScanAsync();
		};
		copyAdapter.Click += delegate
		{
			CopyAdapterAddress();
		};
		connect.Click += async delegate
		{
			await ConnectAsync();
		};
		disconnect.Click += delegate
		{
			bool flag = UseRfcomm ? TrySaveSetting(RememberedClassicPeerPath, null) : TrySaveRememberedPeer(null);
			Disconnect();
			ShowStatus(flag ? "연결을 해제했습니다. 자동 연결을 사용하려면 다시 연결하세요." : "연결을 해제했지만 자동 연결 설정을 지우지 못했습니다.");
		};
		settings.Click += delegate
		{
			EditHotkeys();
		};
		checkUpdate.Click += async delegate
		{
			await CheckUpdateAsync();
		};
		guide.Click += delegate
		{
			OpenGuide();
		};
		copyDiagnostics.Click += delegate
		{
			CopyDiagnostics();
		};
		peers.SelectedIndexChanged += delegate
		{
			InvalidateGestures();
			UpdateControls();
		};
		LoadHotkeys();
		InitializeTray();
		UpdateControls();
	}

	protected override void OnShown(EventArgs e)
	{
		base.OnShown(e);
		MaybeSearchOnFirstShow();
	}

	private void MaybeSearchOnFirstShow()
	{
		if (!firstSearchAttempted && !closing && !busy && connectionIntent == null && base.Visible && base.WindowState != FormWindowState.Minimized)
		{
			_ = ScanAsync();
		}
	}

	protected override void OnLoad(EventArgs e)
	{
		base.OnLoad(e);
		FitMainToWorkArea(firstLoad: true);
		_ = ReadAdapterAddressAsync();
	}

	protected override void OnDpiChanged(DpiChangedEventArgs e)
	{
		base.OnDpiChanged(e);
		if (!base.IsHandleCreated || base.IsDisposed)
		{
			return;
		}
		BeginInvoke(delegate
		{
			if (!base.IsDisposed)
			{
				FitMainToWorkArea(firstLoad: false);
			}
		});
	}

	private void FitMainToWorkArea(bool firstLoad)
	{
		if (base.WindowState != FormWindowState.Minimized)
		{
			if (base.WindowState == FormWindowState.Maximized)
			{
				ReflowMain();
				return;
			}
			Rectangle workingArea = Screen.FromControl(this).WorkingArea;
			Size windowChrome = new Size(base.Width - base.ClientSize.Width, base.Height - base.ClientSize.Height);
			Size available = EditorLayoutMetrics.AvailableClient(workingArea.Size, windowChrome, base.DeviceDpi);
			(Size, Size) tuple = MainLayoutMetrics.WindowSize(available, 0, 0, base.DeviceDpi, firstLoad ? ((Size?)null) : new Size?(base.ClientSize));
			MinimumSize = Size.Empty;
			(base.ClientSize, _) = tuple;
			PerformLayout();
			ReflowMain();
			int height = mainContent.GetPreferredSize(new Size(base.ClientSize.Width, 0)).Height;
			(Size, Size) tuple3 = MainLayoutMetrics.WindowSize(available, height, MeasureStatusHeight(), base.DeviceDpi, firstLoad ? ((Size?)null) : new Size?(tuple.Item1));
			base.ClientSize = tuple3.Item1;
			MinimumSize = new Size(tuple3.Item2.Width + windowChrome.Width, tuple3.Item2.Height + windowChrome.Height);
			ReflowMain();
		}
	}

	private int MeasureStatusHeight()
	{
		int width = Math.Max(1, mainStatusArea.ClientSize.Width - mainStatusArea.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth);
		return status.GetPreferredSize(new Size(width, 0)).Height + mainStatusArea.Padding.Vertical;
	}

	private void ReflowMain()
	{
		if (reflowingMain || !base.IsHandleCreated || base.IsDisposed || mainShell.RowStyles.Count < 2)
		{
			return;
		}
		reflowingMain = true;
		try
		{
			int num = Math.Max(1, mainScrollBody.ClientSize.Width - mainContent.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth);
			int width = Math.Max(1, num - summary.Margin.Horizontal);
			int num2 = new Button[3] { connect, scan, copyAdapter }.Max((Button button) => button.GetPreferredSize(Size.Empty).Width + button.Margin.Horizontal);
			int width2 = Math.Max(1, num - num2 - pairHint.Margin.Horizontal);
			int width3 = Math.Max(1, mainStatusArea.ClientSize.Width - mainStatusArea.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth);
			SetWrap(summary, width);
			SetWrap(pairHint, width2);
			SetWrap(adapterHeading, width);
			SetWrap(adapterInfo, width);
			SetWrap(status, width3);
			int num3 = MainLayoutMetrics.FooterHeight(base.ClientSize.Height, MeasureStatusHeight(), base.DeviceDpi);
			if (mainShell.RowStyles[1].Height != (float)num3)
			{
				mainShell.RowStyles[1].Height = num3;
			}
		}
		finally
		{
			reflowingMain = false;
		}
	}

	private static void SetWrap(Label label, int width)
	{
		Size size = new Size(width, 0);
		if (label.MaximumSize != size)
		{
			label.MaximumSize = size;
		}
	}

	private async Task ReadAdapterAddressAsync()
	{
		if (closing || readingAdapter)
		{
			return;
		}
		readingAdapter = true;
		adapterValue.Clear();
		copyAdapter.Enabled = false;
		copyAdapter.Text = "복사";
		adapterInfo.Text = "기본 어댑터를 확인하는 중입니다.";
		try
		{
			using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
			deadline.CancelAfter(TimeSpan.FromSeconds(5.0));
			BluetoothAdapter bluetoothAdapter = await BluetoothAdapter.GetDefaultAsync().AsTask(deadline.Token);
			if (closing)
			{
				return;
			}
			string text = (((object)bluetoothAdapter == null) ? null : AdapterAddress.Format(bluetoothAdapter.BluetoothAddress));
			if (text == null)
			{
				adapterInfo.Text = "기본 어댑터 주소를 찾지 못했습니다. Windows Bluetooth를 켠 뒤 검색을 눌러 다시 확인하세요.";
				return;
			}
			bool isLowEnergySupported = bluetoothAdapter.IsLowEnergySupported;
			adapterValue.Text = text;
			copyAdapter.Enabled = true;
			adapterInfo.Text = (isLowEnergySupported ? "이 주소는 PC의 블루투스 어댑터 주소입니다. 안드로이드 기기에 표시되는 PC의 LE 주소와 다를 수 있습니다." : "기본 어댑터가 Bluetooth LE를 지원하지 않는 것으로 확인됩니다.");
		}
		catch (Exception ex) when (((ex is OperationCanceledException || ex is COMException || ex is UnauthorizedAccessException || ex is InvalidOperationException) ? 1 : 0) != 0)
		{
			if (!closing)
			{
				adapterInfo.Text = "기본 어댑터 주소를 확인하지 못했습니다. Windows Bluetooth 상태를 확인하세요.";
			}
		}
		finally
		{
			readingAdapter = false;
			if (!closing)
			{
				ReflowMain();
			}
		}
	}

	private void CopyAdapterAddress()
	{
		if (!copyAdapter.Enabled || string.IsNullOrEmpty(adapterValue.Text))
		{
			return;
		}
		try
		{
			Clipboard.SetText(adapterValue.Text);
			copyAdapter.Text = "복사됨";
			ReflowMain();
		}
		catch (ExternalException)
		{
			adapterValue.Focus();
			adapterValue.SelectAll();
			adapterInfo.Text = "지금은 복사할 수 없습니다. 주소를 선택한 상태에서 Ctrl+C로 다시 시도하세요.";
			ReflowMain();
		}
	}

	private void CopyDiagnostics()
	{
		try
		{
			Clipboard.SetText(diagnostics.Snapshot());
			ShowStatus("진단 로그를 복사했습니다. 필요한 경우만 공유하세요.");
		}
		catch (ExternalException)
		{
			ShowStatus("클립보드를 사용할 수 없습니다. 잠시 후 다시 시도하세요.");
		}
	}

	private static Icon? ReadBrandIcon()
	{
		using Stream stream = typeof(TouchForm).Assembly.GetManifestResourceStream("GalaxyTouch.GalaxyTouch.ico");
		if (stream == null)
		{
			return null;
		}
		using Icon icon = new Icon(stream);
		return (Icon)icon.Clone();
	}

	private async Task CheckUpdateAsync()
	{
		if (closing || !checkUpdate.Enabled)
		{
			return;
		}
		checkUpdate.Enabled = false;
		ShowStatus("업데이트를 확인하는 중입니다…");
		try
		{
			ReleaseCheck.Update update = await ReleaseCheck.FetchAsync(lifetime.Token);
			ShowStatus(update.Code > AppInfo.VersionCode
				? "새 버전 " + update.Version + "이 있습니다. 사용 설명서에서 직접 내려받을 수 있습니다."
				: "최신 버전(" + AppInfo.Version + ")을 사용 중입니다.");
		}
		catch (Exception ex) when (((ex is HttpRequestException || ex is IOException || ex is InvalidDataException || ex is JsonException || ex is OperationCanceledException) ? 1 : 0) != 0)
		{
			ShowStatus("업데이트를 확인하지 못했습니다. 네트워크나 안내 페이지를 확인해 주세요.");
		}
		finally
		{
			if (!closing)
			{
				checkUpdate.Enabled = true;
			}
		}
	}

	private void OpenGuide()
	{
		try
		{
			Process.Start(new ProcessStartInfo(ReleaseCheck.Site)
			{
				UseShellExecute = true
			})?.Dispose();
		}
		catch (Exception ex) when (((ex is Win32Exception || ex is InvalidOperationException) ? 1 : 0) != 0)
		{
			ShowStatus("기본 브라우저에서 사용 설명서를 열지 못했습니다.");
		}
	}

	private void InitializeTray()
	{
		trayMenu.Items.Add("열기", null, delegate
		{
			ShowFromTray();
		});
		trayMenu.Items.Add("종료", null, delegate
		{
			exiting = true;
			Close();
		});
		tray.Icon = brandedIcon ?? SystemIcons.Application;
		tray.ContextMenuStrip = trayMenu;
		tray.DoubleClick += delegate
		{
			ShowFromTray();
		};
		tray.Text = $"{AppInfo.Name} (이 세션에서 다시 연결 필요)";
		tray.Visible = true;
	}

	private void ShowFromTray()
	{
		if (!closing && !editing)
		{
			Show();
			if (base.WindowState == FormWindowState.Minimized)
			{
				base.WindowState = FormWindowState.Normal;
			}
			Activate();
			MaybeSearchOnFirstShow();
		}
	}

	private void LoadHotkeys()
	{
		try
		{
			if (File.Exists(SettingsPath))
			{
				bindings = Bindings.Read(SettingsPath);
			}
			else if (File.Exists(LegacySettingsPath))
			{
				bindings = Bindings.Migrate(LegacySettingsPath);
				ShowStatus("이전 버전의 단축키 설정을 불러왔습니다.");
			}
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is InvalidDataException) ? 1 : 0) != 0)
		{
			ShowStatus("저장한 단축키를 읽을 수 없습니다. 단축키 설정을 확인하세요.");
		}
		UpdateHotkeySummary();
	}

	private void UpdateHotkeySummary()
	{
		int num = bindings.Count((Binding b) => !b.IsDispatchable);
		summary.Text = ((bindings.Length == 0) ? "아직 등록한 단축키가 없습니다. 단축키 설정에서 추가하세요." : ($"단축키 {bindings.Length}개 설정됨" + ((num > 0) ? $" · 좌표 지정 필요 {num}개" : "") + ": " + string.Join("  /  ", bindings.Take(2).Select(delegate(Binding b)
		{
			Binding binding = b;
			string label = binding.Shortcut.Label;
			binding = b;
			return label + " " + binding.ActionLabel;
		})) + ((bindings.Length > 2) ? " …" : "")));
		ReflowMain();
	}

	private void EditHotkeys()
	{
		if (busy || closing || editing)
		{
			return;
		}
		editing = true;
		InvalidateGestures();
		shortcutRecovery?.Cancel();
		try
		{
			using ShortcutDialog shortcutDialog = new ShortcutDialog(bindings, ApplyHotkeys);
			if (shortcutDialog.ShowDialog(this) == DialogResult.OK)
			{
				ShowStatus("단축키를 저장했습니다.");
			}
		}
		finally
		{
			editing = false;
		}
	}

	private string? ApplyHotkeys(Binding[] requested)
	{
		bool flag = sessionCanRecover && connectionIntent != null;
		Binding[] previous = registered.Values.ToArray();
		UnregisterAllHotkeys();
		List<string> list = RegisterAllHotkeys(requested);
		if (list.Count != 0)
		{
			return string.Concat("등록 실패: " + SummarizeConflicts(list) + ". 다른 앱과 충돌하거나 Windows에서 사용할 수 없는 키입니다.", RestorePreviousHotkeys(previous, flag));
		}
		try
		{
			Bindings.Write(SettingsPath, requested);
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException) ? 1 : 0) != 0)
		{
			return "단축키 설정을 저장하지 못했습니다." + RestorePreviousHotkeys(previous, flag);
		}
		bindings = requested;
		if (!flag)
		{
			UnregisterAllHotkeys();
		}
		UpdateHotkeySummary();
		return null;
	}

	private string RestorePreviousHotkeys(Binding[] previous, bool connected)
	{
		UnregisterAllHotkeys();
		if (!connected)
		{
			return " 기존 설정은 바뀌지 않았습니다.";
		}
		List<string> list = RegisterAllHotkeys(previous);
		if (list.Count != 0)
		{
			return " 기존 설정은 그대로지만 다음 단축키를 다시 등록하지 못했습니다: " + SummarizeConflicts(list);
		}
		return " 기존 설정은 그대로 유지됩니다.";
	}

	private static string SummarizeConflicts(List<string> items)
	{
		return string.Join(", ", items.Take(3)) + ((items.Count > 3) ? $" 외 {items.Count - 3}개" : "");
	}

	private List<string> RegisterAllHotkeys(Binding[] values)
	{
		List<string> list = new List<string>();
		for (int i = 0; i < values.Length; i++)
		{
			Binding value = values[i];
			if (value.IsDispatchable && !registered.Values.Contains(value))
			{
				int num = nextHotkeyId++;
				if (nextHotkeyId > 49151)
				{
					nextHotkeyId = 9242;
				}
				if (RegisterHotKey(base.Handle, num, value.Shortcut.Modifiers | 0x4000, value.Shortcut.Key))
				{
					registered[num] = value;
				}
				else
				{
					diagnostics.RecordHotkeyRegistrationFailure(Marshal.GetLastPInvokeError());
					list.Add(value.Shortcut.Label);
				}
			}
		}
		return list;
	}

	private void UnregisterAllHotkeys()
	{
		if (base.IsHandleCreated)
		{
			foreach (int key in registered.Keys)
			{
				UnregisterHotKey(base.Handle, key);
			}
		}
		registered.Clear();
	}

	private void ShowStatus(string text)
	{
		if (!closing)
		{
			status.Text = text;
			mainStatusArea.AutoScrollPosition = Point.Empty;
			ReflowMain();
		}
	}

	private void UpdateControls()
	{
		if (!closing)
		{
			bool flag = connectionIntent != null;
			scan.Enabled = !busy && !flag;
			peers.Enabled = !busy && !flag;
			transportPicker.Enabled = !busy && !flag;
			connect.Enabled = !busy && !flag && peers.SelectedItem is Peer;
			disconnect.Enabled = flag;
			settings.Enabled = !busy;
		}
	}

	private async Task ScanAsync()
	{
		if (busy || closing || connectionIntent != null)
		{
			return;
		}
		bool flag = !firstSearchAttempted;
		firstSearchAttempted = true;
		if (UseRfcomm)
		{
			await ScanRfcommAsync(flag);
			return;
		}
		string remembered = (flag ? ReadRememberedPeer() : null);
		Peer[] autoCandidates = null;
		busy = true;
		peers.Items.Clear();
		UpdateControls();
		ShowStatus("주변에서 터치 리모트 앱을 실행 중인 기기를 찾고 있습니다…");
		try
		{
			ConcurrentDictionary<(ulong Address, BluetoothAddressType Type), Peer> seen = new ConcurrentDictionary<(ulong, BluetoothAddressType), Peer>();
			BluetoothLEAdvertisementWatcher watcher = new BluetoothLEAdvertisementWatcher
			{
				ScanningMode = BluetoothLEScanningMode.Active
			};
			watcher.AdvertisementFilter.Advertisement.ServiceUuids.Add(ServiceUuid);
			TaskCompletionSource<BluetoothError> stopped = new TaskCompletionSource<BluetoothError>(TaskCreationOptions.RunContinuationsAsynchronously);
			watcher.Received += OnReceived;
			watcher.Stopped += OnStopped;
			try
			{
				watcher.Start();
				await Task.WhenAny(Task.Delay(TimeSpan.FromSeconds(5.0)), stopped.Task);
				if (stopped.Task.IsCompletedSuccessfully && stopped.Task.Result != BluetoothError.Success)
				{
					throw new InvalidOperationException($"Bluetooth 검색 실패: {stopped.Task.Result}");
				}
			}
			finally
			{
				watcher.Received -= OnReceived;
				watcher.Stopped -= OnStopped;
				if (watcher.Status == BluetoothLEAdvertisementWatcherStatus.Started)
				{
					watcher.Stop();
				}
			}
			if (closing)
			{
				return;
			}
			Dictionary<ulong, string> dictionary = (seen.Values.Any((Peer p) => string.IsNullOrWhiteSpace(p.Name)) ? (await KnownBleNamesAsync()) : new Dictionary<ulong, string>());
			Dictionary<ulong, string> dictionary2 = dictionary;
			Dictionary<ulong, string> names = dictionary2;
			if (closing)
			{
				return;
			}
			string value;
			foreach (Peer item in from p in seen.Values
				select (string.IsNullOrWhiteSpace(p.Name) && names.TryGetValue(p.Address, out value)) ? p with
				{
					Name = value
				} : p into x
				orderby x.Name, x.Address
				select x)
			{
				peers.Items.Add(item);
			}
			if (peers.Items.Count > 0)
			{
				peers.SelectedIndex = 0;
				ShowStatus("목록의 첫 번째 기기를 선택했습니다. 연결할 기기가 맞는지 확인한 뒤 ‘연결’을 누르세요.");
				if (remembered != null)
				{
					autoCandidates = peers.Items.Cast<Peer>().ToArray();
				}
			}
			else
			{
				ShowStatus("검색 결과가 없습니다. 안드로이드 기기에서 블루투스를 켜고 앱의 페어링 또는 수신을 시작하세요.");
			}
			void OnReceived(BluetoothLEAdvertisementWatcher _, BluetoothLEAdvertisementReceivedEventArgs e)
			{
				Peer peer = new Peer(e.BluetoothAddress, e.BluetoothAddressType, e.Advertisement.LocalName ?? "");
				seen.AddOrUpdate((peer.Address, peer.AddressType), peer, ((ulong Address, BluetoothAddressType Type) tuple, Peer old) => string.IsNullOrWhiteSpace(peer.Name) ? old : peer);
			}
			void OnStopped(BluetoothLEAdvertisementWatcher _, BluetoothLEAdvertisementWatcherStoppedEventArgs e)
			{
				stopped.TrySetResult(e.Error);
			}
		}
		catch (Exception ex)
		{
			ShowStatus(ex.Message);
		}
		finally
		{
			busy = false;
			UpdateControls();
		}
		if (remembered != null && autoCandidates != null && base.Visible && base.WindowState != FormWindowState.Minimized)
		{
			await TryAutoConnectAsync(remembered, autoCandidates);
		}
	}

	private async Task<Dictionary<ulong, string>> KnownBleNamesAsync()
	{
		Dictionary<ulong, string> names = new Dictionary<ulong, string>();
		try
		{
			using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
			deadline.CancelAfter(TimeSpan.FromSeconds(2.0));
			foreach (DeviceInformation item in await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(pairingState: true), new[] { "System.Devices.Aep.DeviceAddress" }, DeviceInformationKind.AssociationEndpoint).AsTask(deadline.Token))
			{
				if (!string.IsNullOrWhiteSpace(item.Name) && item.Properties.TryGetValue("System.Devices.Aep.DeviceAddress", out var value) && value is string text && ulong.TryParse(text.Replace(":", "").Replace("-", ""), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var result))
				{
					names.TryAdd(result, item.Name);
				}
			}
		}
		catch (Exception ex) when (((ex is OperationCanceledException || ex is COMException || ex is UnauthorizedAccessException || ex is InvalidOperationException) ? 1 : 0) != 0)
		{
		}
		return names;
	}

	private static string? ReadRememberedPeer() => ReadStoredSetting(RememberedPeerPath);

	private static string? ReadStoredSetting(string path)
	{
		try
		{
			FileInfo fileInfo = new FileInfo(path);
			bool flag = !fileInfo.Exists;
			if (!flag)
			{
				long length = fileInfo.Length;
				bool flag2 = ((length < 1 || length > 4096) ? true : false);
				flag = flag2;
			}
			if (flag)
			{
				return null;
			}
			string text = File.ReadAllText(path);
			return (string.IsNullOrWhiteSpace(text) || text.Length > 1024) ? null : text;
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException) ? 1 : 0) != 0)
		{
			return null;
		}
	}

	private static bool TrySaveRememberedPeer(string? id) => TrySaveSetting(RememberedPeerPath, id);

	private static bool TrySaveSetting(string path, string? id)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(id) || id.Length > 1024)
			{
				File.Delete(path);
				return true;
			}
			Directory.CreateDirectory(SettingsDirectory);
			File.WriteAllText(path + ".tmp", id);
			File.Move(path + ".tmp", path, overwrite: true);
			return true;
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException) ? 1 : 0) != 0)
		{
			return false;
		}
	}

	private async Task TryAutoConnectAsync(string expectedId, Peer[] candidates)
	{
		if (closing || busy || connectionIntent != null)
		{
			return;
		}
		CancellationTokenSource intent = (connectionIntent = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token));
		CancellationToken token = intent.Token;
		UpdateControls();
		diagnostics.Record(DiagnosticEvent.ConnectStarted);
		LinkAttempt attempt = new LinkAttempt();
		ShowStatus("전에 연결한 기기가 검색되었는지 확인하는 중입니다.");
		try
		{
			using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
			timeout.CancelAfter(TimeSpan.FromSeconds(12.0));
			bool flag = default(bool);
			foreach (Peer peer in candidates)
			{
				attempt.Enter(DiagnosticPhase.Open);
				token.ThrowIfCancellationRequested();
				BluetoothLEDevice candidate = null;
				bool matched = false;
				try
				{
					try
					{
						candidate = await BluetoothLEDevice.FromBluetoothAddressAsync(peer.Address, peer.AddressType).AsTask(timeout.Token);
						token.ThrowIfCancellationRequested();
						if ((object)candidate == null || !string.Equals(expectedId, candidate.DeviceId, StringComparison.Ordinal))
						{
							continue;
						}
						matched = true;
						attempt.Enter(DiagnosticPhase.Pairing);
						DeviceInformationPairing pairing = candidate.DeviceInformation.Pairing;
						if (!pairing.IsPaired || pairing.ProtectionLevel != DevicePairingProtectionLevel.EncryptionAndAuthentication)
						{
							break;
						}
						peers.SelectedItem = peer;
						await AttachAuthenticatedAsync(candidate, token, attempt, preferCached: true);
						candidate = null;
						selectedPeer = peer;
						selectedDeviceId = expectedId;
						diagnostics.Record(DiagnosticEvent.Connected);
						return;
					}
					catch (Exception ex) when (((Func<bool>)delegate
					{
						// Could not convert BlockContainer to single expression
						flag = !matched && !timeout.IsCancellationRequested;
						if (flag)
						{
							flag = ((ex is COMException || ex is ObjectDisposedException || ex is InvalidOperationException) ? true : false);
						}
						return flag;
					}).Invoke())
					{
						goto end_IL_010c;
					}
					end_IL_010c:;
				}
				finally
				{
					if ((object)candidate != null)
					{
						BestEffortLinkCleanup(candidate.Dispose);
					}
				}
			}
			if (!token.IsCancellationRequested)
			{
				RecordAttemptFailure(DiagnosticEvent.ConnectFailed, attempt);
				ShowStatus("전에 연결한 기기에 자동으로 연결하지 못했습니다. 기기를 확인한 뒤 ‘연결’을 누르세요.");
			}
		}
		catch (Exception error) when (!token.IsCancellationRequested)
		{
			RecordAttemptFailure(DiagnosticEvent.ConnectFailed, attempt, error);
			ShowStatus("자동 연결에 실패했습니다. 안드로이드 앱에서 수신 중인지 확인한 뒤 다시 연결하세요.");
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
		}
		finally
		{
			if (connectionIntent == intent && (object)command == null)
			{
				connectionIntent = null;
				intent.Dispose();
			}
			UpdateControls();
		}
	}

	private async Task ConnectAsync()
	{
		if (busy || closing || connectionIntent != null)
		{
			return;
		}
		object selectedItem = peers.SelectedItem;
		if (!(selectedItem is Peer peer))
		{
			return;
		}
		if (UseRfcomm)
		{
			if (peer.ClassicId is string id) await ConnectRfcommAsync(id);
			return;
		}
		CancellationTokenSource intent = (connectionIntent = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token));
		CancellationToken token = intent.Token;
		UpdateControls();
		diagnostics.Record(DiagnosticEvent.ConnectStarted);
		LinkAttempt attempt = new LinkAttempt();
		ShowStatus("선택한 기기에 연결하는 중입니다. 처음이면 두 화면의 페어링 알림을 확인하세요.");
		try
		{
			string knownId = (object.Equals(selectedPeer, peer) ? selectedDeviceId : null);
			using CancellationTokenSource opening = CancellationTokenSource.CreateLinkedTokenSource(token);
			opening.CancelAfter(TimeSpan.FromSeconds(20.0));
			BluetoothLEDevice bluetoothLEDevice = ((knownId == null) ? (await BluetoothLEDevice.FromBluetoothAddressAsync(peer.Address, peer.AddressType).AsTask(opening.Token)) : (await BluetoothLEDevice.FromIdAsync(knownId).AsTask(opening.Token)));
			BluetoothLEDevice bluetoothLEDevice2 = bluetoothLEDevice;
			BluetoothLEDevice candidate = bluetoothLEDevice2;
			if ((object)candidate == null)
			{
				throw new InvalidOperationException("선택한 기기에 연결할 수 없습니다. 다시 검색하세요.");
			}
			try
			{
				token.ThrowIfCancellationRequested();
				if (knownId != null && !string.Equals(knownId, candidate.DeviceId, StringComparison.Ordinal))
				{
					throw new PairingRequiredException("선택했던 기기의 Bluetooth 인증 정보를 확인하지 못했습니다. 다시 검색해 선택하세요.");
				}
				attempt.Enter(DiagnosticPhase.Pairing);
				DeviceInformationPairing pairing = candidate.DeviceInformation.Pairing;
				bool existingBond = pairing.IsPaired;
				if (!existingBond)
				{
					using CancellationTokenSource pairingTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
					pairingTimeout.CancelAfter(TimeSpan.FromSeconds(90.0));
					DevicePairingResult devicePairingResult = await pairing.PairAsync(DevicePairingProtectionLevel.EncryptionAndAuthentication).AsTask(pairingTimeout.Token);
					DevicePairingResultStatus devicePairingResultStatus = devicePairingResult.Status;
					if (devicePairingResultStatus != DevicePairingResultStatus.Paired && devicePairingResultStatus != DevicePairingResultStatus.AlreadyPaired)
					{
						throw new PairingRequiredException($"인증 페어링 실패: {devicePairingResult.Status}. 양쪽의 페어링 알림을 확인하세요.");
					}
					if (devicePairingResult.ProtectionLevelUsed != DevicePairingProtectionLevel.EncryptionAndAuthentication && candidate.DeviceInformation.Pairing.ProtectionLevel != DevicePairingProtectionLevel.EncryptionAndAuthentication)
					{
						throw new PairingRequiredException("이 블루투스 연결은 인증된 페어링을 지원하지 않거나 기존 연결이 약한 방식입니다. 양쪽에서 기존 페어링을 삭제한 뒤 다시 페어링하세요. 약한 방식으로 연결하지 않습니다.");
					}
				}
				else if (pairing.ProtectionLevel != DevicePairingProtectionLevel.EncryptionAndAuthentication)
				{
					throw new PairingRequiredException("이 블루투스 연결은 인증된 페어링을 지원하지 않거나 기존 연결이 약한 방식입니다. 양쪽에서 기존 페어링을 삭제한 뒤 다시 페어링하세요. 약한 방식으로 연결하지 않습니다.");
				}
				token.ThrowIfCancellationRequested();
				selectedPeer = peer;
				selectedDeviceId = candidate.DeviceId;
				await AttachAuthenticatedAsync(candidate, token, attempt, existingBond);
				candidate = null;
				TrySaveRememberedPeer(selectedDeviceId);
				diagnostics.Record(DiagnosticEvent.Connected);
			}
			finally
			{
				if ((object)candidate != null)
				{
					BestEffortLinkCleanup(candidate.Dispose);
				}
			}
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
		}
		catch (OperationCanceledException error)
		{
			RecordAttemptFailure(DiagnosticEvent.ConnectTimeout, attempt, error);
			ShowStatus("블루투스 연결 시간이 초과됐습니다. 안드로이드 앱을 열고 다시 연결하세요.");
		}
		catch (Exception ex2)
		{
			RecordAttemptFailure(DiagnosticEvent.ConnectFailed, attempt, ex2);
			ShowStatus(ex2.Message);
		}
		finally
		{
			if (connectionIntent == intent && (object)command == null)
			{
				connectionIntent = null;
				intent.Dispose();
			}
			UpdateControls();
		}
	}

	private static bool ShouldFallBackFromCache(Exception error, CancellationToken overall)
	{
		bool flag = !overall.IsCancellationRequested;
		if (flag)
		{
			bool flag2 = ((error is GattUnavailableException || error is OperationCanceledException) ? true : false);
			flag = flag2 || IsClosedLinkError(error);
		}
		return flag;
	}

	private async Task<(GattDeviceService Service, GattCharacteristic Target)> DiscoverGattLaneAsync(
		BluetoothLEDevice candidate, BluetoothCacheMode metadataMode, CancellationToken overall, LinkAttempt attempt,
		int? metadataBudgetMs = null)
	{
		attempt.CacheLane = ((metadataMode != BluetoothCacheMode.Cached) ? DiagnosticCacheLane.Uncached : DiagnosticCacheLane.Cached);
		using CancellationTokenSource metadataDeadline = CancellationTokenSource.CreateLinkedTokenSource(overall);
		if (metadataBudgetMs is int budget)
		{
			metadataDeadline.CancelAfter(budget);
		}
		CancellationToken metadata = metadataDeadline.Token;
		GattDeviceService pendingService = null;
		try
		{
			attempt.Enter(DiagnosticPhase.ServiceDiscovery);
			diagnostics.RecordConnectionStage(attempt.Stage, attempt.CacheLane);
			GattDeviceServicesResult services = await candidate.GetGattServicesForUuidAsync(ServiceUuid, metadataMode).AsTask(metadata);
			attempt.GattStatus = services.Status;
			if (attempt.GattStatus != GattCommunicationStatus.Success || services.Services.Count != 1)
			{
				attempt.ProtocolError = ReadOptionalProtocol(() => services.ProtocolError);
				foreach (GattDeviceService service in services.Services)
				{
					BestEffortLinkCleanup(service.Dispose);
				}
				CheckAuthorization(attempt.GattStatus.Value, attempt.ProtocolError, fromRead: false);
				throw new GattUnavailableException($"터치 수신 서비스를 열 수 없습니다: {attempt.GattStatus}. 안드로이드 앱에서 수신 중인지 확인하세요.");
			}
			pendingService = services.Services[0];
			metadata.ThrowIfCancellationRequested();
			attempt.Enter(DiagnosticPhase.CharacteristicDiscovery);
			diagnostics.RecordConnectionStage(attempt.Stage, attempt.CacheLane);
			GattCharacteristicsResult chars = await pendingService.GetCharacteristicsForUuidAsync(CommandUuid, metadataMode).AsTask(metadata);
			attempt.GattStatus = chars.Status;
			if (attempt.GattStatus != GattCommunicationStatus.Success || chars.Characteristics.Count != 1)
			{
				attempt.ProtocolError = ReadOptionalProtocol(() => chars.ProtocolError);
				CheckAuthorization(attempt.GattStatus.Value, attempt.ProtocolError, fromRead: false);
				throw new GattUnavailableException("기기의 인증용 블루투스 특성을 찾지 못했습니다. 안드로이드 앱 버전이 0.4 이상인지, 수신이 켜져 있는지 확인하세요.");
			}
			GattCharacteristic target = chars.Characteristics[0];
			if ((target.CharacteristicProperties & (GattCharacteristicProperties.Read | GattCharacteristicProperties.Write)) != (GattCharacteristicProperties.Read | GattCharacteristicProperties.Write))
			{
				throw new GattUnavailableException("안드로이드 앱과 Windows 앱의 프로토콜이 일치하지 않습니다.");
			}
			metadata.ThrowIfCancellationRequested();
			metadataDeadline.CancelAfter(-1);
			attempt.Enter(DiagnosticPhase.AuthenticationRead);
			diagnostics.RecordConnectionStage(attempt.Stage, attempt.CacheLane);
			target.ProtectionLevel = GattProtectionLevel.EncryptionAndAuthenticationRequired;
			GattReadResult gattReadResult = await target.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(overall);
			attempt.GattStatus = gattReadResult.Status;
			attempt.ProtocolError = gattReadResult.ProtocolError;
			CheckAuthorization(attempt.GattStatus.Value, attempt.ProtocolError, fromRead: true);
			string message;
			bool flag;
			if (attempt.GattStatus != GattCommunicationStatus.Success || gattReadResult.Value == null || gattReadResult.Value.Length != 16)
			{
				message = $"기기가 인증 확인에 응답하지 않았습니다: {attempt.GattStatus}.";
				GattCommunicationStatus? gattStatus = attempt.GattStatus;
				if (gattStatus.HasValue)
				{
					GattCommunicationStatus valueOrDefault = gattStatus.GetValueOrDefault();
					if ((uint)valueOrDefault <= 1u)
					{
						flag = true;
						goto IL_058e;
					}
				}
				flag = false;
				goto IL_058e;
			}
			overall.ThrowIfCancellationRequested();
			GattDeviceService item = pendingService;
			pendingService = null;
			return (Service: item, Target: target);
			IL_058e:
			bool flag2 = flag;
			if (!flag2)
			{
				bool flag3;
				switch (attempt.ProtocolError)
				{
				case 1:
				case 10:
				case 18:
					flag3 = true;
					break;
				default:
					flag3 = false;
					break;
				}
				flag2 = flag3;
			}
			if (flag2)
			{
				throw new GattUnavailableException(message);
			}
			throw new InvalidOperationException(message);
		}
		finally
		{
			if ((object)pendingService != null)
			{
				BestEffortLinkCleanup(pendingService.Dispose);
			}
		}
	}

	private async Task AttachAuthenticatedAsync(
		BluetoothLEDevice candidate, CancellationToken cancellationToken, LinkAttempt attempt, bool preferCached,
		int cachedMetadataBudgetMs = 3000)
	{
		using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		deadline.CancelAfter(TimeSpan.FromSeconds(15.0));
		CancellationToken token = deadline.Token;
		GattDeviceService pendingService = null;
		try
		{
			GattCharacteristic target;
			if (!preferCached)
			{
				(pendingService, target) = await DiscoverGattLaneAsync(candidate, BluetoothCacheMode.Uncached, token, attempt);
			}
			else
			{
				try
				{
					(pendingService, target) = await DiscoverGattLaneAsync(
						candidate, BluetoothCacheMode.Cached, token, attempt, cachedMetadataBudgetMs);
				}
				catch (Exception error) when (ShouldFallBackFromCache(error, token))
				{
					RecordAttemptFailure(DiagnosticEvent.CacheFallback, attempt, error);
					token.ThrowIfCancellationRequested();
					(pendingService, target) = await DiscoverGattLaneAsync(candidate, BluetoothCacheMode.Uncached, token, attempt);
				}
			}
			token.ThrowIfCancellationRequested();
			attempt.Enter(DiagnosticPhase.Attach);
			LinkState identity = new LinkState();
			TypedEventHandler<BluetoothLEDevice, object> value = delegate
			{
				OnConnectionChanged(candidate, identity);
			};
			candidate.ConnectionStatusChanged += value;
			GattSession session;
			try
			{
				session = pendingService.Session;
				session.MaintainConnection = true;
			}
			catch
			{
				BestEffortLinkCleanup(delegate
				{
					candidate.ConnectionStatusChanged -= value;
				});
				throw;
			}
			InvalidateGestures();
			device = candidate;
			service = pendingService;
			pendingService = null;
			command = target;
			linkIdentity = identity;
			onLinkStatusChanged = value;
			TryObserveSession(session, identity);
			FinishAttachment();
		}
		finally
		{
			if ((object)pendingService != null)
			{
				BestEffortLinkCleanup(pendingService.Dispose);
			}
		}
	}

	private void FinishAttachment()
	{
		sessionCanRecover = true;
		tray.Text = $"{AppInfo.Name} (연결됨)";
		bool reconnected = shortcutRecovery != null;
		if (reconnected)
		{
			// Pending WM_HOTKEY messages from the old link must keep their old IDs.
			UnregisterAllHotkeys();
		}
		List<string> failures = RegisterAllHotkeys(bindings);
		string readyMessage = reconnected
			? "다시 연결했습니다. 동작을 실행하려면 단축키를 다시 누르세요."
			: "연결됨. 다른 앱을 사용하면서 설정한 단축키를 누르세요.";
		if (failures.Count != 0)
		{
			readyMessage = "연결됨. 등록에 실패한 단축키: " + SummarizeConflicts(failures);
		}
		else if (bindings.Length == 0)
		{
			readyMessage = "연결됨. 단축키 설정에서 원하는 단축키를 추가하세요.";
		}
		else if (!bindings.Any(b => b.IsDispatchable))
		{
			readyMessage = "연결됨. 단축키 설정에서 이전 탭의 좌표 또는 새 동작을 지정하세요.";
		}
		ShowStatus(readyMessage);
	}

	private static void CheckAuthorization(GattCommunicationStatus status, byte? protocolError, bool fromRead)
	{
		if (protocolError == 8 || (fromRead && protocolError == 128))
		{
			throw new PhoneApprovalException();
		}
		bool flag = status == GattCommunicationStatus.AccessDenied;
		if (!flag)
		{
			bool flag2;
			switch (protocolError)
			{
			case 5:
			case 15:
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = flag2;
		}
		if (flag)
		{
			throw new PairingRequiredException("인증된 블루투스 접근이 거절됐습니다. 안드로이드 앱에서 이 PC를 신뢰한 뒤 수신 중인지 확인하세요. 이전 버전의 페어링은 양쪽에서 삭제 후 다시 페어링해야 할 수 있습니다.");
		}
	}

	private void SubmitGesture(Binding binding)
	{
		if (!binding.IsDispatchable || closing || editing)
		{
			return;
		}
		if (shortcutRecovery != null)
		{
			diagnostics.Record(DiagnosticEvent.HotkeyIgnoredDuringReconnect);
			return;
		}
		if (connectionIntent is not { } intent || !sessionCanRecover)
		{
			diagnostics.Record(DiagnosticEvent.HotkeyIgnoredWithoutConnection);
			return;
		}
		if (!HasCommandLink)
		{
			diagnostics.Record(DiagnosticEvent.HotkeyTriggeredReconnect);
			_ = RecoverOnShortcutAsync(intent);
			return;
		}

		bool queued = gestureQueue.Enqueue(binding, Environment.TickCount64, out int expiredCount);
		diagnostics.RecordGestureCount(DiagnosticEvent.GestureExpiredInQueue, expiredCount);
		if (!queued)
		{
			diagnostics.Record(DiagnosticEvent.QueueFull);
			ShowStatus("입력이 너무 빨라 새 단축키 하나를 건너뛰었습니다.");
			return;
		}
		diagnostics.Record(DiagnosticEvent.GestureQueued);
		StartGesturePump();
	}

	private void StartGesturePump()
	{
		if (gesturePump != null || gestureQueue.Count == 0 || closing || editing || shortcutRecovery != null)
		{
			return;
		}
		if (!HasCommandLink)
		{
			return;
		}
		CancellationTokenSource cancellationTokenSource = connectionIntent;
		if (cancellationTokenSource != null)
		{
			LinkState identity = linkIdentity;
			if (identity != null)
			{
				_ = DrainGesturesAsync(cancellationTokenSource, identity, gesturePump = CancellationTokenSource.CreateLinkedTokenSource(cancellationTokenSource.Token));
			}
		}
	}

	private void InvalidateGestures()
	{
		diagnostics.RecordGestureCount(DiagnosticEvent.GestureQueueCleared, gestureQueue.Clear());
		gesturePump?.Cancel();
	}

	private async Task DrainGesturesAsync(CancellationTokenSource intent, LinkState identity, CancellationTokenSource scope)
	{
		_ = 1;
		try
		{
			CancellationToken token = scope.Token;
			while (!token.IsCancellationRequested && IsCurrentLink(intent, identity) && !editing && gestureQueue.Count != 0)
			{
				long tickCount = Environment.TickCount64;
				if (nextGestureAt > tickCount)
				{
					await Task.Delay(TimeSpan.FromMilliseconds(nextGestureAt - tickCount), token);
				}
				if (!IsCurrentLink(intent, identity) || editing || token.IsCancellationRequested)
				{
					break;
				}
				bool found = gestureQueue.TryTake(Environment.TickCount64, out var entry, out int expiredCount);
				diagnostics.RecordGestureCount(DiagnosticEvent.GestureExpiredInQueue, expiredCount);
				if (!found)
				{
					break;
				}
				if (command is { } target)
				{
					await SendCommandAsync(entry, target, intent, identity, token);
				}
				else if (rfcommLink is { } classic)
				{
					await SendRfcommCommandAsync(entry, classic, intent, identity, token);
				}
				if (IsCurrentLink(intent, identity))
				{
					nextGestureAt = Environment.TickCount64 + LiveGestureQueue<Binding>.PacingMs;
				}
			}
		}
		catch (OperationCanceledException) when (scope.IsCancellationRequested)
		{
		}
		finally
		{
			bool num = gesturePump == scope;
			if (num)
			{
				gesturePump = null;
			}
			scope.Dispose();
			if (num)
			{
				StartGesturePump();
			}
		}
	}

	private bool IsGestureExpired(LiveGestureQueue<Binding>.Entry entry, DiagnosticEvent code)
	{
		if (!entry.IsExpired(Environment.TickCount64))
		{
			return false;
		}
		diagnostics.Record(code);
		return true;
	}

	private async Task SendCommandAsync(LiveGestureQueue<Binding>.Entry entry, GattCharacteristic target, CancellationTokenSource intent, LinkState identity, CancellationToken pumpToken)
	{
		if (IsGestureExpired(entry, DiagnosticEvent.GestureExpiredBeforeRead) || pumpToken.IsCancellationRequested)
		{
			return;
		}
		Binding binding = entry.Value;
		using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(pumpToken);
		deadline.CancelAfter(TimeSpan.FromSeconds(8.0));
		CancellationToken token = deadline.Token;
		LinkAttempt attempt = new LinkAttempt();
		attempt.Enter(DiagnosticPhase.GestureRead);
		bool writing = false;
		try
		{
			if (!CanSendOnLink(identity))
			{
				return;
			}
			GattReadResult gattReadResult = await target.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(token);
			if (!IsCurrent(target, intent, identity) || editing || pumpToken.IsCancellationRequested)
			{
				return;
			}
			attempt.GattStatus = gattReadResult.Status;
			if (attempt.GattStatus == GattCommunicationStatus.Unreachable)
			{
				attempt.ProtocolError = ReadOptionalProtocol(() => gattReadResult.ProtocolError);
				RecordAttemptFailure(DiagnosticEvent.ReadFailed, attempt);
				HandleConnectionLoss(identity, reconnect: true);
				return;
			}
			attempt.ProtocolError = gattReadResult.ProtocolError;
			CheckAuthorization(attempt.GattStatus.Value, attempt.ProtocolError, fromRead: true);
			if (gattReadResult.Status != GattCommunicationStatus.Success || gattReadResult.Value == null || gattReadResult.Value.Length != 16)
			{
				throw new InvalidOperationException($"기기가 연결 확인에 응답하지 않았습니다: {gattReadResult.Status}.");
			}
			if (IsGestureExpired(entry, DiagnosticEvent.GestureExpiredAfterRead))
			{
				return;
			}
			using DataReader reader = DataReader.FromBuffer(gattReadResult.Value);
			byte[] array = new byte[16];
			reader.ReadBytes(array);
			(int, int) effectivePosition = binding.EffectivePosition;
			byte[] value = TouchProtocol.Frame(array, binding.WireAction, Bindings.ToWireAxis(effectivePosition.Item1), Bindings.ToWireAxis(effectivePosition.Item2));
			using DataWriter writer = new DataWriter();
			writer.WriteBytes(value);
			token.ThrowIfCancellationRequested();
			if (!CanSendOnLink(identity))
			{
				return;
			}
			writing = true;
			attempt.Enter(DiagnosticPhase.GestureWrite);
			GattWriteResult gattWriteResult = await target.WriteValueWithResultAsync(writer.DetachBuffer(), GattWriteOption.WriteWithResponse).AsTask(token);
			if (!IsCurrent(target, intent, identity) || editing || pumpToken.IsCancellationRequested)
			{
				return;
			}
			attempt.GattStatus = gattWriteResult.Status;
			if (attempt.GattStatus == GattCommunicationStatus.Unreachable)
			{
				attempt.ProtocolError = ReadOptionalProtocol(() => gattWriteResult.ProtocolError);
				RecordAttemptFailure(DiagnosticEvent.WriteFailed, attempt);
				HandleConnectionLoss(identity);
				return;
			}
			attempt.ProtocolError = gattWriteResult.ProtocolError;
			CheckAuthorization(attempt.GattStatus.Value, attempt.ProtocolError, fromRead: false);
			string text = ((gattWriteResult.Status == GattCommunicationStatus.Success) ? $"[{binding.Shortcut.Label}  {binding.ActionLabel}] 제스쳐 요청을 받았습니다." : (attempt.ProtocolError switch
			{
				129 => "기기가 앞선 입력을 처리 중입니다. 이번 입력은 실행되지 않았습니다. 연결은 유지됩니다.",
				128 => "기기가 제스처를 적용하지 못했습니다. 잠금 상태와 화면 크기·회전, 지정 좌표를 확인하세요. 연결은 유지됩니다.",
				_ => $"제스처 요청을 적용하지 못했습니다: {gattWriteResult.Status}. 자동 재전송하지 않습니다.",
			}));
			string text2 = text;
			if (attempt.GattStatus == GattCommunicationStatus.Success)
			{
				diagnostics.Record(DiagnosticEvent.CommandAccepted);
			}
			else
			{
				RecordAttemptFailure(DiagnosticEvent.CommandRejected, attempt);
			}
			ShowStatus(text2);
		}
		catch (Exception ex) when (((ex is PhoneApprovalException || ex is PairingRequiredException) ? 1 : 0) != 0)
		{
			if (IsCurrent(target, intent, identity) && !editing && !pumpToken.IsCancellationRequested)
			{
				RecordAttemptFailure(writing ? DiagnosticEvent.WriteFailed : DiagnosticEvent.ReadFailed, attempt, ex);
				Disconnect();
				ShowStatus(ex.Message);
			}
		}
		catch (OperationCanceledException error)
		{
			if (IsCurrent(target, intent, identity) && !editing && !pumpToken.IsCancellationRequested)
			{
				RecordAttemptFailure(writing ? DiagnosticEvent.WriteTimeout : DiagnosticEvent.ReadTimeout, attempt, error);
				ShowStatus("제스처 결과를 확인하지 못했습니다. 자동 재전송하지 않습니다.");
			}
		}
		catch (Exception error2) when (IsClosedLinkError(error2))
		{
			if (IsCurrent(target, intent, identity))
			{
				RecordAttemptFailure(writing ? DiagnosticEvent.WriteDisposed : DiagnosticEvent.ReadDisposed, attempt, error2);
				HandleConnectionLoss(identity, reconnect: !writing && !editing && !pumpToken.IsCancellationRequested);
			}
		}
		catch (Exception ex2)
		{
			if (IsCurrent(target, intent, identity) && !editing && !pumpToken.IsCancellationRequested)
			{
				RecordAttemptFailure(writing ? DiagnosticEvent.WriteFailed : DiagnosticEvent.ReadFailed, attempt, ex2);
				ShowStatus(ex2.Message);
			}
		}
	}

	private static bool IsClosedLinkError(Exception error)
	{
		if (error is ObjectDisposedException || (error is COMException && error.HResult == -2147483629))
		{
			return true;
		}
		return false;
	}

	private bool IsCurrent(GattCharacteristic target, CancellationTokenSource intent, LinkState identity)
	{
		if (!closing && identity == linkIdentity && (object)target == command)
		{
			return intent == connectionIntent;
		}
		return false;
	}

	private void OnConnectionChanged(BluetoothLEDevice sender, LinkState identity)
	{
		BluetoothConnectionStatus connectionStatus;
		try
		{
			connectionStatus = sender.ConnectionStatus;
		}
		catch (Exception error) when (IsClosedLinkError(error))
		{
			connectionStatus = BluetoothConnectionStatus.Disconnected;
		}
		if (connectionStatus == BluetoothConnectionStatus.Disconnected)
		{
			identity.WasDisconnected = true;
		}
		try
		{
			BeginInvoke(delegate
			{
				if (closing || identity != linkIdentity || (object)sender != device)
				{
					return;
				}
				diagnostics.RecordConnectionStatus(connectionStatus);
				if (connectionStatus == BluetoothConnectionStatus.Disconnected)
				{
					HandleConnectionLoss(identity);
				}
			});
		}
		catch (InvalidOperationException)
		{
		}
	}

	private void TryObserveSession(GattSession session, LinkState identity)
	{
		TypedEventHandler<GattSession, GattSessionStatusChangedEventArgs> value = delegate(GattSession sender, GattSessionStatusChangedEventArgs args)
		{
			try
			{
				GattSessionStatus status = args.Status;
				BluetoothError error = args.Error;
				if (status == GattSessionStatus.Closed)
				{
					identity.WasDisconnected = true;
				}
				BeginInvoke(delegate
				{
					if (closing || identity != linkIdentity || (object)session != observedSession)
					{
						return;
					}
					try
					{
						diagnostics.RecordSessionStatus(status, error);
						if (status == GattSessionStatus.Closed)
						{
							HandleConnectionLoss(identity);
						}
					}
					catch (Exception)
					{
					}
				});
			}
			catch (Exception)
			{
			}
		};
		try
		{
			session.SessionStatusChanged += value;
			observedSession = session;
			onSessionStatusChanged = value;
		}
		catch (Exception)
		{
		}
	}

	private bool CanSendOnLink(LinkState identity)
	{
		if (!identity.WasDisconnected && device?.ConnectionStatus == BluetoothConnectionStatus.Connected)
		{
			return true;
		}
		HandleConnectionLoss(identity, reconnect: true);
		return false;
	}

	private void HandleConnectionLoss(LinkState identity, bool reconnect = false)
	{
		if (closing || identity != linkIdentity || !HasCommandLink)
		{
			return;
		}
		CancellationTokenSource cancellationTokenSource = connectionIntent;
		if (cancellationTokenSource == null)
		{
			return;
		}
		diagnostics.Record(DiagnosticEvent.Disconnected);
		if (!sessionCanRecover || selectedDeviceId == null)
		{
			Disconnect();
			ShowStatus("기기와의 연결이 끊겼습니다. 다시 검색하고 연결하세요.");
			return;
		}
		CloseLink(keepHotkeys: true);
		tray.Text = $"{AppInfo.Name} (단축키 입력 대기)";
		ShowStatus("연결이 끊겼습니다. 단축키를 누르면 같은 기기에 다시 연결합니다.");
		UpdateControls();
		if (reconnect)
		{
			_ = RecoverOnShortcutAsync(cancellationTokenSource);
		}
	}

	private async Task<Peer[]> ScanFreshRecoveryPeersAsync(CancellationToken token)
	{
		object gate = new object();
		Dictionary<(ulong Address, BluetoothAddressType Type), Peer> fresh = new Dictionary<(ulong, BluetoothAddressType), Peer>();
		TaskCompletionSource<BluetoothError> stopped = new TaskCompletionSource<BluetoothError>(TaskCreationOptions.RunContinuationsAsynchronously);
		BluetoothLEAdvertisementWatcher watcher = new BluetoothLEAdvertisementWatcher
		{
			ScanningMode = BluetoothLEScanningMode.Active
		};
		watcher.AdvertisementFilter.Advertisement.ServiceUuids.Add(ServiceUuid);
		try
		{
			token.ThrowIfCancellationRequested();
			watcher.Received += OnAdvertisement;
			watcher.Stopped += OnStopped;
			watcher.Start();
			await Task.WhenAny(Task.Delay(RecoveryWindow.ScanBudgetMs, token), stopped.Task);
			token.ThrowIfCancellationRequested();
			if (stopped.Task.IsCompletedSuccessfully && stopped.Task.Result != BluetoothError.Success)
			{
				throw new InvalidOperationException($"기기 재검색 실패: {stopped.Task.Result}.");
			}
			Peer last = selectedPeer;
			lock (gate)
			{
				return fresh.Values.OrderByDescending((Peer p) => (object)last != null && p.Address == last.Address && p.AddressType == last.AddressType).ToArray();
			}
		}
		finally
		{
			try
			{
				if (watcher.Status == BluetoothLEAdvertisementWatcherStatus.Started)
				{
					watcher.Stop();
				}
			}
			catch (Exception ex) when (((ex is COMException || ex is InvalidOperationException) ? 1 : 0) != 0)
			{
			}
			try
			{
				watcher.Received -= OnAdvertisement;
			}
			catch (Exception ex2) when (((ex2 is COMException || ex2 is InvalidOperationException) ? 1 : 0) != 0)
			{
			}
			try
			{
				watcher.Stopped -= OnStopped;
			}
			catch (Exception ex3) when (((ex3 is COMException || ex3 is InvalidOperationException) ? 1 : 0) != 0)
			{
			}
		}
		void OnAdvertisement(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
		{
			try
			{
				Peer peer = new Peer(args.BluetoothAddress, args.BluetoothAddressType, "");
				lock (gate)
				{
					if (fresh.Count < 32)
					{
						fresh.TryAdd((peer.Address, peer.AddressType), peer);
					}
				}
			}
			catch (Exception ex4) when (((ex4 is COMException || ex4 is InvalidOperationException) ? 1 : 0) != 0)
			{
			}
		}
		void OnStopped(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementWatcherStoppedEventArgs args)
		{
			stopped.TrySetResult(args.Error);
		}
	}

	private static async Task<(BluetoothLEDevice Device, Peer FreshPeer)?> ResolveFreshRecoveryDeviceAsync(Peer[] peers, string expectedId, CancellationToken token)
	{
		bool flag = default(bool);
		foreach (Peer peer in peers)
		{
			token.ThrowIfCancellationRequested();
			using CancellationTokenSource probe = CancellationTokenSource.CreateLinkedTokenSource(token);
			probe.CancelAfter(RecoveryWindow.AddressProbeBudgetMs);
			BluetoothLEDevice candidate = null;
			try
			{
				candidate = await BluetoothLEDevice.FromBluetoothAddressAsync(peer.Address, peer.AddressType).AsTask(probe.Token);
				token.ThrowIfCancellationRequested();
				if ((object)candidate != null && string.Equals(candidate.DeviceId, expectedId, StringComparison.Ordinal))
				{
					BluetoothLEDevice item = candidate;
					candidate = null;
					return (item, peer);
				}
			}
			catch (Exception ex) when (((Func<bool>)delegate
			{
				// Could not convert BlockContainer to single expression
				flag = !token.IsCancellationRequested;
				if (flag)
				{
					flag = ((ex is OperationCanceledException || ex is COMException || ex is InvalidOperationException) ? true : false);
				}
				return flag;
			}).Invoke())
			{
			}
			finally
			{
				if ((object)candidate != null)
				{
					BestEffortLinkCleanup(candidate.Dispose);
				}
			}
		}
		return null;
	}

	private async Task AttachRecoveryPeerAsync(
		BluetoothLEDevice? candidate, string expectedId, CancellationToken token, LinkAttempt attempt, bool preferCached)
	{
		if (candidate is null)
		{
			throw new IOException("전에 인증한 기기를 다시 열 수 없습니다.");
		}
		try
		{
			token.ThrowIfCancellationRequested();
			if (!string.Equals(candidate.DeviceId, expectedId, StringComparison.Ordinal))
			{
				throw new IOException("선택한 기기의 ID가 전에 인증한 기기의 ID와 일치하지 않습니다.");
			}
			attempt.Enter(DiagnosticPhase.Pairing);
			DeviceInformationPairing pairing = candidate.DeviceInformation.Pairing;
			if (!pairing.IsPaired || pairing.ProtectionLevel != PairingProtection)
			{
				throw new PairingRequiredException("기존 인증 페어링을 찾지 못했습니다. 직접 다시 연결하세요.");
			}
			await AttachAuthenticatedAsync(candidate, token, attempt, preferCached, RecoveryWindow.CachedMetadataBudgetMs);
		}
		catch
		{
			if (ReferenceEquals(device, candidate))
			{
				CloseLink(keepHotkeys: true);
			}
			else
			{
				BestEffortLinkCleanup(candidate.Dispose);
			}
			throw;
		}
	}

	private static bool CanRetryRecoveryByScan(Exception error, LinkAttempt attempt)
	{
		if (attempt.Stage == DiagnosticPhase.Attach)
		{
			return false;
		}
		if (error is OperationCanceledException or TimeoutException || IsClosedLinkError(error))
		{
			return true;
		}
		if (attempt.Stage == DiagnosticPhase.OpenConfirmedDevice)
		{
			const int deviceNotConnected = unchecked((int)0x8007048F);
			const int deviceNotFound = unchecked((int)0x80070490);
			return error is IOException || error.HResult is deviceNotConnected or deviceNotFound;
		}
		return error is GattUnavailableException &&
			(attempt.GattStatus == GattCommunicationStatus.Unreachable ||
			 attempt.ProtocolError is 0x01 or 0x0A or 0x12 ||
			 (attempt.GattStatus == GattCommunicationStatus.Success &&
			  attempt.Stage is DiagnosticPhase.ServiceDiscovery or DiagnosticPhase.CharacteristicDiscovery));
	}

	private async Task ReconnectToConfirmedPeerAsync(string id, CancellationToken cancellation, LinkAttempt attempt)
	{
		using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
		deadline.CancelAfter(RecoveryWindow.ConnectionBudgetMs);
		CancellationToken token = deadline.Token;

		if (UseRfcomm)
		{
			await AttachRfcommAsync(id, token, attempt);
			return;
		}

		using (var direct = CancellationTokenSource.CreateLinkedTokenSource(token))
		{
			direct.CancelAfter(RecoveryWindow.ConfirmedDeviceBudgetMs);
			attempt.Enter(DiagnosticPhase.OpenConfirmedDevice);
			diagnostics.Record(DiagnosticEvent.OpenConfirmedDevice);
			try
			{
				direct.Token.ThrowIfCancellationRequested();
				var candidate = await BluetoothLEDevice.FromIdAsync(id).AsTask(direct.Token);
				await AttachRecoveryPeerAsync(candidate, id, direct.Token, attempt, preferCached: true);
				return;
			}
			catch (Exception error) when (!token.IsCancellationRequested && CanRetryRecoveryByScan(error, attempt))
			{
				RecordAttemptFailure(DiagnosticEvent.ConfirmedDeviceFallback, attempt, error);
			}
		}

		token.ThrowIfCancellationRequested();
		ShowStatus("전에 인증한 기기를 주변에서 다시 검색하는 중입니다.");
		attempt.CacheLane = null;
		attempt.Enter(DiagnosticPhase.RecoveryScan);
		var peers = await ScanFreshRecoveryPeersAsync(token);
		diagnostics.RecordRecoveryScan(peers.Length);
		if (peers.Length == 0)
		{
			throw new IOException("전에 인증한 기기가 새 검색 결과에 없습니다.");
		}
		attempt.Enter(DiagnosticPhase.Open);
		var match = await ResolveFreshRecoveryDeviceAsync(peers, id, token)
			?? throw new IOException("새 검색에서 전에 인증한 기기를 확인할 수 없습니다.");
		await AttachRecoveryPeerAsync(match.Device, id, token, attempt, preferCached: false);
		selectedPeer = match.FreshPeer;
	}

	private async Task RecoverOnShortcutAsync(CancellationTokenSource intent)
	{
		if (closing || editing || !sessionCanRecover || HasCommandLink || connectionIntent != intent || shortcutRecovery != null)
		{
			return;
		}
		string id = selectedDeviceId;
		if (id == null)
		{
			return;
		}
		using CancellationTokenSource scope = CancellationTokenSource.CreateLinkedTokenSource(intent.Token);
		shortcutRecovery = scope;
		CancellationToken token = scope.Token;
		diagnostics.Record(DiagnosticEvent.ReconnectStarted);
		tray.Text = $"{AppInfo.Name} (같은 기기에 재연결 중)";
		ShowStatus("전에 인증한 기기에 다시 연결하는 중입니다.");
		UpdateControls();
		LinkAttempt attempt = new LinkAttempt();
		try
		{
			try
			{
				await ReconnectToConfirmedPeerAsync(id, token, attempt);
			}
			catch (GattUnavailableException error) when (!token.IsCancellationRequested &&
				attempt.GattStatus == GattCommunicationStatus.Unreachable)
			{
				RecordAttemptFailure(DiagnosticEvent.ReconnectRetryScheduled, attempt, error);
				ShowStatus("기기와 통신할 수 없습니다. 1초 뒤 한 번 더 연결합니다.");
				await Task.Delay(RecoveryWindow.UnreachableRetryDelayMs, token);
				token.ThrowIfCancellationRequested();

				attempt = new LinkAttempt();
				diagnostics.Record(DiagnosticEvent.ReconnectRetryStarted);
				ShowStatus("전에 인증한 기기에 한 번 더 연결하는 중입니다.");
				await ReconnectToConfirmedPeerAsync(id, token, attempt);
			}
			if (connectionIntent == intent && HasCommandLink)
			{
				diagnostics.Record(DiagnosticEvent.Reconnected);
			}
		}
		catch (Exception ex) when (((ex is PhoneApprovalException || ex is PairingRequiredException) ? 1 : 0) != 0)
		{
			if (!closing && !editing && !token.IsCancellationRequested && connectionIntent == intent)
			{
				RecordAttemptFailure(DiagnosticEvent.ReconnectFailed, attempt, ex);
				Disconnect();
				ShowStatus(ex.Message);
			}
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
		}
		catch (Exception error)
		{
			if (!closing && !editing && connectionIntent == intent)
			{
				RecordAttemptFailure(DiagnosticEvent.ReconnectFailed, attempt, error);
			}
		}
		finally
		{
			if (shortcutRecovery == scope)
			{
				shortcutRecovery = null;
				if (!closing && !editing && connectionIntent == intent && !HasCommandLink)
				{
					tray.Text = $"{AppInfo.Name} (단축키 입력 대기)";
					ShowStatus("다시 연결하지 못했거나 연결이 끊겼습니다. 기기의 수신 상태를 확인한 뒤 단축키를 다시 누르세요.");
				}
				UpdateControls();
			}
		}
	}

	private void Disconnect()
	{
		CancellationTokenSource? cancellationTokenSource = connectionIntent;
		if (cancellationTokenSource != null)
		{
			diagnostics.Record(DiagnosticEvent.Disconnected);
		}
		connectionIntent = null;
		sessionCanRecover = false;
		CancellationTokenSource? cancellationTokenSource2 = shortcutRecovery;
		shortcutRecovery = null;
		cancellationTokenSource2?.Cancel();
		cancellationTokenSource?.Cancel();
		cancellationTokenSource?.Dispose();
		CloseLink();
		if (!closing)
		{
			tray.Text = $"{AppInfo.Name} (이 세션에서 다시 연결 필요)";
		}
		UpdateControls();
	}

	private static void BestEffortLinkCleanup(Action cleanup)
	{
		try
		{
			cleanup();
		}
		catch (Exception ex) when (((ex is COMException || ex is ObjectDisposedException) ? 1 : 0) != 0)
		{
		}
	}

	private void CloseLink(bool keepHotkeys = false)
	{
		linkIdentity = null;
		command = null;
		rfcommMonitor.Stop();
		var previousRfcomm = rfcommLink;
		rfcommLink = null;
		BluetoothLEDevice oldDevice = device;
		GattDeviceService oldService = service;
		TypedEventHandler<BluetoothLEDevice, object> handler = onLinkStatusChanged;
		GattSession gattSession = observedSession;
		TypedEventHandler<GattSession, GattSessionStatusChangedEventArgs> typedEventHandler = onSessionStatusChanged;
		observedSession = null;
		onSessionStatusChanged = null;
		device = null;
		service = null;
		onLinkStatusChanged = null;
		InvalidateGestures();
		if (previousRfcomm != null) BestEffortLinkCleanup(previousRfcomm.Dispose);
		if (!keepHotkeys)
		{
			UnregisterAllHotkeys();
		}
		if ((object)oldDevice != null && handler != null)
		{
			BestEffortLinkCleanup(delegate
			{
				oldDevice.ConnectionStatusChanged -= handler;
			});
		}
		if ((object)gattSession != null && typedEventHandler != null)
		{
			try
			{
				gattSession.SessionStatusChanged -= typedEventHandler;
			}
			catch (Exception)
			{
			}
		}
		if ((object)oldService != null)
		{
			BestEffortLinkCleanup(delegate
			{
				oldService.Session.MaintainConnection = false;
			});
			BestEffortLinkCleanup(oldService.Dispose);
		}
		if ((object)oldDevice != null)
		{
			BestEffortLinkCleanup(oldDevice.Dispose);
		}
	}

	protected override void WndProc(ref Message m)
	{
		if (m.Msg == 786) // WM_HOTKEY
		{
			diagnostics.Record(DiagnosticEvent.HotkeyReceived);
			if (editing)
			{
				diagnostics.Record(DiagnosticEvent.HotkeyIgnoredWhileEditing);
			}
			else
			{
				int key = ((IntPtr)m.WParam).ToInt32();
				long num = ((IntPtr)m.LParam).ToInt64();
				if (registered.TryGetValue(key, out var value) && ((int)num & 0xF) == (int)value.Shortcut.Modifiers && ((int)(num >> 16) & 0xFFFF) == (int)value.Shortcut.Key)
				{
					SubmitGesture(value);
					return;
				}
				diagnostics.Record(DiagnosticEvent.HotkeyIgnoredStaleRegistration);
			}
		}
		base.WndProc(ref m);
	}

	protected override void OnFormClosing(FormClosingEventArgs e)
	{
		if (!exiting && e.CloseReason == CloseReason.UserClosing)
		{
			e.Cancel = true;
			Hide();
		}
		else
		{
			base.OnFormClosing(e);
		}
	}

	protected override void OnFormClosed(FormClosedEventArgs e)
	{
		closing = true;
		lifetime.Cancel();
		lifetime.Dispose();
		Disconnect();
		tray.Visible = false;
		tray.Dispose();
		trayMenu.Dispose();
		base.OnFormClosed(e);
	}

	protected override void Dispose(bool disposing)
	{
		base.Dispose(disposing);
		if (disposing)
		{
			rfcommMonitor.Dispose();
			brandedIcon?.Dispose();
		}
	}

	[DllImport("user32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

	[DllImport("user32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool UnregisterHotKey(nint hWnd, int id);
}
