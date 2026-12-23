package com.openlightwars.ar.update

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import androidx.core.content.FileProvider
import java.io.File
import java.net.HttpURLConnection
import java.net.URL
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONObject

/**
 * Auto-update checker.
 *
 * On app start it asks GitHub for the latest release of this repository.
 * If the release tag is newer than the installed version, a popup offers a
 * one-tap download; after downloading, Android's own installer opens and the
 * user taps Install (Android does not allow fully silent installs for
 * sideloaded apps). Updates only install over the old app when both APKs are
 * signed with the same key, so releases must use the stable release keystore
 * configured in GitHub Secrets.
 *
 * Note: unauthenticated release checks only work when the repository (or at
 * least its releases) is public. A private repository returns 404 here and
 * the check silently does nothing.
 */
object UpdateChecker {
    private const val LATEST_RELEASE_API =
        "https://api.github.com/repos/gameft396-lang/open-fight-ar/releases/latest"

    data class UpdateInfo(val versionName: String, val apkUrl: String, val notes: String)

    fun installedVersionName(context: Context): String = try {
        val info = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            context.packageManager.getPackageInfo(
                context.packageName,
                android.content.pm.PackageManager.PackageInfoFlags.of(0)
            )
        } else {
            @Suppress("DEPRECATION")
            context.packageManager.getPackageInfo(context.packageName, 0)
        }
        info.versionName ?: "0.0.0"
    } catch (_: Exception) {
        "0.0.0"
    }

    /** Numeric dotted-version comparison: true if [candidate] > [current]. */
    fun isNewer(candidate: String, current: String): Boolean {
        fun parts(v: String) = v.trim().removePrefix("v")
            .split(".").map { it.takeWhile { c -> c.isDigit() }.toIntOrNull() ?: 0 }
        val a = parts(candidate)
        val b = parts(current)
        for (i in 0 until maxOf(a.size, b.size)) {
            val x = a.getOrElse(i) { 0 }
            val y = b.getOrElse(i) { 0 }
            if (x != y) return x > y
        }
        return false
    }

    suspend fun fetchLatestUpdate(context: Context): UpdateInfo? = withContext(Dispatchers.IO) {
        try {
            val conn = (URL(LATEST_RELEASE_API).openConnection() as HttpURLConnection).apply {
                connectTimeout = 8000
                readTimeout = 8000
                setRequestProperty("Accept", "application/vnd.github+json")
                setRequestProperty("User-Agent", "OpenFight-Android")
            }
            if (conn.responseCode != 200) return@withContext null
            val body = conn.inputStream.bufferedReader().use { it.readText() }
            val json = JSONObject(body)
            val tag = json.optString("tag_name").removePrefix("v")
            if (tag.isBlank() || !isNewer(tag, installedVersionName(context))) {
                return@withContext null
            }
            val assets = json.optJSONArray("assets") ?: return@withContext null
            var apkUrl: String? = null
            for (i in 0 until assets.length()) {
                val asset = assets.optJSONObject(i) ?: continue
                val name = asset.optString("name")
                if (name.endsWith(".apk", ignoreCase = true)) {
                    apkUrl = asset.optString("browser_download_url")
                    break
                }
            }
            val url = apkUrl?.takeIf { it.startsWith("https://") } ?: return@withContext null
            UpdateInfo(tag, url, json.optString("body").take(400))
        } catch (_: Exception) {
            null
        }
    }

    /** Downloads the APK to cache and opens Android's installer. */
    suspend fun downloadAndInstall(
        context: Context,
        update: UpdateInfo,
        onProgress: (Float) -> Unit,
    ): Boolean = withContext(Dispatchers.IO) {
        try {
            val dir = File(context.cacheDir, "updates").apply { mkdirs() }
            val apk = File(dir, "Open-Fight-${update.versionName}.apk")
            val conn = (URL(update.apkUrl).openConnection() as HttpURLConnection).apply {
                connectTimeout = 15000
                readTimeout = 30000
                instanceFollowRedirects = true
                setRequestProperty("User-Agent", "OpenFight-Android")
            }
            if (conn.responseCode !in 200..299) return@withContext false
            val total = conn.contentLengthLong
            conn.inputStream.use { input ->
                apk.outputStream().use { output ->
                    val buffer = ByteArray(64 * 1024)
                    var downloaded = 0L
                    while (true) {
                        val read = input.read(buffer)
                        if (read < 0) break
                        output.write(buffer, 0, read)
                        downloaded += read
                        if (total > 0) {
                            withContext(Dispatchers.Main) {
                                onProgress(downloaded.toFloat() / total.toFloat())
                            }
                        }
                    }
                }
            }
            val uri: Uri = FileProvider.getUriForFile(
                context,
                context.packageName + ".fileprovider",
                apk
            )
            val intent = Intent(Intent.ACTION_VIEW).apply {
                setDataAndType(uri, "application/vnd.android.package-archive")
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
                addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            }
            withContext(Dispatchers.Main) { context.startActivity(intent) }
            true
        } catch (_: Exception) {
            false
        }
    }
}

@Composable
fun UpdateCheckerDialog() {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var update by remember { mutableStateOf<UpdateChecker.UpdateInfo?>(null) }
    var dismissed by remember { mutableStateOf(false) }
    var downloading by remember { mutableStateOf(false) }
    var progress by remember { mutableFloatStateOf(0f) }
    var failed by remember { mutableStateOf(false) }

    LaunchedEffect(Unit) {
        update = UpdateChecker.fetchLatestUpdate(context)
    }

    val info = update
    if (info != null && !dismissed) {
        AlertDialog(
            onDismissRequest = { if (!downloading) dismissed = true },
            title = { Text("নতুন update এসেছে: v${info.versionName}") },
            text = {
                when {
                    downloading -> {
                        Text("Download হচ্ছে… ${(progress * 100).toInt()}%")
                        LinearProgressIndicator(progress = { progress })
                    }
                    failed -> Text("Download হয়নি। Internet check করে আবার চেষ্টা করো।")
                    else -> Text(
                        "Open Fight-এর নতুন version পাওয়া গেছে। " +
                            "Update চাপলে APK download হয়ে install screen খুলবে, " +
                            "সেখানে Install চাপলেই update হয়ে যাবে।"
                    )
                }
            },
            confirmButton = {
                Button(
                    enabled = !downloading,
                    onClick = {
                        downloading = true
                        failed = false
                        scope.launch {
                            val ok = UpdateChecker.downloadAndInstall(context, info) {
                                progress = it
                            }
                            downloading = false
                            if (ok) dismissed = true else failed = true
                        }
                    }
                ) { Text(if (failed) "আবার চেষ্টা" else "Update করো") }
            },
            dismissButton = {
                TextButton(
                    enabled = !downloading,
                    onClick = { dismissed = true }
                ) { Text("পরে") }
            }
        )
    }
}
