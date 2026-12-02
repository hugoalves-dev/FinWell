package dev.hugojava.finwell;

import android.content.res.Configuration;
import android.graphics.Color;
import android.os.Bundle;
import android.view.View;
import android.webkit.WebSettings;
import androidx.activity.OnBackPressedCallback;
import androidx.core.graphics.Insets;
import androidx.core.view.ViewCompat;
import androidx.core.view.WindowCompat;
import androidx.core.view.WindowInsetsCompat;
import com.getcapacitor.BridgeActivity;

public class MainActivity extends BridgeActivity {
    /** Brand color behind the status bar (theme_color of the PWA). */
    private static final int STATUS_BAR_COLOR = Color.parseColor("#4F46E5");

    @Override
    public void onCreate(Bundle savedInstanceState) {
        registerPlugin(AccessLoginPlugin.class);
        super.onCreate(savedInstanceState);
        reserveStatusBar();
        disableZoom();
        backNavigatesHistory();
    }

    /** Back goes to the previous page of the app; only on the first page does it leave (keeping the app in memory). */
    private void backNavigatesHistory() {
        getOnBackPressedDispatcher().addCallback(this, new OnBackPressedCallback(true) {
            @Override
            public void handleOnBackPressed() {
                if (getBridge().getWebView().canGoBack()) getBridge().getWebView().goBack();
                else moveTaskToBack(true);
            }
        });
    }

    /**
     * Android 15+ draws apps edge to edge, so the page ended up under the status bar. The WebView's container is
     * padded by the status bar (and cutout) height and painted with the brand color, with light icons on top.
     * The bottom inset still reaches the page, which already pads its navigation with env(safe-area-inset-bottom).
     */
    private void reserveStatusBar() {
        View container = (View) getBridge().getWebView().getParent();
        container.setBackgroundColor(STATUS_BAR_COLOR);
        ViewCompat.setOnApplyWindowInsetsListener(container, (v, insets) -> {
            int types = WindowInsetsCompat.Type.statusBars() | WindowInsetsCompat.Type.displayCutout();
            Insets top = insets.getInsets(types);
            v.setPadding(top.left, top.top, top.right, 0);
            Insets bars = insets.getInsets(WindowInsetsCompat.Type.systemBars() | WindowInsetsCompat.Type.displayCutout());
            return new WindowInsetsCompat.Builder(insets)
                .setInsets(
                    WindowInsetsCompat.Type.systemBars() | WindowInsetsCompat.Type.displayCutout(),
                    Insets.of(0, 0, 0, bars.bottom)
                )
                .build();
        });
        lightStatusBarIcons();
    }

    @Override
    public void onConfigurationChanged(Configuration newConfig) {
        super.onConfigurationChanged(newConfig);
        // The SystemBars plugin restyles the bars on theme changes; the brand bar always needs light icons.
        lightStatusBarIcons();
    }

    private void lightStatusBarIcons() {
        WindowCompat.getInsetsController(getWindow(), getWindow().getDecorView()).setAppearanceLightStatusBars(false);
    }

    /** Native-app feel: no pinch or double-tap zoom. */
    private void disableZoom() {
        WebSettings settings = getBridge().getWebView().getSettings();
        settings.setSupportZoom(false);
        settings.setBuiltInZoomControls(false);
        settings.setDisplayZoomControls(false);
    }
}
