package com.ferrite.hosting;

import android.os.Bundle;
import com.getcapacitor.BridgeActivity;

public class MainActivity extends BridgeActivity {
    @Override
    public void onCreate(Bundle savedInstanceState) {
        registerPlugin(GoogleSignInPlugin.class);
        registerPlugin(QuickShortcutsPlugin.class);
        super.onCreate(savedInstanceState);
    }
}
