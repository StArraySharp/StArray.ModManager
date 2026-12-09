package com.starray.modmanager.sample;

import android.app.Activity;
import android.os.Bundle;
import android.util.Log;
import android.widget.Button;
import android.widget.TextView;

public final class MainActivity extends Activity {
    private static final String TAG = "ModManagerSample";

    private TextView status;
    private Button start;
    private Button stop;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_main);
        status = findViewById(R.id.status);
        start = findViewById(R.id.start);
        stop = findViewById(R.id.stop);
        start.setOnClickListener(view -> run(ModManager.Action.START));
        stop.setOnClickListener(view -> run(ModManager.Action.STOP));
        run(ModManager.Action.READ_STATE);
    }

    private void run(ModManager.Action action) {
        start.setEnabled(false);
        stop.setEnabled(false);
        status.setText(R.string.working);
        ModManager.run(this, action, (state, error) -> runOnUiThread(() -> {
            if (isDestroyed()) {
                return;
            }
            if (error != null) {
                Log.e(TAG, "ModManager " + action + " failed", error);
                status.setText(getString(R.string.error, error.toString()));
                start.setEnabled(true);
                stop.setEnabled(true);
                return;
            }
            Log.i(TAG, "ModManager state: " + state);
            status.setText(getString(R.string.status, state));
            boolean stopped = "NotStarted".equals(state) || "Stopped".equals(state);
            start.setEnabled(stopped);
            stop.setEnabled(!stopped);
        }));
    }
}
