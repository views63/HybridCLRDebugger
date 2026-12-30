package dev.hybriddebug;
import com.unity3d.player.UnityPlayer;
import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.nio.ByteBuffer;
import java.security.MessageDigest;

public final class PdbReader {
    public static byte[] read(ByteBuffer dll) {
        try {
            MessageDigest hash = MessageDigest.getInstance("SHA-256");
            hash.update(dll);
            StringBuilder name = new StringBuilder("HybridDebug/");
            for (byte b : hash.digest()) name.append(Integer.toHexString((b & 255) | 256).substring(1));
            try (InputStream input = UnityPlayer.currentActivity.getAssets().open(name + ".pdb");
                 ByteArrayOutputStream buffer = new ByteArrayOutputStream()) {
                byte[] chunk = new byte[32768];
                for (int n; (n = input.read(chunk)) != -1;) {
                    if (buffer.size() + n > 134217728) return null;
                    buffer.write(chunk, 0, n);
                }
                return buffer.toByteArray();
            }
        } catch (Exception unavailable) { return null; }
    }
}
