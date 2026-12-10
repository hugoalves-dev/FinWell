package dev.hugojava.finwell;

import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.net.Uri;
import android.util.Base64;
import android.webkit.CookieManager;
import androidx.browser.customtabs.CustomTabsIntent;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.CapacitorPlugin;
import java.nio.charset.StandardCharsets;
import java.security.SecureRandom;
import org.json.JSONObject;

/**
 * Cloudflare Access login for the Android shell.
 *
 * Google refuses sign-in inside a WebView, so any navigation to the Access login (or to Google) is taken out of the
 * WebView and opened in a Chrome Custom Tab at /api/v1/auth/android. After Access signs the user in there, the server
 * returns the validated Access token through dev.hugojava.finwell://auth, and the app stores it as the WebView's
 * CF_Authorization cookie. A random state, kept until the callback, ensures the app only accepts the login it started.
 */
@CapacitorPlugin(name = "AccessLogin")
public class AccessLoginPlugin extends Plugin {
    private static final String PREFS = "finwell.access-login";
    private static final String STATE_KEY = "state";
    private static final String CALLBACK_SCHEME = "dev.hugojava.finwell";

    @Override
    public void load() {
        handle(getActivity().getIntent());
    }

    @Override
    protected void handleOnNewIntent(Intent intent) {
        super.handleOnNewIntent(intent);
        handle(intent);
    }

    @Override
    public Boolean shouldOverrideLoad(Uri url) {
        String host = url.getHost();
        if (host == null) return null;
        if (host.endsWith(".cloudflareaccess.com") || host.equals("accounts.google.com")) {
            startLogin();
            return true;
        }
        return null;
    }

    /**
     * Called by the page when the Access session is gone (an API call was redirected to sign-in or answered 401), so
     * the login never depends on the WebView seeing the Access redirect of a navigation.
     */
    @PluginMethod
    public void signIn(PluginCall call) {
        getActivity().runOnUiThread(() -> {
            startLogin();
            call.resolve();
        });
    }

    private void startLogin() {
        byte[] bytes = new byte[32];
        new SecureRandom().nextBytes(bytes);
        String state = Base64.encodeToString(bytes, Base64.URL_SAFE | Base64.NO_PADDING | Base64.NO_WRAP);
        prefs().edit().putString(STATE_KEY, state).commit();
        Uri login = Uri.parse(origin() + "/api/v1/auth/android").buildUpon().appendQueryParameter("state", state).build();
        new CustomTabsIntent.Builder().build().launchUrl(getActivity(), login);
    }

    private void handle(Intent intent) {
        if (intent == null || !Intent.ACTION_VIEW.equals(intent.getAction())) return;
        Uri data = intent.getData();
        if (data == null || !CALLBACK_SCHEME.equals(data.getScheme()) || !"auth".equals(data.getHost())) return;
        intent.setData(null);

        Uri fragment = Uri.parse("x://x?" + (data.getEncodedFragment() == null ? "" : data.getEncodedFragment()));
        String token = fragment.getQueryParameter("token");
        String state = fragment.getQueryParameter("state");
        String expected = prefs().getString(STATE_KEY, null);
        prefs().edit().remove(STATE_KEY).commit();
        if (token == null || state == null || expected == null || !expected.equals(state)) return;
        if (!token.matches("^[A-Za-z0-9_-]+\\.[A-Za-z0-9_-]+\\.[A-Za-z0-9_-]+$")) return;

        String origin = origin();
        CookieManager cookies = CookieManager.getInstance();
        // A cookie without Max-Age is a session cookie and is dropped when Android kills the app, which forced a new
        // sign-in on every cold start. It lives exactly as long as the Access token itself (its exp claim).
        long maxAge = secondsUntilExpiry(token);
        if (maxAge <= 0) return;
        cookies.setCookie(origin, "CF_Authorization=" + token + "; Path=/; Max-Age=" + maxAge + "; Secure; HttpOnly; SameSite=Lax");
        cookies.flush();
        getBridge().getWebView().post(() -> getBridge().getWebView().loadUrl(origin + "/"));
    }

    /** Seconds until the JWT's exp claim (0 when it is missing, unreadable or already expired). */
    static long secondsUntilExpiry(String jwt) {
        try {
            String payload = jwt.split("\\.")[1];
            byte[] json = Base64.decode(payload, Base64.URL_SAFE | Base64.NO_PADDING | Base64.NO_WRAP);
            long exp = new JSONObject(new String(json, StandardCharsets.UTF_8)).optLong("exp", 0);
            return Math.max(0, exp - System.currentTimeMillis() / 1000);
        } catch (Exception e) {
            return 0;
        }
    }

    private String origin() {
        String url = getBridge().getConfig().getServerUrl();
        Uri uri = Uri.parse(url);
        return uri.getScheme() + "://" + uri.getAuthority();
    }

    private SharedPreferences prefs() {
        return getContext().getSharedPreferences(PREFS, Context.MODE_PRIVATE);
    }
}
