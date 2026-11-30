package com.ferrite.hosting;

import android.content.Context;
import android.content.Intent;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.net.Uri;
import android.util.Base64;
import androidx.core.content.pm.ShortcutInfoCompat;
import androidx.core.content.pm.ShortcutManagerCompat;
import androidx.core.graphics.drawable.IconCompat;
import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.CapacitorPlugin;

/** A button on the phone's home screen that starts a server with one tap (a pinned shortcut opening a ferritehosting:// link). */
@CapacitorPlugin(name = "QuickShortcuts")
public class QuickShortcutsPlugin extends Plugin {

    @PluginMethod
    public void isSupported(PluginCall call) {
        JSObject r = new JSObject();
        r.put("supported", ShortcutManagerCompat.isRequestPinShortcutSupported(getContext()));
        call.resolve(r);
    }

    @PluginMethod
    public void pin(PluginCall call) {
        Context ctx = getContext();
        String id = call.getString("id");
        String url = call.getString("url");
        String label = call.getString("label", "Server");
        String longLabel = call.getString("longLabel", label);
        if (id == null || url == null) { call.reject("Missing shortcut details."); return; }
        if (!ShortcutManagerCompat.isRequestPinShortcutSupported(ctx)) {
            call.reject("This phone's home screen can't add shortcuts.");
            return;
        }
        Intent intent = new Intent(Intent.ACTION_VIEW, Uri.parse(url), ctx, MainActivity.class);
        intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        Bitmap bmp = decode(call.getString("icon"));
        ShortcutInfoCompat info = new ShortcutInfoCompat.Builder(ctx, id)
            .setShortLabel(cut(label, 12))
            .setLongLabel(cut(longLabel, 25))
            .setIcon(bmp != null ? IconCompat.createWithAdaptiveBitmap(bmp) : IconCompat.createWithResource(ctx, R.mipmap.ic_launcher))
            .setIntent(intent)
            .build();
        try {
            boolean asked = ShortcutManagerCompat.requestPinShortcut(ctx, info, null);
            JSObject r = new JSObject();
            r.put("requested", asked);
            call.resolve(r);
        } catch (Exception e) {
            call.reject("Couldn't add the shortcut: " + e.getMessage());
        }
    }

    private static String cut(String s, int max) {
        return s.length() <= max ? s : s.substring(0, max - 1) + "…";
    }

    /** "data:image/png;base64,..." (or plain base64) to a bitmap. */
    private static Bitmap decode(String data) {
        if (data == null || data.isEmpty()) return null;
        try {
            int comma = data.indexOf(',');
            byte[] bytes = Base64.decode(comma >= 0 ? data.substring(comma + 1) : data, Base64.DEFAULT);
            return BitmapFactory.decodeByteArray(bytes, 0, bytes.length);
        } catch (Exception e) {
            return null;
        }
    }
}
