package com.opensekai;

import android.app.Activity;
import android.content.Intent;
import android.os.Bundle;
import android.os.Process;
import com.unity3d.player.UnityPlayer;

/**
 * Closes the app and opens it again, as if the player had swiped it away and tapped its icon: how a new
 * interface language takes effect. Runs in a process of its own (":restart" in the manifest), so it outlives
 * the app's process, ends it, and starts the launcher activity in a fresh one.
 */
public class AppRestart extends Activity {
    private static final String MAIN_PID = "mainPid";

    /** Called from Unity. Never returns: the app's process ends here. */
    public static void restart() {
        Activity activity = UnityPlayer.currentActivity;
        Intent intent = new Intent(activity, AppRestart.class);
        intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        intent.putExtra(MAIN_PID, Process.myPid());
        activity.startActivity(intent);
        activity.finish();
        Runtime.getRuntime().exit(0);
    }

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        // The app's process may still be on its way out; it must be gone before the new one starts.
        int mainPid = getIntent().getIntExtra(MAIN_PID, -1);
        if (mainPid > 0) Process.killProcess(mainPid);
        Intent launch = getPackageManager().getLaunchIntentForPackage(getPackageName());
        if (launch != null) {
            launch.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TASK);
            startActivity(launch);
        }
        finish();
        Runtime.getRuntime().exit(0);
    }
}
