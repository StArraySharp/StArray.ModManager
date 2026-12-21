package com.starray.modmanager.sample;

import android.content.Context;

import com.starray.modmanager.AndroidEglSmmBridge;

import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

final class ModManager {
    // The bridge belongs to the app process. All access happens on this worker.
    private static final ExecutorService WORKER = Executors.newSingleThreadExecutor();
    private static AndroidEglSmmBridge bridge;

    private ModManager() {}

    enum Action { READ_STATE, START, STOP }

    interface Result {
        void complete(String state, Throwable error);
    }

    static void run(Context context, Action action, Result result) {
        Context application = context.getApplicationContext();
        WORKER.execute(() -> {
            String state;
            try {
                if (bridge == null) {
                    bridge = new AndroidEglSmmBridge();
                }
                state = switch (action) {
                    case READ_STATE -> bridge.getState();
                    // This Activity has no EGL surface. Relative paths resolve under getFilesDir().
                    case START -> bridge.configure(application, "mods", "mod-manager", "imgui", false);
                    case STOP -> bridge.stop();
                };
                if (state.startsWith("Error: ")) {
                    throw new IllegalStateException(state.substring("Error: ".length()));
                }
            } catch (RuntimeException | LinkageError error) {
                result.complete(null, error);
                return;
            }
            result.complete(state, null);
        });
    }
}
