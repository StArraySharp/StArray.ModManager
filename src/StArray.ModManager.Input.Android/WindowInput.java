package dev.starray.input;

import android.app.Activity;
import android.app.Application;
import android.os.Bundle;
import android.os.Handler;
import android.os.Message;
import android.view.*;
import java.lang.reflect.*;

public final class WindowInput implements Application.ActivityLifecycleCallbacks, Runnable {
    private final Application app;
    private final Field current;
    private Handler listener;
    private Window window;
    private Window.Callback original, proxy;

    public static Runnable install(Application app, Handler listener) throws Exception {
        return new WindowInput(app, listener);
    }

    private WindowInput(Application app, Handler listener) throws Exception {
        this.app = app;
        this.listener = listener;
        current = app.getClassLoader().loadClass("com.unity3d.player.UnityPlayer").getField("currentActivity");
        attach();
        app.registerActivityLifecycleCallbacks(this);
    }

    private void attach() throws IllegalAccessException {
        Activity activity = (Activity)current.get(null);
        if (listener == null || activity == null || activity.isDestroyed() || activity.isFinishing()) return;
        Window next = activity.getWindow();
        if (next == null || next == window || next.getCallback() == null) return;
        detach();
        window = next;
        original = next.getCallback();
        final Window.Callback target = original;
        proxy = (Window.Callback)Proxy.newProxyInstance(app.getClassLoader(), new Class<?>[]{Window.Callback.class},
            (self, method, args) -> {
                if (self == proxy && listener != null) {
                    try { observe(method.getName(), args); }
                    catch (RuntimeException e) { android.util.Log.w("SMM.Input", "Input dispatch failed", e); }
                }
                if (method.getName().equals("equals")) return self == args[0];
                try { return method.invoke(target, args); }
                catch (InvocationTargetException ex) { throw ex.getCause(); }
            });
        window.setCallback(proxy);
    }

    private void observe(String name, Object[] args) {
        if (args == null || args.length != 1) return;
        if (name.equals("onWindowFocusChanged") && Boolean.FALSE.equals(args[0])) {
            send(null);
            return;
        }
        if (name.equals("dispatchKeyEvent")) {
            View focus = window.getCurrentFocus();
            if (focus != null && focus.onCheckIsTextEditor()) return;
        } else if (!name.equals("dispatchTouchEvent") && !name.equals("dispatchGenericMotionEvent")) return;
        if (window.getDecorView().hasWindowFocus()) send(args[0]);
    }

    private void send(Object event) {
        View view = window.getDecorView();
        Message message = listener.obtainMessage(0, view.getWidth(), view.getHeight(), event);
        try { listener.dispatchMessage(message); }
        finally { message.recycle(); }
    }

    private void detach() {
        if (window == null) return;
        if (window.getCallback() == proxy) window.setCallback(original);
        window = null;
        original = proxy = null;
    }

    public void run() {
        app.unregisterActivityLifecycleCallbacks(this);
        listener = null;
        detach();
    }

    public void onActivityResumed(Activity activity) {
        listener.post(() -> {
            try { attach(); }
            catch (ReflectiveOperationException | RuntimeException ex) { android.util.Log.w("SMM.Input", "Unity activity unavailable", ex); }
        });
    }
    public void onActivityPaused(Activity activity) {
        if (window != null && activity.getWindow() == window) send(null);
    }
    public void onActivityDestroyed(Activity activity) { if (activity.getWindow() == window) detach(); }
    public void onActivityCreated(Activity activity, Bundle saved) {}
    public void onActivityStarted(Activity activity) {}
    public void onActivityStopped(Activity activity) {}
    public void onActivitySaveInstanceState(Activity activity, Bundle state) {}
}
