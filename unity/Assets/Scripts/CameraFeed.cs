using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace OpenFight
{
    /// <summary>
    /// Shows the phone rear camera full-screen (landscape) on a RawImage.
    /// No ARCore needed. v12 robustness (owner v11 screenshot: pure black
    /// background, no room):
    ///  - feed image turns white as soon as a texture is assigned (the old
    ///    didUpdateThisFrame gate could leave it black forever);
    ///  - manual cover-fit sizing that accounts for sensor rotation
    ///    (AspectRatioFitter + rotated rect could leave black gaps);
    ///  - watchdog restarts the texture, tries lower resolution, and if
    ///    the camera still gives no frame, shows the GIMP arena backdrop
    ///    with a clear status line instead of a black screen, retrying
    ///    in the background until real frames arrive;
    ///  - EnsureCameraRunning() is called on PLAY so a late permission
    ///    grant / paused texture recovers when gameplay starts.
    /// </summary>
    public class CameraFeed : MonoBehaviour
    {
        [Header("UI (auto-found if left empty)")]
        public RawImage targetImage;
        public Text statusText;

        [Header("Camera request")]
        [Tooltip("1280x720 keeps the Tecno SPARK 50 5G (Dimensity 6400 / Mali-G57) smooth.")]
        public int requestedWidth = 1920;
        public int requestedHeight = 1080;
        public int requestedFps = 30;
        public bool preferRearCamera = true;

        public WebCamTexture CurrentTexture { get; private set; }
        public bool IsRunning => CurrentTexture != null && CurrentTexture.isPlaying;
        public bool FeedVisible => _feedVisible;

        private bool _starting;
        private bool _feedVisible;
        private bool _backdropShown;
        private float _aimScale = 1f;
        private string _deviceName;
        private int _lastRotation = -1;
        private float _retryTimer;
        private float _lastAimScale = -1f;
        // v13: real-frame tracking. v12 flipped "visible" on texture
        // width alone; a texture can report 1280x720 while delivering
        // only black frames, so the owner saw a pure black room.
        private float _lastFrameAt = -10f;
        private float _textureStartedAt = -10f;
        private Text _ownStatus;

        private void Awake()
        {
            Screen.orientation = ScreenOrientation.LandscapeLeft;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            Application.targetFrameRate = PlayerPrefs.GetInt("of_fps", 60);

            if (targetImage == null)
            {
                var named = GameObject.Find("CameraFeed");
                if (named != null) targetImage = named.GetComponent<RawImage>();
            }
            if (targetImage == null)
                targetImage = FindAnyObjectByType<RawImage>(FindObjectsInactive.Include);

            FixCanvasOrder();
            BuildOwnStatus();
            if (targetImage != null)
            {
                targetImage.raycastTarget = false;
                // GIMP arena backdrop from the very first frame: the
                // screen is never pure black while the camera starts.
                ShowBackdrop("CAMERA STARTING…");
            }
        }

        /// <summary>
        /// The feed canvas must NOT be ScreenSpaceOverlay — overlay
        /// canvases render after every camera, so the feed would cover
        /// the 3D gun/drones. ScreenSpaceCamera at planeDistance 8 puts
        /// the room image behind the viewmodel camera (depth 1, layer 8).
        /// </summary>
        private void FixCanvasOrder()
        {
            Camera main = Camera.main;
            if (main == null) main = FindAnyObjectByType<Camera>();
            if (main != null)
            {
                main.clearFlags = CameraClearFlags.SolidColor;
                main.backgroundColor = new Color(0.02f, 0.04f, 0.08f);
                main.nearClipPlane = 0.03f;
                main.farClipPlane = 100f; // must exceed canvas planeDistance
                main.depth = 0f;
                main.cullingMask &= ~(1 << 8); // gun layer: viewmodel cam only
            }

            var canvasObject = GameObject.Find("Camera Canvas");
            Canvas canvas = canvasObject != null ? canvasObject.GetComponent<Canvas>() : null;
            if (canvas == null && targetImage != null)
                canvas = targetImage.GetComponentInParent<Canvas>();
            if (canvas != null && main != null)
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = main;
                canvas.planeDistance = 8f;
                canvas.sortingOrder = 0;
            }
        }

        private void BuildOwnStatus()
        {
            var go = new GameObject("Camera Status Canvas");
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 15; // above HUD (10), below menu (50)
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            var label = new GameObject("CameraStatus", typeof(RectTransform), typeof(Text));
            label.transform.SetParent(go.transform, false);
            var rt = label.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.06f);
            rt.sizeDelta = new Vector2(1700f, 64f);
            _ownStatus = label.GetComponent<Text>();
            _ownStatus.font = UiFont.Get();
            _ownStatus.fontSize = 38;
            _ownStatus.fontStyle = FontStyle.Bold;
            _ownStatus.alignment = TextAnchor.MiddleCenter;
            _ownStatus.color = new Color(1f, 0.85f, 0.3f, 1f);
            _ownStatus.raycastTarget = false;
            var sh = label.AddComponent<Shadow>();
            sh.effectColor = new Color(0f, 0f, 0f, 0.9f);
            sh.effectDistance = new Vector2(2f, -2f);
            _ownStatus.gameObject.SetActive(false);
        }

        private void Start()
        {
            StartCoroutine(StartCamera());
        }

        /// <summary>Called by GameFlow on PLAY: recover a camera that
        /// never started (late permission) or paused behind the menu.</summary>
        public void EnsureCameraRunning()
        {
            if (_starting) return;
            // Only trust a camera that delivered a real frame recently.
            if (_feedVisible && Time.time - _lastFrameAt < 2f)
                return;
            if (Application.HasUserAuthorization(UserAuthorization.WebCam) &&
                _deviceName != null)
            {
                _feedVisible = false;
                ShowBackdrop("CAMERA STARTING…");
                StartTexture(requestedWidth, requestedHeight);
                StartCoroutine(CameraWatchdog());
            }
            else
                StartCoroutine(StartCamera());
        }

        private IEnumerator StartCamera()
        {
            if (_starting) yield break;
            _starting = true;

            if (!Application.HasUserAuthorization(UserAuthorization.WebCam))
            {
                SetStatus("CAMERA PERMISSION — TAP ALLOW");
                yield return Application.RequestUserAuthorization(UserAuthorization.WebCam);
            }

            if (!Application.HasUserAuthorization(UserAuthorization.WebCam))
            {
                ShowBackdrop("CAMERA PERMISSION OFF — Settings > Apps > Open Fight > Camera > Allow");
                _starting = false;
                yield break;
            }

            WebCamDevice[] devices = WebCamTexture.devices;
            if (devices == null || devices.Length == 0)
            {
                ShowBackdrop("NO CAMERA FOUND");
                _starting = false;
                yield break;
            }

            _deviceName = devices[0].name;
            if (preferRearCamera)
            {
                for (int i = 0; i < devices.Length; i++)
                {
                    if (!devices[i].isFrontFacing)
                    {
                        _deviceName = devices[i].name;
                        break;
                    }
                }
            }

            StartTexture(requestedWidth, requestedHeight);
            _starting = false;
            StartCoroutine(CameraWatchdog());
        }

        private void StartTexture(int width, int height)
        {
            try
            {
                if (CurrentTexture != null) CurrentTexture.Stop();
                CurrentTexture = new WebCamTexture(_deviceName, width, height, requestedFps);
                _textureStartedAt = Time.time;
                _lastFrameAt = -10f;
                _feedVisible = false;
                _lastRotation = -1;
                // v13: do NOT assign the texture yet — an unstarted
                // WebCamTexture renders pure black and hid the backdrop.
                // Update() assigns it on the first real frame.
                CurrentTexture.Play();
                SetStatus("CAMERA STARTING…");
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[OpenFight CameraFeed] StartTexture: " + e.Message);
                ShowBackdrop("CAMERA ERROR — RETRYING…");
            }
        }

        /// <summary>If no real frame arrives, restart (then lower res),
        /// then fall back to the arena backdrop + background retries.
        /// Never sit on a pure black screen.</summary>
        private IEnumerator CameraWatchdog()
        {
            int[][] sizes = { new[] { requestedWidth, requestedHeight },
                              new[] { 960, 540 }, new[] { 640, 480 } };
            for (int attempt = 0; attempt < sizes.Length; attempt++)
            {
                yield return new WaitForSeconds(2.5f);
                if (_feedVisible) yield break;
                if (attempt + 1 < sizes.Length)
                {
                    SetStatus("CAMERA RETRY " + (attempt + 1) + "…");
                    StartTexture(sizes[attempt + 1][0], sizes[attempt + 1][1]);
                }
            }
            if (!_feedVisible)
                ShowBackdrop("CAMERA NOT RESPONDING — CHECK PERMISSION, ARENA MODE ON");
        }

        private void ShowBackdrop(string status)
        {
            if (targetImage != null)
            {
                // GIMP-made menu/arena background (Resources/Textures).
                Texture2D backdrop = Resources.Load<Texture2D>("Textures/menu_background");
                if (backdrop != null)
                {
                    targetImage.texture = backdrop;
                    targetImage.color = new Color(1.06f, 1.06f, 1.06f, 1f);
                    _backdropShown = true;
                    FitCover(backdrop.width, backdrop.height, 0, false);
                }
                else
                {
                    targetImage.color = new Color(0.05f, 0.09f, 0.16f);
                }
            }
            SetStatus(status);
        }

        /// <summary>Cover-fit the image to the screen, accounting for the
        /// sensor rotation so no black bars/gaps appear.</summary>
        private void FitCover(int texWidth, int texHeight, int rotation, bool mirrored)
        {
            if (targetImage == null || texWidth <= 0 || texHeight <= 0) return;
            RectTransform rect = targetImage.rectTransform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;

            // Reference resolution of the canvas scaler.
            const float refW = 1920f, refH = 1080f;
            bool rotated = rotation == 90 || rotation == 270;
            float texAspect = (float)texWidth / texHeight;
            float viewAspect = refW / refH;
            float w, h;
            if (rotated)
            {
                // After -rotation the rect's width becomes screen height.
                // Size the unrotated rect so its rotated box covers screen.
                float effAspect = 1f / texAspect; // width/height on screen
                if (effAspect > viewAspect) { h = refH; w = refH * effAspect; }
                else { w = refW; h = refW / effAspect; }
                rect.sizeDelta = new Vector2(h, w); // swapped pre-rotation
            }
            else
            {
                if (texAspect > viewAspect) { h = refH; w = refH * texAspect; }
                else { w = refW; h = refW / texAspect; }
                rect.sizeDelta = new Vector2(w, h);
            }
            rect.localEulerAngles = new Vector3(0f, 0f, -rotation);
            rect.localScale = new Vector3(_aimScale,
                _aimScale * (mirrored ? -1f : 1f), 1f);
        }

        private void Update()
        {
            // Background retry while on backdrop (permission granted late,
            // camera freed by another app, etc.).
            if (_backdropShown && !_feedVisible && !_starting)
            {
                _retryTimer += Time.deltaTime;
                if (_retryTimer > 5f)
                {
                    _retryTimer = 0f;
                    if (Application.HasUserAuthorization(UserAuthorization.WebCam) &&
                        _deviceName != null)
                        StartTexture(960, 540);
                }
            }

            if (CurrentTexture == null || targetImage == null) return;

            if (CurrentTexture.didUpdateThisFrame &&
                CurrentTexture.width > 16 && CurrentTexture.height > 16)
                _lastFrameAt = Time.time;

            if (!_feedVisible)
            {
                if (Time.time - _lastFrameAt > 0.5f)
                    return; // no real frame yet; backdrop + status stay up
                _feedVisible = true;
                _backdropShown = false;
                targetImage.texture = CurrentTexture;
                targetImage.color = new Color(1.06f, 1.06f, 1.06f, 1f);
                _lastRotation = -1; // force cover-fit on first frame
                SetStatus("");
                Debug.Log("[OpenFight CameraFeed] Feed visible " +
                          CurrentTexture.width + "x" + CurrentTexture.height);
            }
            else if (Time.time - _lastFrameAt > 4f &&
                     Time.time - _textureStartedAt > 4f)
            {
                // Frozen/black feed: back to backdrop and restart lower-res.
                _feedVisible = false;
                ShowBackdrop("CAMERA FROZEN — RESTARTING…");
                StartTexture(960, 540);
                StartCoroutine(CameraWatchdog());
                return;
            }

            // AIM zoom: enlarge the room image a little.
            var hud = FindAnyObjectByType<HudPlaceholder>();
            float targetScale = (hud != null && hud.IsAiming) ? 1.35f : 1f;
            _aimScale = Mathf.MoveTowards(_aimScale, targetScale, Time.deltaTime * 2.2f);

            int rotation = CurrentTexture.videoRotationAngle;
            if (rotation != _lastRotation || Mathf.Abs(_aimScale - _lastAimScale) > 0.001f)
            {
                _lastRotation = rotation;
                _lastAimScale = _aimScale;
                FitCover(CurrentTexture.width, CurrentTexture.height, rotation,
                    CurrentTexture.videoVerticallyMirrored);
            }
        }

        private void OnApplicationPause(bool paused)
        {
            if (CurrentTexture == null) return;
            if (paused) CurrentTexture.Pause();
            else
            {
                _feedVisible = false;
                if (!CurrentTexture.isPlaying) CurrentTexture.Play();
                StartCoroutine(CameraWatchdog());
            }
        }

        private void OnDestroy()
        {
            if (CurrentTexture != null)
            {
                CurrentTexture.Stop();
                CurrentTexture = null;
            }
        }

        private void SetStatus(string message)
        {
            if (!string.IsNullOrEmpty(message))
                Debug.Log("[OpenFight CameraFeed] " + message);
            if (statusText != null)
            {
                statusText.text = message;
                statusText.gameObject.SetActive(!string.IsNullOrEmpty(message));
            }
            if (_ownStatus != null)
            {
                _ownStatus.text = message;
                _ownStatus.gameObject.SetActive(!string.IsNullOrEmpty(message));
            }
        }
    }
}
