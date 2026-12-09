package com.starray.modmanager.samples.crossplatform;

import android.os.Build;

public final class DeviceInfo {
    private DeviceInfo() {}

    public static String manufacturer() {
        return Build.MANUFACTURER;
    }
}
