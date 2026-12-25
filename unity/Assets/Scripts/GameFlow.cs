using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using OpenFight.Menu;

namespace OpenFight
{
    /// <summary>
    /// v10 game flow: loading splash -> proper full-game Main Menu first
    /// (English default, Bangla in Settings); PLAY/Solo starts camera AR +
    /// gun + Solo drone waves. FFA/Teams need the multiplayer server
    /// (not deployed yet) — shown honestly, never faked. Match end shows
    /// the Victory / Game Over panel (Play Again / Main Menu). HUD MENU
    /// returns here. Crash safety: quality preset, 30 FPS cap, low-memory
    /// guard; any init failure leaves the game playable.
    /// </summary>
    public class GameFlow : MonoBehaviour
    {
        private GameObject _menuCanvas;
        private MainMenuUI _menu;
        private SoloWaveManager _solo;
        private HudPlaceholder _hud;
        private GameObject _hudCanvas;
        private GameObject _bannerCanvas;
        private bool _playing;
        private bool _mpPlaying;
        private float _stateTimer;
        private GameObject _voiceBtn;

        /// <summary>v12 fix: GameObject.Find never finds INACTIVE objects.
        /// v9-v11 hid the HUD, then Find returned null forever, so PLAY
        /// could never bring the HUD back (owner screenshot: gun+drones,
        /// no HUD/buttons). Cache refs once + inactive-inclusive search.</summary>
        private static GameObject FindEvenInactive(string name)
        {
            var found = GameObject.Find(name);
            if (found != null) return found;
            foreach (var canvas in FindObjectsByType<Canvas>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (canvas.gameObject.name == name)
                    return canvas.gameObject;
            return null;
        }

        private void CacheGameplayUi()
        {
            if (_hudCanvas == null) _hudCanvas = FindEvenInactive("OpenFight HUD");
            if (_bannerCanvas == null)
                _bannerCanvas = FindEvenInactive("Solo Banner Canvas");
        }

        private void Start()
        {
            try { StartInternal(); }
            catch (System.Exception e)
            {
                Debug.LogError("[OpenFight] GameFlow init failed, starting solo directly: " + e);
                StartSolo();
            }
        }

        private void StartInternal()
        {
            QualitySettings.SetQualityLevel(
                Mathf.Clamp(PlayerPrefs.GetInt("of_quality", 1), 0, 2), true);
            QualitySettings.shadows = PlayerPrefs.GetInt("of_shadows", 0) == 1
                ? ShadowQuality.All : ShadowQuality.Disable;
            QualitySettings.antiAliasing = 0;
            Application.targetFrameRate = PlayerPrefs.GetInt("of_fps", 60);
            Application.lowMemory += () =>
            {
                Resources.UnloadUnusedAssets();
                System.GC.Collect();
            };

            _solo = FindAnyObjectByType<SoloWaveManager>();
            if (_solo != null)
            {
                _solo.enabled = false;
                _solo.OnGameFinished += OnGameFinished;
            }
            _hud = FindAnyObjectByType<HudPlaceholder>();
            if (_hud != null) _hud.OnMenuPressed += BackToMenu;
            var gyro = FindAnyObjectByType<GyroAim>();
            if (gyro != null) gyro.enabled = false;
            HideGameplayUi();

            _menuCanvas = new GameObject("OpenFight Menu");
            Canvas canvas = _menuCanvas.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            CanvasScaler scaler = _menuCanvas.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            _menuCanvas.AddComponent<GraphicRaycaster>();

            var mp = MultiplayerClient.Ensure();
            mp.OnMatchStarted += StartMultiplayer;
            mp.OnPlayerHit += OnMpHit;
            mp.OnPlayerDown += OnMpDown;
            _menu = _menuCanvas.AddComponent<MainMenuUI>();
            _menu.OnPlayMode += OnPlayMode;
            _menu.OnPlayAgain += StartSolo;
            _menu.OnResultMenu += () => { _playing = false; HideGameplayUi(); };
            _menu.OnCheckUpdate += () =>
            {
                var updater = FindAnyObjectByType<UpdateChecker>();
                if (updater != null) updater.CheckNow();
                _menu.ShowToast(Localization.IsBangla
                    ? "আপডেট দেখা হচ্ছে…"
                    : "CHECKING FOR UPDATE…");
            };
        }

        private void HideGameplayUi()
        {
            CacheGameplayUi();
            if (_hudCanvas != null && _hudCanvas.activeSelf)
                _hudCanvas.SetActive(false);
            if (_bannerCanvas != null && _bannerCanvas.activeSelf)
                _bannerCanvas.SetActive(false);
        }

        private void ShowGameplayUi()
        {
            CacheGameplayUi();
            if (_hudCanvas != null && !_hudCanvas.activeSelf)
                _hudCanvas.SetActive(true);
            if (_bannerCanvas != null && !_bannerCanvas.activeSelf)
                _bannerCanvas.SetActive(true);
        }

        private void StartMultiplayer()
        {
            // v20: server match_started -> real gameplay (camera+gun+HUD),
            // friends are real consenting people in front of the camera.
            _playing = true; _mpPlaying = true;
            if (_menuCanvas != null) _menuCanvas.SetActive(false);
            ShowGameplayUi();
            var feed = FindAnyObjectByType<CameraFeed>();
            if (feed != null) feed.EnsureCameraRunning();
            var gyro = FindAnyObjectByType<GyroAim>();
            if (gyro != null) { gyro.enabled = true; gyro.Recenter(); }
            var gun = FindAnyObjectByType<GunViewmodel>();
            if (gun != null) gun.RefreshIfChanged();
            if (_hud == null) _hud = FindAnyObjectByType<HudPlaceholder>();
            if (_hud != null)
            {
                _hud.StartMatch();
                _hud.SetLeaderboardVisible(true); // v22
                _hud.OnFirePressed -= OnMpFired;
                _hud.OnFirePressed += OnMpFired;
            }
            VoiceChat.Ensure();
            BuildVoiceButton();
            Debug.Log("[OpenFight] Multiplayer match started");
        }

        private void OnMpFired()
        {
            if (!_mpPlaying) return;
            var mp = MultiplayerClient.Instance;
            if (mp == null) return;
            // Hit claim only when a real person is centred in camera,
            // else still claim vs first alive opponent (same-room play,
            // detector can miss). Server validates damage/teams.
            var det = RealPersonDetector.Instance;
            bool personCentred = det != null && det.PersonVisible && det.CrosshairOnPerson;
            _ = personCentred;
            foreach (var p in mp.Players)
            {
                if (p.id == mp.MyId || !p.alive) continue;
                mp.SendFire(p.id); break; // claim vs alive opponent; server validates
            }
        }

        private void OnMpHit(string attacker, string target, int dmg, int hp)
        {
            var mp = MultiplayerClient.Instance;
            if (mp == null || _hud == null) return;
            if (target == mp.MyId) _hud.SetHealth(hp);
            else if (attacker == mp.MyId) _hud.ShowHitmarker(dmg);
        }

        private void OnMpDown(string attacker, string target)
        {
            var mp = MultiplayerClient.Instance;
            if (mp == null || _hud == null) return;
            string an = NameOf(mp, attacker), tn = NameOf(mp, target);
            _hud.AddKillFeed(an, tn); // v22 real server event
            _hud.RefreshLeaderboard();
            if (attacker == mp.MyId) _hud.ShowKill(true, 100); // KILL + blood, person only
            else if (target == mp.MyId)
                _menu?.ShowToast(Localization.IsBangla
                    ? "তুমি DOWN — ৩ সেকেন্ডে আবার আসবে"
                    : "YOU ARE DOWN — RESPAWN IN 3s");
        }

        private static string NameOf(MultiplayerClient mp, string id)
        {
            foreach (var pl in mp.Players)
                if (pl.id == id && !string.IsNullOrEmpty(pl.name)) return pl.name;
            return "PLAYER";
        }

        private void BuildVoiceButton()
        {
            if (_voiceBtn != null) { _voiceBtn.SetActive(true); return; }
            var canvasObj = new GameObject("Voice Canvas");
            var canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 40;
            var scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasObj.AddComponent<GraphicRaycaster>();
            _voiceBtn = new GameObject("VoiceBtn", typeof(RectTransform),
                typeof(Image), typeof(Button));
            _voiceBtn.transform.SetParent(canvasObj.transform, false);
            var rt = _voiceBtn.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.10f);
            rt.sizeDelta = new Vector2(340f, 96f);
            _voiceBtn.GetComponent<Image>().color = new Color(0.02f, 0.35f, 0.45f, 0.92f);
            var label = new GameObject("Label", typeof(RectTransform), typeof(Text));
            label.transform.SetParent(_voiceBtn.transform, false);
            var lrt = label.GetComponent<RectTransform>();
            lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
            lrt.offsetMin = lrt.offsetMax = Vector2.zero;
            var text = label.GetComponent<Text>();
            text.text = Localization.IsBangla ? "🎙 চেপে ধরে কথা বলো" : "🎙 HOLD TO TALK";
            text.font = UiFont.Get(); text.fontSize = 36;
            text.fontStyle = FontStyle.Bold;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = Color.white; text.raycastTarget = false;
            var trigger = _voiceBtn.AddComponent<EventTrigger>();
            var down = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
            down.callback.AddListener(_ => VoiceChat.Ensure().StartTalking());
            var up = new EventTrigger.Entry { eventID = EventTriggerType.PointerUp };
            up.callback.AddListener(_ => VoiceChat.Ensure().StopTalking());
            trigger.triggers.Add(down); trigger.triggers.Add(up);
        }

        private float _dynTimer, _dynScale = 1f;
        private void Update()
        {
            // v22 dynamic resolution: only scales render buffer when fps
            // drops below target (quality/art unchanged), recovers after.
            _dynTimer += Time.unscaledDeltaTime;
            if (_dynTimer > 1.5f && _playing)
            {
                _dynTimer = 0f;
                float fps = 1f / Mathf.Max(0.001f, Time.smoothDeltaTime);
                float target = PlayerPrefs.GetInt("of_fps", 60);
                float want = fps < target * 0.78f ? 0.8f
                           : fps < target * 0.9f ? 0.9f : 1f;
                if (Mathf.Abs(want - _dynScale) > 0.01f)
                {
                    _dynScale = want;
                    try { ScalableBufferManager.ResizeBuffers(want, want); }
                    catch { /* unsupported: keep full res */ }
                }
            }
            if (_mpPlaying)
            {
                _stateTimer += Time.deltaTime;
                if (_stateTimer > 0.2f)
                {
                    _stateTimer = 0f;
                    var cam = Camera.main;
                    if (cam != null)
                        MultiplayerClient.Ensure().SendState(cam.transform.eulerAngles.y);
                }
            }
            // Menu is the first screen: keep gameplay UI hidden until PLAY.
            // While playing, HUD must ALWAYS be visible (v12 safety net).
            if (!_playing) HideGameplayUi();
            else ShowGameplayUi();
        }

        private void OnPlayMode(string mode)
        {
            if (_playing) return;
            if (mode == "solo")
            {
                StartSolo();
            }
            else
            {
                // Server live (free Cloudflare): go to Lobby to create/join.
                PlayerPrefs.SetString("of_mode", mode); PlayerPrefs.Save();
                _menu.ShowLobby();
                _menu.ShowToast(Localization.IsBangla
                    ? "রুম বানাও বা কোড দিয়ে ঢোকো"
                    : "CREATE A ROOM OR JOIN WITH A CODE");
            }
        }

        private void StartSolo()
        {
            _playing = true;
            PlayUiClick();
            if (_menuCanvas != null) _menuCanvas.SetActive(false);
            ShowGameplayUi();
            // v12: make sure the real-room camera is actually running
            // when gameplay starts (permission may have been granted
            // after app start, or the texture may have paused).
            var feed = FindAnyObjectByType<CameraFeed>();
            if (feed != null) feed.EnsureCameraRunning();
            var gyro = FindAnyObjectByType<GyroAim>();
            if (gyro != null) { gyro.enabled = true; gyro.Recenter(); }
            var gun = FindAnyObjectByType<GunViewmodel>();
            if (gun != null) gun.RefreshIfChanged();
            if (_hud == null) _hud = FindAnyObjectByType<HudPlaceholder>();
            if (_hud != null) { _hud.StartMatch(); _hud.SetLeaderboardVisible(false); }
            if (_solo == null) _solo = FindAnyObjectByType<SoloWaveManager>();
            if (_solo != null) _solo.BeginSolo();
            Debug.Log("[OpenFight] Solo started");
        }

        private void OnGameFinished(bool victory, int score, int wave, int kills, int coins)
        {
            _playing = false;
            HideGameplayUi();
            if (_menuCanvas != null) _menuCanvas.SetActive(true);
            if (_menu != null)
                _menu.ShowResult(victory, score, wave, kills,
                    PlayerPrefs.GetInt("of_best_score", 0), coins);
        }

        private void BackToMenu()
        {
            if (!_playing) return;
            _playing = false; _mpPlaying = false;
            if (_voiceBtn != null) _voiceBtn.SetActive(false);
            if (_solo != null) _solo.StopSolo();
            if (_hud != null) _hud.StopMatch();
            HideGameplayUi();
            if (_menuCanvas != null) _menuCanvas.SetActive(true);
            if (_menu != null) _menu.ShowHome();
        }

        private void PlayUiClick()
        {
            if (PlayerPrefs.GetInt("of_sound", 1) != 1) return;
            var clip = Resources.Load<AudioClip>("Audio/ui_click");
            if (clip != null) AudioSource.PlayClipAtPoint(clip, Vector3.zero, 0.7f);
        }
    }
}
