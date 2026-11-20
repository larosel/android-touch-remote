package kr.bttouch.receiver;

import java.security.MessageDigest;
import java.security.SecureRandom;
import java.util.Arrays;

final class Protocol {
    static final int SIZE = 16;
    static final int COORDINATE_TAP = 6;
    static final int NORMALIZED_MAX = 4095;
    static final long EXPIRY_MS = 10_000;
    static final long MIN_GESTURE_SPACING_MS = 90;

    private static final int BASIC_FRAME = 1 + SIZE;
    private static final int COORDINATE_FRAME = BASIC_FRAME + 3;
    private static final SecureRandom RANDOM = new SecureRandom();

    private Protocol() {}

    static boolean gestureBusy(boolean pending, long elapsedMs) {
        return pending || elapsedMs < MIN_GESTURE_SPACING_MS;
    }

    static byte[] random() {
        byte[] nonce = new byte[SIZE];
        RANDOM.nextBytes(nonce);
        return nonce;
    }

    static int argumentLength(byte[] frame) {
        if (frame == null) return -1;
        if (frame.length == BASIC_FRAME && frame[0] >= 2 && frame[0] <= 5) return 0;
        if (frame.length == COORDINATE_FRAME && frame[0] == COORDINATE_TAP) return 3;
        return -1;
    }

    static boolean verifies(byte[] nonce, byte[] frame, long ageMs) {
        return ageMs >= 0 && ageMs < EXPIRY_MS && matchesNonce(nonce, frame);
    }

    static boolean matchesNonce(byte[] nonce, byte[] frame) {
        if (nonce == null || nonce.length != SIZE) return false;
        int arguments = argumentLength(frame);
        if (arguments < 0) return false;
        return MessageDigest.isEqual(nonce, Arrays.copyOfRange(frame, 1 + arguments, frame.length));
    }

    static int normalizedX(byte[] frame) {
        return ((frame[1] & 0xff) << 4) | ((frame[2] & 0xff) >>> 4);
    }

    static int normalizedY(byte[] frame) {
        return ((frame[2] & 0x0f) << 8) | (frame[3] & 0xff);
    }

    static int toPixel(int normalized, int length) {
        if (normalized < 0 || normalized > NORMALIZED_MAX || length < 1) {
            throw new IllegalArgumentException("invalid screen coordinate");
        }
        return (normalized * (length - 1) + NORMALIZED_MAX / 2) / NORMALIZED_MAX;
    }
}
