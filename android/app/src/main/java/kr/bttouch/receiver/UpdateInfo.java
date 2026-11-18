package kr.bttouch.receiver;

import android.os.SystemClock;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.net.URI;
import java.nio.charset.StandardCharsets;
import javax.net.ssl.HttpsURLConnection;
import org.json.JSONException;
import org.json.JSONObject;

final class UpdateInfo {
    static final String GUIDE_URL = "https://galaxy-bluetooth-touch.sungwook-ji433821.chatgpt.site/";
    private static final int MAX_BODY = 4096;
    private static final String VERSION_URL = "https://galaxy-bluetooth-touch.sungwook-ji433821.chatgpt.site/app-version.json";
    final String version;
    final long versionCode;

    private UpdateInfo(long j, String str) {
        this.versionCode = j;
        this.version = str;
    }

    static UpdateInfo check() throws JSONException, IOException {
        HttpsURLConnection httpsURLConnection = (HttpsURLConnection) URI.create(VERSION_URL).toURL().openConnection();
        try {
            httpsURLConnection.setInstanceFollowRedirects(false);
            httpsURLConnection.setUseCaches(false);
            httpsURLConnection.setConnectTimeout(3500);
            httpsURLConnection.setReadTimeout(3500);
            httpsURLConnection.setRequestMethod("GET");
            httpsURLConnection.setRequestProperty("Accept", "application/json");
            httpsURLConnection.setRequestProperty("Cache-Control", "no-cache");
            long jElapsedRealtime = SystemClock.elapsedRealtime() + 7000;
            if (httpsURLConnection.getResponseCode() != 200 || httpsURLConnection.getContentLengthLong() > 4096) {
                throw new IOException("Invalid update response");
            }
            ByteArrayOutputStream byteArrayOutputStream = new ByteArrayOutputStream(256);
            InputStream inputStream = httpsURLConnection.getInputStream();
            byte[] bArr = new byte[512];
            while (SystemClock.elapsedRealtime() < jElapsedRealtime) {
                int i = inputStream.read(bArr);
                if (i != -1) {
                    if (byteArrayOutputStream.size() + i > MAX_BODY) {
                        throw new IOException("Update response exceeds limit");
                    }
                    byteArrayOutputStream.write(bArr, 0, i);
                } else {
                    if (inputStream != null) {
                        inputStream.close();
                    }
                    return parse(new String(byteArrayOutputStream.toByteArray(), StandardCharsets.UTF_8));
                }
            }
            throw new IOException("Update read deadline");
        } finally {
            httpsURLConnection.disconnect();
        }
    }

    static UpdateInfo parse(String str) throws JSONException {
        JSONObject jSONObject = new JSONObject(str).getJSONObject("android");
        Object obj = jSONObject.get("version_code");
        Object obj2 = jSONObject.get("version");
        if ((obj instanceof Integer) || (obj instanceof Long)) {
            Number number = (Number) obj;
            if (number.longValue() >= 1 && (obj2 instanceof String)) {
                String str2 = (String) obj2;
                if (str2.matches("[0-9]{1,9}(\\.[0-9]{1,9}){0,3}")) {
                    return new UpdateInfo(number.longValue(), str2);
                }
            }
        }
        throw new JSONException("Invalid Android version metadata");
    }
}
