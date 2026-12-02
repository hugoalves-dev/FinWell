package dev.hugojava.finwell;

import android.os.Bundle;
import com.getcapacitor.BridgeActivity;

public class MainActivity extends BridgeActivity {
    @Override
    public void onCreate(Bundle savedInstanceState) {
        registerPlugin(AccessLoginPlugin.class);
        super.onCreate(savedInstanceState);
    }
}
