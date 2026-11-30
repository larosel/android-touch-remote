using System;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace AndroidTouchRemote;

internal sealed partial class TouchForm
{
    private const string BlePairHint = "기기를 선택한 후 ‘연결’을 누르면 Windows가 페어링 상태를 확인합니다.";
    private const string ClassicPairHint = "Windows와 안드로이드의 블루투스 설정에서 먼저 페어링하고, 안드로이드 앱에서 RFCOMM 수신을 시작하세요.";
    private static readonly string ConnectionModePath = Path.Combine(SettingsDirectory, "transport");
    private static readonly string RememberedClassicPeerPath = Path.Combine(SettingsDirectory, "confirmed-rfcomm-peer.id");

    private readonly ComboBox transportPicker = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210, AccessibleName = "연결 방식" };
    private readonly System.Windows.Forms.Timer rfcommMonitor = new() { Interval = 600 };
    private RfcommConnection? rfcommLink;
    private bool UseRfcomm => transportPicker.SelectedIndex == 1;
    private bool HasCommandLink => command != null || rfcommLink != null;

    private void InitializeTransportPicker()
    {
        transportPicker.Items.AddRange(new object[] { "BLE", "Bluetooth Classic (RFCOMM)" });
        transportPicker.SelectedIndex = ReadStoredSetting(ConnectionModePath) == "rfcomm" ? 1 : 0;
        pairHint.Text = UseRfcomm ? ClassicPairHint : BlePairHint;
        var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        row.Controls.Add(new Label { Text = "연결 방식", AutoSize = true, Anchor = AnchorStyles.Left });
        row.Controls.Add(transportPicker);
        mainContent.Controls.Add(row, 0, 4);
        mainContent.SetColumnSpan(row, 2);
        transportPicker.SelectedIndexChanged += async (_, _) =>
        {
            bool saved = TrySaveSetting(ConnectionModePath, UseRfcomm ? "rfcomm" : null);
            selectedPeer = null;
            selectedDeviceId = null;
            firstSearchAttempted = true;
            pairHint.Text = UseRfcomm ? ClassicPairHint : BlePairHint;
            await ScanAsync();
            if (!saved && !closing) ShowStatus("연결 방식 설정을 저장하지 못했습니다.");
        };
        rfcommMonitor.Tick += (_, _) =>
        {
            if (gesturePump == null && linkIdentity is { } identity && rfcommLink?.IsClosed() == true)
                HandleConnectionLoss(identity);
        };
    }

    private async Task ScanRfcommAsync(bool restore)
    {
        string? remembered = restore ? ReadStoredSetting(RememberedClassicPeerPath) : null;
        busy = true;
        peers.Items.Clear();
        UpdateControls();
        ShowStatus("Windows에 페어링된 Bluetooth Classic 기기를 찾는 중입니다.");
        Peer? previous = null;
        try
        {
            var devices = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true))
                .AsTask(lifetime.Token);
            if (closing) return;
            var items = devices.OrderBy(info => info.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(info => new Peer(0, BluetoothAddressType.Unspecified, info.Name, info.Id)).ToArray();
            peers.Items.AddRange(items);
            previous = items.FirstOrDefault(item => item.ClassicId == remembered);
            if (items.Length > 0) peers.SelectedItem = previous ?? items[0];
            ShowStatus(items.Length == 0 ? ClassicPairHint : "페어링된 기기를 확인한 뒤 ‘연결’을 누르세요.");
        }
        catch (OperationCanceledException) when (closing)
        {
        }
        catch (Exception)
        {
            ShowStatus("페어링된 Bluetooth Classic 기기 목록을 열 수 없습니다.");
        }
        finally
        {
            busy = false;
            UpdateControls();
        }
        if (previous?.ClassicId is string id && !closing) await ConnectRfcommAsync(id);
    }

    private async Task ConnectRfcommAsync(string id)
    {
        if (busy || closing || connectionIntent != null || !UseRfcomm) return;
        var intent = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        connectionIntent = intent;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(intent.Token);
        deadline.CancelAfter(RecoveryWindow.ConnectionBudgetMs);
        CancellationToken token = deadline.Token;
        LinkAttempt attempt = new();
        diagnostics.Record(DiagnosticEvent.ConnectStarted);
        ShowStatus("RFCOMM 소켓에 연결하는 중입니다.");
        UpdateControls();
        try
        {
            await AttachRfcommAsync(id, token, attempt);
            selectedDeviceId = id;
            diagnostics.Record(DiagnosticEvent.Connected);
            if (!TrySaveSetting(RememberedClassicPeerPath, id))
                ShowStatus("연결했습니다. 다음 실행을 위해 RFCOMM 기기를 저장하지 못했습니다.");
        }
        catch (Exception error)
        {
            if (closing || connectionIntent != intent) return;
            RecordAttemptFailure(error is OperationCanceledException ? DiagnosticEvent.ConnectTimeout : DiagnosticEvent.ConnectFailed, attempt, error);
            ShowStatus(error is PairingRequiredException ? error.Message
                : "RFCOMM 연결에 실패했습니다. 안드로이드 앱에서 신뢰할 PC와 수신 방식을 확인하세요.");
        }
        finally
        {
            if (connectionIntent == intent && !HasCommandLink)
            {
                connectionIntent = null;
                intent.Dispose();
            }
            UpdateControls();
        }
    }

    private async Task AttachRfcommAsync(string id, CancellationToken token, LinkAttempt attempt)
    {
        attempt.Enter(DiagnosticPhase.Open);
        using var peer = await BluetoothDevice.FromIdAsync(id).AsTask(token);
        if (peer == null || !string.Equals(peer.DeviceId, id, StringComparison.Ordinal)
                || !peer.DeviceInformation.Pairing.IsPaired)
            throw new PairingRequiredException(ClassicPairHint);

        diagnostics.Record(DiagnosticEvent.RfcommSocketConnecting);
        var link = await RfcommConnection.OpenAsync(peer.BluetoothAddress, token);
        try
        {
            long startedAt = Environment.TickCount64;
            attempt.Enter(DiagnosticPhase.AuthenticationRead);
            diagnostics.Record(DiagnosticEvent.RfcommAuthenticationRead);
            try
            {
                await link.StartSessionAsync(token);
            }
            catch (IOException error) when (!token.IsCancellationRequested && RfcommConnection.PeerClosedDuringHandshake(error))
            {
                // Older receivers close the socket when they receive the session request.
                RecordAttemptFailure(DiagnosticEvent.RfcommLegacyFallback, attempt, error);
                link.Dispose();
                attempt.Enter(DiagnosticPhase.Open);
                link = await RfcommConnection.OpenAsync(peer.BluetoothAddress, token);
                attempt.Enter(DiagnosticPhase.AuthenticationRead);
                await link.ReadLegacyChallengeAsync(token);
            }
            token.ThrowIfCancellationRequested();
            diagnostics.RecordRfcommReady(link.UsesSessionNonce, Environment.TickCount64 - startedAt);
            InvalidateGestures();
            rfcommLink = link;
            linkIdentity = new LinkState();
            FinishAttachment();
            rfcommMonitor.Start();
        }
        catch
        {
            if (ReferenceEquals(rfcommLink, link)) CloseLink();
            else link.Dispose();
            throw;
        }
    }

    private bool IsCurrentLink(CancellationTokenSource intent, LinkState identity)
        => !closing && linkIdentity == identity && connectionIntent == intent && HasCommandLink;

    private async Task SendRfcommCommandAsync(LiveGestureQueue<Binding>.Entry entry, RfcommConnection link,
        CancellationTokenSource intent, LinkState identity, CancellationToken pumpToken)
    {
        DiagnosticEvent expiration = link.UsesSessionNonce ? DiagnosticEvent.GestureExpiredBeforeWrite : DiagnosticEvent.GestureExpiredBeforeRead;
        if (IsGestureExpired(entry, expiration) || pumpToken.IsCancellationRequested) return;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(pumpToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        LinkAttempt attempt = new();
        attempt.Enter(DiagnosticPhase.GestureRead);
        bool writing = false;
        try
        {
            if (link.IsClosed())
            {
                HandleConnectionLoss(identity, reconnect: true);
                return;
            }
            long idleMs = Environment.TickCount64 - link.LastReplyAt;
            byte[] nonce;
            if (link.UsesSessionNonce)
            {
                nonce = link.SessionNonce;
            }
            else
            {
                long readStartedAt = Environment.TickCount64;
                nonce = await link.ReadLegacyChallengeAsync(deadline.Token);
                diagnostics.RecordRfcommLegacyRead(Environment.TickCount64 - readStartedAt, idleMs);
                expiration = DiagnosticEvent.GestureExpiredAfterRead;
            }
            if (!IsCurrentLink(intent, identity) || editing || pumpToken.IsCancellationRequested ||
                    IsGestureExpired(entry, expiration)) return;

            Binding binding = entry.Value;
            var (x, y) = binding.EffectivePosition;
            byte[] frame = TouchProtocol.Frame(nonce, binding.WireAction, Bindings.ToWireAxis(x), Bindings.ToWireAxis(y));
            writing = true;
            attempt.Enter(DiagnosticPhase.GestureWrite);
            long writeStartedAt = Environment.TickCount64;
            diagnostics.RecordRfcommWrite(writeStartedAt - entry.ReceivedAt, idleMs);
            byte reply = await link.SendAsync(frame, deadline.Token);
            if (!IsCurrentLink(intent, identity) || editing || pumpToken.IsCancellationRequested) return;
            diagnostics.RecordRfcommReply(reply, Environment.TickCount64 - writeStartedAt);
            if (reply == 0)
            {
                ShowStatus($"[{binding.Shortcut.Label}  {binding.ActionLabel}] 제스처 요청을 받았습니다.");
            }
            else
            {
                ShowStatus(reply == 129 ? "기기가 앞선 입력을 처리 중입니다." : "제스처를 적용하지 못했습니다. 기기의 화면과 잠금 상태를 확인하세요.");
            }
        }
        catch (OperationCanceledException error)
        {
            if (!IsCurrentLink(intent, identity)) return;
            if (!pumpToken.IsCancellationRequested)
                RecordAttemptFailure(writing ? DiagnosticEvent.WriteTimeout : DiagnosticEvent.ReadTimeout, attempt, error);
            // A canceled read may have consumed part of a reply. Reuse requires a fresh socket.
            HandleConnectionLoss(identity, reconnect: !writing && !editing && !pumpToken.IsCancellationRequested);
        }
        catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException)
        {
            if (!IsCurrentLink(intent, identity)) return;
            RecordAttemptFailure(writing ? DiagnosticEvent.WriteFailed : DiagnosticEvent.ReadFailed, attempt, error);
            HandleConnectionLoss(identity, reconnect: !writing && !editing && !pumpToken.IsCancellationRequested);
        }
    }
}
