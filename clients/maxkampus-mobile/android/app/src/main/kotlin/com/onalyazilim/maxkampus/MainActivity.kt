package com.onalyazilim.maxkampus

import android.app.NotificationChannel
import android.app.NotificationManager
import android.os.Build
import android.os.Bundle
import io.flutter.embedding.android.FlutterFragmentActivity

// The phone's lock (local_auth) needs a fragment activity.
class MainActivity : FlutterFragmentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        // The channel named in the manifest; Android 8 and later show nothing without one.
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            getSystemService(NotificationManager::class.java)
                .createNotificationChannel(NotificationChannel("maxkampus", "Bildirimler", NotificationManager.IMPORTANCE_HIGH))
        }
    }
}
