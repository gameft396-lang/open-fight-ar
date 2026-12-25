using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace OpenFight
{
    /// <summary>
    /// Auto-update: checks GitHub Releases on start. If a newer version
    /// with an APK asset exists, shows a popup; one tap downloads the APK
    /// and opens the Android installer. Same signing key + same package,
    /// so it installs over the previous version — no uninstall needed.
    /// Future Unity releases must be tagged like v1.6, v1.7 with the APK
    /// attached to the release.
    /// </summary>
    public class UpdateChecker : MonoBehaviour
    {
        private const string ReleasesApi =
            "https://api.github.com/repos/gameft396-lang/open-fight-ar/releases/latest";
        // Stable endpoint (repo root version.json on main). Checked first;
        // GitHub latest-release API is fallback. Bump together with
        // PlayerSettings bundleVersionCode + package script each release.
        private const string VersionJsonUrl =
            "https://raw.githubusercontent.com/gameft396-lang/open-fight-ar/main/version.json";
        public const int CurrentVersionCode = 23;

        private GameObject _popup;
        private Text _message;
        private Text _buttonLabel;
        private string _apkUrl;
        private string _latestVersion;
        private bool _downloading;

        [Serializable]
        private class ReleaseAsset
        {
            public string name;
            public string browser_download_url;
        }

        [Serializable]
        private class VersionInfo
        {
            public string version;
            public int versionCode;
            public string apkUrl;
            public string notes;
        }

        [Serializable]
        private class ReleaseInfo
        {
            public string tag_name;
            public ReleaseAsset[] assets;
        }

        private void Start()
        {
            StartCoroutine(CheckForUpdate());
        }

        public void CheckNow() { StartCoroutine(CheckForUpdate()); }

        private IEnumerator CheckForUpdate()
        {
            yield return new WaitForSeconds(2f);
            // 1) Stable version.json (versionCode compare — reliable).
            using (UnityWebRequest vreq = UnityWebRequest.Get(VersionJsonUrl))
            {
                vreq.SetRequestHeader("User-Agent", "OpenFight-Android");
                vreq.timeout = 15;
                yield return vreq.SendWebRequest();
                if (vreq.result == UnityWebRequest.Result.Success)
                {
                    VersionInfo vinfo = null;
                    try { vinfo = JsonUtility.FromJson<VersionInfo>(vreq.downloadHandler.text); }
                    catch (Exception e) { Debug.Log("[OpenFight] version.json parse failed: " + e.Message); }
                    if (vinfo != null && vinfo.versionCode > CurrentVersionCode &&
                        !string.IsNullOrEmpty(vinfo.apkUrl))
                    {
                        _latestVersion = string.IsNullOrEmpty(vinfo.version)
                            ? vinfo.versionCode.ToString() : vinfo.version;
                        _apkUrl = vinfo.apkUrl;
                        ShowPopup();
                        yield break;
                    }
                    if (vinfo != null) yield break; // up to date per stable endpoint
                }
            }
            // 2) Fallback: GitHub latest release (tag version compare).
            using (UnityWebRequest req = UnityWebRequest.Get(ReleasesApi))
            {
                req.SetRequestHeader("User-Agent", "OpenFight-Android");
                req.SetRequestHeader("Accept", "application/vnd.github+json");
                req.timeout = 15;
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                {
                    Debug.Log("[OpenFight] Update check failed: " + req.error);
                    yield break;
                }

                ReleaseInfo info;
                try { info = JsonUtility.FromJson<ReleaseInfo>(req.downloadHandler.text); }
                catch (Exception e)
                {
                    Debug.Log("[OpenFight] Update parse failed: " + e.Message);
                    yield break;
                }
                if (info == null || string.IsNullOrEmpty(info.tag_name)) yield break;

                _latestVersion = info.tag_name.TrimStart('v', 'V');
                if (!IsNewer(_latestVersion, Application.version)) yield break;

                if (info.assets != null)
                {
                    foreach (ReleaseAsset asset in info.assets)
                    {
                        if (asset != null && asset.name != null &&
                            asset.name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                        {
                            _apkUrl = asset.browser_download_url;
                            break;
                        }
                    }
                }
                if (string.IsNullOrEmpty(_apkUrl)) yield break;
                ShowPopup();
            }
        }

        private static bool IsNewer(string latest, string current)
        {
            int[] a = ParseVersion(latest);
            int[] b = ParseVersion(current);
            for (int i = 0; i < 3; i++)
            {
                if (a[i] != b[i]) return a[i] > b[i];
            }
            return false;
        }

        private static int[] ParseVersion(string version)
        {
            int[] parts = { 0, 0, 0 };
            if (string.IsNullOrEmpty(version)) return parts;
            string[] split = version.Split('.');
            for (int i = 0; i < Mathf.Min(3, split.Length); i++)
            {
                string digits = "";
                foreach (char c in split[i])
                {
                    if (char.IsDigit(c)) digits += c;
                    else break;
                }
                int.TryParse(digits, out parts[i]);
            }
            return parts;
        }

        private void ShowPopup()
        {
            var canvasObject = new GameObject("Update Popup");
            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasObject.AddComponent<GraphicRaycaster>();
            _popup = canvasObject;

            Image dim = MakeImage(canvasObject.transform, new Color(0f, 0f, 0f, 0.72f),
                Vector2.zero, Vector2.one);
            dim.raycastTarget = true;

            Image panel = MakeImage(canvasObject.transform,
                new Color(0.015f, 0.07f, 0.11f, 0.96f),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            panel.rectTransform.sizeDelta = new Vector2(860f, 440f);

            _message = MakeText(panel.transform,
                "Notun update esheche!\nVersion " + _latestVersion +
                "  (ekhon " + Application.version + ")\n" +
                "Update chaplei download hoye install hobe.\nUninstall lagbe na.",
                40, Color.white, new Vector2(0f, 70f), new Vector2(780f, 240f));

            Button update = MakeButton(panel.transform, "UPDATE",
                new Vector2(-200f, -140f), new Color(0.04f, 0.55f, 0.30f, 1f));
            _buttonLabel = update.GetComponentInChildren<Text>();
            update.onClick.AddListener(() =>
            {
                if (!_downloading) StartCoroutine(DownloadAndInstall());
            });

            Button later = MakeButton(panel.transform, "PORE",
                new Vector2(200f, -140f), new Color(0.10f, 0.14f, 0.18f, 1f));
            later.onClick.AddListener(() =>
            {
                if (!_downloading && _popup != null) Destroy(_popup);
            });
        }

        private IEnumerator DownloadAndInstall()
        {
            _downloading = true;
            string path = Path.Combine(Application.persistentDataPath, "OpenFight-update.apk");
            using (UnityWebRequest req = UnityWebRequest.Get(_apkUrl))
            {
                req.SetRequestHeader("User-Agent", "OpenFight-Android");
                req.downloadHandler = new DownloadHandlerFile(path);
                req.SendWebRequest();
                while (!req.isDone)
                {
                    if (_buttonLabel != null)
                        _buttonLabel.text = "DOWNLOAD " +
                            Mathf.RoundToInt(req.downloadProgress * 100f) + "%";
                    yield return null;
                }
                if (req.result != UnityWebRequest.Result.Success)
                {
                    _downloading = false;
                    if (_message != null)
                        _message.text = "Download hoyni. Internet check kore abar UPDATE chap dao.";
                    if (_buttonLabel != null) _buttonLabel.text = "UPDATE";
                    yield break;
                }
            }

            if (_buttonLabel != null) _buttonLabel.text = "INSTALL...";
            if (!InstallApk(path))
            {
                // Fallback: browser download, user taps the file.
                Application.OpenURL(_apkUrl);
            }
            _downloading = false;
        }

        private bool InstallApk(string path)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (AndroidJavaObject activity =
                       unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                {
                    // Android 8+: unknown-sources permission for this app.
                    using (AndroidJavaObject packageManager =
                           activity.Call<AndroidJavaObject>("getPackageManager"))
                    {
                        bool canInstall = packageManager.Call<bool>(
                            "canRequestPackageInstalls");
                        if (!canInstall)
                        {
                            using (var settings = new AndroidJavaObject(
                                       "android.content.Intent",
                                       "android.settings.MANAGE_UNKNOWN_APP_SOURCES"))
                            using (var uriClass = new AndroidJavaClass("android.net.Uri"))
                            using (AndroidJavaObject uri = uriClass.CallStatic<AndroidJavaObject>(
                                       "parse", "package:" + Application.identifier))
                            {
                                settings.Call<AndroidJavaObject>("setData", uri);
                                activity.Call("startActivity", settings);
                            }
                            if (_message != null)
                                _message.text = "Install er permission dao, tarpor abar UPDATE chap dao.";
                            return true;
                        }
                    }

                    using (var file = new AndroidJavaObject("java.io.File", path))
                    using (var provider = new AndroidJavaClass(
                               "androidx.core.content.FileProvider"))
                    using (AndroidJavaObject uri = provider.CallStatic<AndroidJavaObject>(
                               "getUriForFile", activity,
                               Application.identifier + ".fileprovider", file))
                    using (var intent = new AndroidJavaObject(
                               "android.content.Intent",
                               "android.intent.action.VIEW"))
                    {
                        intent.Call<AndroidJavaObject>("setDataAndType", uri,
                            "application/vnd.android.package-archive");
                        intent.Call<AndroidJavaObject>("addFlags", 1); // GRANT_READ_URI_PERMISSION
                        intent.Call<AndroidJavaObject>("addFlags", 268435456); // NEW_TASK
                        activity.Call("startActivity", intent);
                    }
                    return true;
                }
            }
            catch (Exception e)
            {
                Debug.LogError("[OpenFight] Install intent failed: " + e);
                return false;
            }
#else
            return false;
#endif
        }

        private static Image MakeImage(Transform parent, Color color,
            Vector2 anchorMin, Vector2 anchorMax)
        {
            var obj = new GameObject("Image");
            obj.transform.SetParent(parent, false);
            Image image = obj.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            RectTransform rect = image.rectTransform;
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            return image;
        }

        private static Text MakeText(Transform parent, string content, int size,
            Color color, Vector2 position, Vector2 rectSize)
        {
            var obj = new GameObject("Text");
            obj.transform.SetParent(parent, false);
            Text text = obj.AddComponent<Text>();
            text.text = content;
            text.font = UiFont.Get();
            text.fontSize = size;
            text.fontStyle = FontStyle.Bold;
            text.color = color;
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;
            RectTransform rect = text.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = rectSize;
            return text;
        }

        private static Button MakeButton(Transform parent, string label,
            Vector2 position, Color background)
        {
            var obj = new GameObject(label + "Button");
            obj.transform.SetParent(parent, false);
            Image image = obj.AddComponent<Image>();
            image.color = background;
            Button button = obj.AddComponent<Button>();
            button.targetGraphic = image;
            RectTransform rect = image.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = new Vector2(340f, 110f);
            MakeText(obj.transform, label, 42, Color.white,
                Vector2.zero, new Vector2(340f, 110f));
            return button;
        }
    }
}
