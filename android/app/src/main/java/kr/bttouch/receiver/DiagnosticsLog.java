package kr.bttouch.receiver;

import java.time.Instant;
import java.time.temporal.ChronoUnit;
import java.util.ArrayDeque;

final class DiagnosticsLog {
    private static final int CAPACITY = 150;
    private static final DiagnosticsLog CURRENT = new DiagnosticsLog();
    private final ArrayDeque<String> rows = new ArrayDeque<>();

    enum Event {
        AppStarted,
        AccessibilityConnected,
        AccessibilityInterrupted,
        AccessibilityUnbound,
        AccessibilityDestroyed,
        ManualStartRequested,
        ManualRestartRequested,
        ManualStopRequested,
        StartRejectedSelection,
        StartRejectedDisplay,
        PairingRequested,
        PairingRestartRequested,
        PairingExpired,
        TrustedBondLost,
        TrustedBondMissingAfterRadioOn,
        RadioOff,
        RadioTurningOn,
        RadioOn,
        RadioTurningOff,
        RadioUnknown,
        ReceiverStarted,
        ReceiverStopped,
        AdvertiserLookupFailed,
        AdvertiserUnavailable,
        GattServerUnavailable,
        GattServerOpenException,
        GattServiceSubmissionFailed,
        GattServiceSubmissionException,
        AdvertisingStartException,
        GattUnexpectedService,
        PeerConnected,
        PeerDisconnected,
        RfcommSessionStarted,
        RfcommLegacyChallengeSent,
        RfcommNonceRejected,
        RfcommIoFailed,
        ChallengeRead,
        ChallengeIssued,
        ResponseFailed,
        RequestReceived,
        RejectedPeer,
        RejectedProtocol,
        RejectedRate,
        RejectedTarget,
        DispatchAccepted,
        DispatchCompleted,
        DispatchRejected
    }

    enum StatusEvent {
        GattServiceRegistrationFailed,
        AdvertisingStartFailed
    }

    private DiagnosticsLog() {
        add(Event.AppStarted.name());
    }

    static DiagnosticsLog get() {
        return CURRENT;
    }

    private void add(String str) {
        if (this.rows.size() >= CAPACITY) {
            this.rows.removeFirst();
        }
        this.rows.addLast(Instant.now().truncatedTo(ChronoUnit.MILLIS) + " " + str);
    }

    synchronized void record(Event event) {
        if (event != Event.AppStarted) {
            add(event.name());
        }
    }

    synchronized void recordStatus(StatusEvent statusEvent, int i) {
        add(statusEvent.name() + " status=" + ((i < 0 || i > 65535) ? "Unknown" : Integer.toString(i)));
    }

    synchronized void recordRfcommReply(int status, long elapsedMs) {
        add("RfcommReplySent status=" + status + " elapsedMs=" + elapsedMs);
    }

    synchronized String snapshot() {
        return String.join("\n", this.rows);
    }
}
