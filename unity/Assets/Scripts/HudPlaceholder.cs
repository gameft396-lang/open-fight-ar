using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using OpenFight.Menu;

namespace OpenFight
{
    /// <summary>
    /// v19 HUD, built in code to the Gemini Solo HUD reference: circular
    /// radar top-left, WAVE/SCORE/timer glass chips top-centre, HP + ammo
    /// glass panel bottom-left, big orange FIRE / AIM / RELOAD circles
    /// bottom-right, PAUSE top-right with a pause overlay. Gemini art in
    /// Resources/UI/gemini/ is used when present; every piece falls back to
    /// the procedural sprites, so missing art never crashes the HUD.
    /// Gyro probe text is hidden by default — tiny DEBUG button toggles it.
    /// Style: dark navy glass, cyan #00E5FF accents, orange #FF7A00 primary.
    /// </summary>
    public class HudPlaceholder : MonoBehaviour
    {
        public int maxHealth = 500;
        public int magazineSize = 30;
        public float reloadSeconds = 1.2f;
        public float matchSeconds = 180f;

        public event Action OnFirePressed;
        public event Action<bool> OnAimChanged;
        public event Action OnReloadStarted;
        public event Action OnTimeUp;
        public event Action OnMenuPressed;
        public bool IsRunning { get; private set; }

        public int Health { get; private set; }
        public int Ammo { get; private set; }
        public int Score { get; private set; }
        public bool IsAiming { get; private set; }
        public bool IsReloading { get; private set; }
        public bool IsFireHeld { get; private set; }
        public int LastEnergyBonus { get; private set; }
        private float _nextShotTime;
        private int _burstLeft;
        private Text _killText;
        private float _killAlpha;

        private Text _waveText;
        private Text _healthText;
        private Text _ammoText;
        private Text _scoreText;
        private Text _timerText;
        private Text _warningText;
        private RectTransform _hpFill;
        private RectTransform _hpFillCyan;
        private GameObject _pauseOverlay;
        private Text _pauseInfoText;
        private bool _isPaused;
        private int _wave = 1;
        private int _kills;
        private int _dronesRemaining;
        public bool IsPaused => _isPaused;
        private Image[] _ammoPips;
        private GameObject _crosshairRoot;
        private Text _hitmarker;
        private Image _damageVignette;
        private Image _aimButtonImage;
        private float _timeLeft;
        private float _hitmarkerAlpha;
        private float _vignetteAlpha;
        private GameObject _gyroTextObject;
        // v22 multiplayer leaderboard + kill feed (real server data only)
        private GameObject _boardPanel;
        private Text _boardText;
        private Text _feedText;
        private readonly System.Collections.Generic.List<string> _feed =
            new System.Collections.Generic.List<string>();
        private float _boardTimer;
        private GameObject _statusTextObject;

        // v19 Gemini palette: navy glass rgba(8,18,32,0.88), cyan, orange
        private static readonly Color Emerald = new Color(1.00f, 0.478f, 0.00f, 1f); // orange primary (legacy name)
        private static readonly Color Cyan = new Color(0.00f, 0.898f, 1.00f, 1f);   // #00E5FF
        private static readonly Color Orange = new Color(1.00f, 0.478f, 0.00f, 1f);  // #FF7A00
        private static readonly Color Glass = new Color(0.031f, 0.071f, 0.125f, 0.88f);
        private static readonly Color GlassSoft = new Color(0.031f, 0.071f, 0.125f, 0.78f);
        private static readonly Color GlassEdge = new Color(0.00f, 0.898f, 1.00f, 0.65f);

        private Sprite _circleSprite;
        private Sprite _roundedSprite;
        private Sprite _fireSprite;
        private Sprite _aimSprite;
        // v19 Gemini art (Resources/UI/gemini/*); any of these may be null
        // until the art lands — all uses fall back to procedural sprites.
        private Sprite _radarSprite;
        private Sprite _panelGlassSprite;
        private Sprite _btnOrangeSprite;
        private Sprite _btnGlassSprite;
        private Sprite _chipDarkSprite;

        private void Awake()
        {
            Health = maxHealth;
            Ammo = magazineSize;
            Score = 0;
            _timeLeft = matchSeconds;
            _circleSprite = MakeCircleSprite();
            _roundedSprite = MakeRoundedSprite();
            // v19 Gemini art first, older premium art next, procedural last.
            // LoadUiSprite is Resources.Load<Texture2D>(path) + Sprite.Create
            // and returns null when the texture is absent (no crash).
            _radarSprite = LoadUiSprite("UI/gemini/radar");
            _panelGlassSprite = LoadUiSprite("UI/gemini/panel_glass");
            _btnOrangeSprite = LoadUiSprite("UI/gemini/btn_orange");
            _btnGlassSprite = LoadUiSprite("UI/gemini/btn_glass");
            _chipDarkSprite = LoadUiSprite("UI/gemini/chip_dark");
            _fireSprite = LoadUiSprite("UI/gemini/fire_btn")
                       ?? LoadUiSprite("UI/btn_fire_v17") ?? LoadUiSprite("UI/btn_fire_premium")
                       ?? LoadUiSprite("UI/btn_fire_v16") ?? LoadUiSprite("UI/btn_fire_v13");
            _aimSprite = LoadUiSprite("UI/gemini/aim_btn")
                       ?? LoadUiSprite("UI/btn_aim_v17") ?? LoadUiSprite("UI/btn_aim_premium")
                       ?? LoadUiSprite("UI/btn_aim_v16") ?? LoadUiSprite("UI/btn_aim_v13");
            BuildHud();
            RefreshTexts();
        }

        private void Start()
        {
            // Hide debug/status text by default (DEBUG button brings it back).
            var gyro = GameObject.Find("GyroText");
            if (gyro != null) { _gyroTextObject = gyro; gyro.SetActive(false); }
            var status = GameObject.Find("StatusText");
            if (status != null) _statusTextObject = status;
            // v12: CameraFeed owns the status line (shown until the
            // camera feed is visible); do not auto-hide it here.
        }

        private void Update()
        {
            // v22: leaderboard refresh 2x/sec while shown (cheap, no allocs
            // beyond the small sorted copy)
            if (_boardPanel != null && _boardPanel.activeSelf)
            {
                _boardTimer -= Time.deltaTime;
                if (_boardTimer <= 0f) { _boardTimer = 0.5f; RefreshLeaderboard(); }
            }
            // v14: bullets ONLY while FIRE is physically held (auto/burst),
            // or once per press (semi/pump/bolt). No press = no bullet, ever.
            if (IsFireHeld && IsRunning && Time.time >= _nextShotTime)
            {
                var w = WeaponCatalog.Equipped;
                float interval = 60f / Mathf.Max(30, w.Rpm);
                if (w.FireMode == "auto") { Fire(); _nextShotTime = Time.time + interval; }
                else if (w.FireMode == "burst" && _burstLeft > 0)
                { Fire(); _burstLeft--; _nextShotTime = Time.time + interval; }
            }
            if (_killAlpha > 0f && _killText != null)
            {
                _killAlpha = Mathf.Max(0f, _killAlpha - Time.deltaTime * 0.9f);
                SetTextAlpha(_killText, _killAlpha);
                _killText.rectTransform.anchoredPosition =
                    new Vector2(0f, 150f + (1f - _killAlpha) * 60f);
            }
            if (IsRunning && _timeLeft > 0f)
            {
                _timeLeft = Mathf.Max(0f, _timeLeft - Time.deltaTime);
                if (_timeLeft <= 0f) { IsRunning = false; OnTimeUp?.Invoke(); }
                if (_timerText != null)
                {
                    int t = Mathf.CeilToInt(_timeLeft);
                    _timerText.text = (t / 60).ToString("00") + ":" + (t % 60).ToString("00");
                    _timerText.color = _timeLeft <= 30f ? new Color(0.92f, 0.22f, 0.2f) : Color.white;
                }
            }

            if (_hitmarkerAlpha > 0f)
            {
                _hitmarkerAlpha = Mathf.Max(0f, _hitmarkerAlpha - Time.deltaTime * 2.2f);
                SetTextAlpha(_hitmarker, _hitmarkerAlpha);
            }
            if (_vignetteAlpha > 0f && _damageVignette != null)
            {
                _vignetteAlpha = Mathf.Max(0f, _vignetteAlpha - Time.deltaTime * 1.4f);
                Color c = _damageVignette.color;
                c.a = _vignetteAlpha;
                _damageVignette.color = c;
            }
            if (_warningText != null && Ammo <= 5 && !IsReloading)
            {
                float pulse = 0.55f + 0.45f * Mathf.Sin(Time.time * 7f);
                SetTextAlpha(_warningText, pulse);
            }
        }

        public void Fire()
        {
            if (!IsRunning || IsReloading) return;
            if (Ammo <= 0)
            {
                StartCoroutine(Reload());
                return;
            }
            Ammo--;
            RefreshTexts();
            OnFirePressed?.Invoke();
            if (Ammo == 0)
                StartCoroutine(Reload());
        }

        public void OnFireDown()
        {
            if (!IsRunning || IsFireHeld) return;
            IsFireHeld = true;
            var w = WeaponCatalog.Equipped;
            _nextShotTime = Time.time;
            if (w.FireMode == "burst") _burstLeft = 3;
            else if (w.FireMode != "auto") Fire(); // semi/pump/bolt/launcher: 1 shot per press
        }
        public void OnFireUp() { IsFireHeld = false; _burstLeft = 0; }
        private void OnDisable()
        {
            OnFireUp();
            if (_isPaused) // never leave the game frozen at timeScale 0
            {
                _isPaused = false;
                Time.timeScale = 1f;
                if (_pauseOverlay != null) _pauseOverlay.SetActive(false);
            }
        }

        /// <summary>v14: person kill shows KILL + blood (caller); drone shows DRONE DOWN, no blood.</summary>
        /// v22: show/hide multiplayer leaderboard.
        public void SetLeaderboardVisible(bool on)
        {
            if (_boardPanel != null) _boardPanel.SetActive(on);
            if (on) RefreshLeaderboard();
            else { _feed.Clear(); if (_feedText != null) _feedText.text = ""; }
        }

        /// v22: real server players, sorted by score then kills.
        public void RefreshLeaderboard()
        {
            var mp = MultiplayerClient.Instance;
            if (_boardText == null || mp == null) return;
            var players = new System.Collections.Generic.List<
                MultiplayerClient.PlayerInfo>(mp.Players);
            players.Sort((a, b) => b.score != a.score
                ? b.score.CompareTo(a.score) : b.kills.CompareTo(a.kills));
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < players.Count && i < 6; i++)
            {
                var pl = players[i];
                string nm = string.IsNullOrEmpty(pl.name) ? "PLAYER" : pl.name;
                if (nm.Length > 12) nm = nm.Substring(0, 12);
                string row = (i + 1) + ". " + nm + "  <color=#00E5FF>" +
                    pl.score + "</color>  K" + pl.kills +
                    (pl.alive ? "" : "  <color=#FF5544>DOWN</color>");
                if (pl.id == mp.MyId)
                    row = "<color=#FF7A00>" + row + "</color>";
                sb.AppendLine(row);
            }
            _boardText.text = players.Count == 0
                ? "Waiting for players..." : sb.ToString();
        }

        /// v22: kill feed line from real server down event.
        public void AddKillFeed(string attackerName, string targetName)
        {
            _feed.Insert(0, "<color=#FF7A00>" + attackerName +
                "</color>  ✕  " + targetName);
            while (_feed.Count > 4) _feed.RemoveAt(_feed.Count - 1);
            if (_feedText != null) _feedText.text = string.Join("\n", _feed);
        }

        public void ShowKill(bool isPerson, int bonus)
        {
            if (_killText == null) return;
            _killText.text = isPerson ? ("KILL  +" + bonus) : ("DRONE DOWN  +" + bonus);
            _killText.color = isPerson
                ? new Color(1f, 0.25f, 0.18f, 1f)
                : new Color(1f, 0.62f, 0.10f, 1f);
            _killAlpha = 1f;
            SetTextAlpha(_killText, 1f);
            var kc = Resources.Load<AudioClip>("Audio/premium_kill_confirm");
            if (kc != null && PlayerPrefs.GetInt("of_sound", 1) == 1)
                AudioSource.PlayClipAtPoint(kc, Vector3.zero, 0.7f);
        }

        public void RequestReload()
        {
            if (!IsReloading && Ammo < magazineSize)
                StartCoroutine(Reload());
        }

        public IEnumerator Reload()
        {
            if (IsReloading) yield break;
            IsReloading = true;
            OnReloadStarted?.Invoke();
            if (_ammoText != null) _ammoText.text = "RELOADING";
            if (_warningText != null) _warningText.text = "";
            yield return new WaitForSeconds(reloadSeconds);
            Ammo = magazineSize;
            IsReloading = false;
            RefreshTexts();
        }

        public void ToggleAim()
        {
            IsAiming = !IsAiming;
            if (_crosshairRoot != null)
                _crosshairRoot.transform.localScale = IsAiming ? Vector3.one * 0.62f : Vector3.one;
            if (_aimButtonImage != null)
                _aimButtonImage.color = IsAiming
                    ? new Color(0.55f, 1f, 1f, 1f)
                    : Color.white;
            var ads = Resources.Load<AudioClip>("Audio/premium_aim_ads");
            if (ads != null && PlayerPrefs.GetInt("of_sound", 1) == 1)
                AudioSource.PlayClipAtPoint(ads, Vector3.zero, 0.6f);
            OnAimChanged?.Invoke(IsAiming);
        }

        public void StartMatch()
        {
            ClosePause();
            OnFireUp();
            magazineSize = WeaponCatalog.EffectiveMag(WeaponCatalog.Equipped); // v22 extended mag
            LastEnergyBonus = StoreState.ConsumeEnergyBonus();
            maxHealth = 500 + StoreState.PassHpBonus + LastEnergyBonus;
            Health = maxHealth; Ammo = magazineSize; Score = 0;
            _timeLeft = matchSeconds; IsReloading = false;
            if (IsAiming) ToggleAim();
            IsRunning = true;
            RefreshTexts();
        }
        public void StopMatch() { ClosePause(); IsRunning = false; OnFireUp(); }
        public void SetWaveInfo(int wave, int kills, int remaining)
        {
            _wave = wave; _kills = kills; _dronesRemaining = remaining;
            if (_waveText != null)
                _waveText.text = "WAVE <color=#FF7A00>" + wave + "</color>  •  KILLS " +
                                 kills + "  •  DRONES " + remaining;
        }

        public void ShowHitmarker(int damage)
        {
            Score += damage;
            _hitmarkerAlpha = 1f;
            SetTextAlpha(_hitmarker, 1f);
            RefreshTexts();
        }

        public void SetHealth(int value)
        {
            int old = Health;
            Health = Mathf.Clamp(value, 0, maxHealth);
            if (Health < old) _vignetteAlpha = 0.55f;
            RefreshTexts();
        }

        private void RefreshTexts()
        {
            if (_healthText != null)
                _healthText.text = "<color=#FF7A00>HP</color>  " + Health +
                    " <size=28><color=#9FD8E8>/ " + maxHealth + "</color></size>";
            float frac = maxHealth > 0 ? (float)Health / maxHealth : 0f;
            // orange bar with a cyan tip, like the Gemini reference
            if (_hpFillCyan != null) _hpFillCyan.anchorMax = new Vector2(frac, 1f);
            if (_hpFill != null) _hpFill.anchorMax = new Vector2(frac * 0.82f, 1f);
            if (_ammoText != null && !IsReloading)
                _ammoText.text = Ammo +
                    " <size=36><color=#9FD8E8>/ " + magazineSize + "</color></size>";
            if (_ammoPips != null)
            {
                for (int i = 0; i < _ammoPips.Length; i++)
                {
                    if (_ammoPips[i] == null) continue;
                    _ammoPips[i].gameObject.SetActive(i < magazineSize);
                    _ammoPips[i].color = i < Ammo
                        ? (Ammo <= 5 ? new Color(1f, 0.4f, 0.3f, 0.95f) : Emerald)
                        : new Color(0.25f, 0.42f, 0.52f, 0.55f);
                }
            }
            if (_warningText != null && !IsReloading)
                _warningText.text = Ammo == 0 ? "NO AMMO" : (Ammo <= 5 ? "LOW AMMO" : "");
            if (_scoreText != null)
                _scoreText.text = "SCORE  <color=#00E5FF>" + Score.ToString("#,##0") + "</color>";
        }

        private static Sprite LoadUiSprite(string path)
        {
            var tex = Resources.Load<Texture2D>(path);
            if (tex == null) return null;
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height),
                new Vector2(0.5f, 0.5f));
        }

        // ---------- procedural sprites ----------

        private static Sprite MakeCircleSprite()
        {
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];
            float c = size / 2f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c;
                float a = Mathf.Clamp01((1f - d) * 24f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        private static Sprite MakeRoundedSprite()
        {
            const int size = 64;
            const float radius = 14f;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(radius - x, x - (size - 1 - radius), 0f);
                float dy = Mathf.Max(radius - y, y - (size - 1 - radius), 0f);
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(radius - d + 0.5f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f),
                100f, 0, SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        }

        // ---------- code-built UI ----------

        private void BuildHud()
        {
            if (FindAnyObjectByType<EventSystem>() == null)
            {
                var eventSystem = new GameObject("EventSystem");
                eventSystem.AddComponent<EventSystem>();
                eventSystem.AddComponent<StandaloneInputModule>();
            }

            var canvasObject = new GameObject("OpenFight HUD");
            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasObject.AddComponent<GraphicRaycaster>();
            Transform root = canvasObject.transform;

            // Damage vignette (full screen, red edges via large soft circle)
            _damageVignette = MakeImage(root, "DamageVignette", new Color(0.9f, 0.08f, 0.05f, 0f),
                new Vector2(0.5f, 0.5f), new Vector2(2600f, 1500f), _circleSprite);
            _damageVignette.raycastTarget = false;

            // ---- Top-left: circular radar, MENU + tiny DEBUG under it ----
            BuildRadar(root);
            Button menuButton = MakeRectButton(root, "MENU", new Vector2(0f, 1f),
                new Vector2(110f, -325f), new Vector2(160f, 58f),
                Glass, Color.white, 30, _btnGlassSprite);
            menuButton.onClick.AddListener(() => OnMenuPressed?.Invoke());

            // ---- Top-centre: WAVE / SCORE / timer glass chips ----
            _waveText = MakeChip(root, "WaveChip", new Vector2(0.5f, 1f),
                new Vector2(-264f, -62f), new Vector2(500f, 76f),
                "WAVE <color=#FF7A00>1</color>", 30, Color.white);
            _scoreText = MakeChip(root, "ScoreChip", new Vector2(0.5f, 1f),
                new Vector2(160f, -62f), new Vector2(320f, 76f),
                "SCORE  <color=#00E5FF>0</color>", 38, Color.white);
            _timerText = MakeChip(root, "TimerChip", new Vector2(0.5f, 1f),
                new Vector2(424f, -62f), new Vector2(180f, 76f),
                "03:00", 38, Color.white);

            // ---- Top-right: PAUSE ----
            Button pauseButton = MakeCircleButton(root, "||", new Vector2(1f, 1f),
                new Vector2(-78f, -78f), 96f, GlassSoft, Color.white, 42, null, Cyan);
            pauseButton.gameObject.name = "PauseButton";
            pauseButton.onClick.AddListener(OpenPause);

            // ---- Bottom-left: HP + ammo glass panel ----
            Transform hpPanel = MakePanel(root, "HpPanel", new Vector2(0f, 0f),
                new Vector2(275f, 160f), new Vector2(470f, 240f), _panelGlassSprite);
            _healthText = MakeText(hpPanel, "Health", "HP", 52, Color.white,
                new Vector2(0f, 1f), new Vector2(28f, -16f), TextAnchor.UpperLeft);
            var hpBg = MakeImage(hpPanel, "HpBarBg", new Color(0.04f, 0.10f, 0.16f, 0.95f),
                new Vector2(0.5f, 0.5f), new Vector2(410f, 22f), _roundedSprite);
            hpBg.rectTransform.anchoredPosition = new Vector2(0f, 30f);
            hpBg.type = Image.Type.Sliced;
            var hpBgOutline = hpBg.gameObject.AddComponent<Outline>();
            hpBgOutline.effectColor = new Color(0f, 0.898f, 1f, 0.35f);
            hpBgOutline.effectDistance = new Vector2(1f, -1f);
            _hpFillCyan = MakeHpFill(hpBg.transform, "HpBarFillCyan", Cyan);
            _hpFill = MakeHpFill(hpBg.transform, "HpBarFill", Orange);
            _ammoText = MakeText(hpPanel, "Ammo", "30 / 30", 64, Color.white,
                new Vector2(0f, 0f), new Vector2(28f, 50f), TextAnchor.LowerLeft);
            _warningText = MakeText(hpPanel, "Warning", "", 28, new Color(1f, 0.4f, 0.3f),
                new Vector2(1f, 0f), new Vector2(-24f, 58f), TextAnchor.LowerRight);
            _ammoPips = new Image[75];
            for (int i = 0; i < 75; i++)
            {
                var pip = MakeImage(hpPanel, "Pip" + i, Emerald,
                    new Vector2(0f, 0f), new Vector2(4f, 18f), _roundedSprite);
                pip.type = Image.Type.Sliced;
                pip.rectTransform.pivot = new Vector2(0f, 0f);
                pip.rectTransform.anchoredPosition = new Vector2(28f + i * 5.2f, 20f);
                _ammoPips[i] = pip;
            }

            // ---- Centre crosshair: cyan lines, white inner ticks, orange dot ----
            _crosshairRoot = new GameObject("Crosshair");
            _crosshairRoot.transform.SetParent(root, false);
            var chRect = _crosshairRoot.AddComponent<RectTransform>();
            chRect.anchorMin = chRect.anchorMax = new Vector2(0.5f, 0.5f);
            chRect.sizeDelta = new Vector2(90f, 90f);
            MakeCrossLine(_crosshairRoot.transform, new Vector2(0f, 32f), new Vector2(5f, 28f), Cyan);
            MakeCrossLine(_crosshairRoot.transform, new Vector2(0f, -32f), new Vector2(5f, 28f), Cyan);
            MakeCrossLine(_crosshairRoot.transform, new Vector2(-32f, 0f), new Vector2(28f, 5f), Cyan);
            MakeCrossLine(_crosshairRoot.transform, new Vector2(32f, 0f), new Vector2(28f, 5f), Cyan);
            MakeCrossLine(_crosshairRoot.transform, new Vector2(0f, 13f), new Vector2(3f, 9f), Color.white);
            MakeCrossLine(_crosshairRoot.transform, new Vector2(0f, -13f), new Vector2(3f, 9f), Color.white);
            MakeCrossLine(_crosshairRoot.transform, new Vector2(-13f, 0f), new Vector2(9f, 3f), Color.white);
            MakeCrossLine(_crosshairRoot.transform, new Vector2(13f, 0f), new Vector2(9f, 3f), Color.white);
            var dot = MakeImage(_crosshairRoot.transform, "Dot", Orange,
                new Vector2(0.5f, 0.5f), new Vector2(8f, 8f), _circleSprite);
            dot.raycastTarget = false;

            _hitmarker = MakeText(root, "Hitmarker", "X", 58, new Color(1f, 0.46f, 0.04f, 0f),
                new Vector2(0.5f, 0.5f), Vector2.zero, TextAnchor.MiddleCenter);
            _killText = MakeText(root, "KillText", "", 64, new Color(1f, 0.62f, 0.10f, 0f),
                new Vector2(0.5f, 0.5f), new Vector2(0f, 150f), TextAnchor.MiddleCenter);

            // ---- Bottom-right: AIM, big orange FIRE, RELOAD above AIM ----
            Button aimButton = MakeCircleButton(root, "AIM", new Vector2(1f, 0f),
                new Vector2(-445f, 150f), 185f, GlassSoft, Color.white, 46,
                _aimSprite, Cyan);
            _aimButtonImage = aimButton.GetComponent<Image>();
            aimButton.onClick.AddListener(ToggleAim);

            Button fireButton = MakeCircleButton(root, "FIRE", new Vector2(1f, 0f),
                new Vector2(-175f, 185f), 270f, new Color(1f, 0.478f, 0f, 0.92f),
                Color.white, 56, _fireSprite, Orange);
            // Fire only while physically held (unchanged behaviour).
            var fireTrigger = fireButton.gameObject.AddComponent<EventTrigger>();
            var down = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
            down.callback.AddListener(_ => OnFireDown());
            fireTrigger.triggers.Add(down);
            var up = new EventTrigger.Entry { eventID = EventTriggerType.PointerUp };
            up.callback.AddListener(_ => OnFireUp());
            fireTrigger.triggers.Add(up);
            var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            exit.callback.AddListener(_ => OnFireUp());
            fireTrigger.triggers.Add(exit);

            Button reloadButton = MakeCircleButton(root, "RELOAD", new Vector2(1f, 0f),
                new Vector2(-445f, 335f), 140f, GlassSoft, Color.white, 30, null, Cyan);
            reloadButton.onClick.AddListener(RequestReload);

            // ---- v22: multiplayer leaderboard (top-left, under radar) ----
            Transform board = MakePanel(root, "Leaderboard", new Vector2(0f, 1f),
                new Vector2(215f, -560f), new Vector2(390f, 300f), _panelGlassSprite);
            _boardPanel = board.gameObject;
            var boardTitle = MakeText(board, "BoardTitle", "LEADERBOARD", 30,
                Orange, new Vector2(0.5f, 1f), new Vector2(0f, -12f),
                TextAnchor.UpperCenter);
            boardTitle.rectTransform.sizeDelta = new Vector2(370f, 42f);
            _boardText = MakeText(board, "BoardRows", "", 27, Color.white,
                new Vector2(0f, 1f), new Vector2(24f, -58f), TextAnchor.UpperLeft);
            _boardText.rectTransform.sizeDelta = new Vector2(350f, 230f);
            _boardText.supportRichText = true;
            _boardPanel.SetActive(false);
            // Kill feed top-right under pause
            _feedText = MakeText(root, "KillFeed", "", 28, Color.white,
                new Vector2(1f, 1f), new Vector2(-28f, -150f),
                TextAnchor.UpperRight);
            _feedText.rectTransform.sizeDelta = new Vector2(560f, 170f);
            _feedText.supportRichText = true;
            var feedShadow = _feedText.gameObject.AddComponent<Shadow>();
            feedShadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
            feedShadow.effectDistance = new Vector2(2f, -2f);

            // ---- Pause overlay (built last, sits on top; hidden) ----
            BuildPauseOverlay(root);
        }

        private RectTransform MakeHpFill(Transform parent, string name, Color color)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            Image fill = obj.AddComponent<Image>();
            fill.sprite = _roundedSprite;
            fill.type = Image.Type.Sliced;
            fill.color = color;
            fill.raycastTarget = false;
            RectTransform rect = fill.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            return rect;
        }

        private void BuildRadar(Transform root)
        {
            var anchor = new Vector2(0f, 1f);
            var centre = new Vector2(165f, -165f);
            if (_radarSprite != null)
            {
                var radar = MakeImage(root, "Radar", Color.white, anchor,
                    new Vector2(250f, 250f), _radarSprite);
                radar.rectTransform.anchoredPosition = centre;
                return;
            }
            // Procedural fallback radar: cyan ring, navy glass disc, grid
            // rings, sweep line, centre dot and one orange blip.
            var ring = MakeImage(root, "RadarRing", new Color(0f, 0.898f, 1f, 0.55f),
                anchor, new Vector2(262f, 262f), _circleSprite);
            ring.rectTransform.anchoredPosition = centre;
            var disc = MakeImage(root, "Radar", Glass, anchor,
                new Vector2(250f, 250f), _circleSprite);
            disc.rectTransform.anchoredPosition = centre;
            foreach (float d in new[] { 180f, 115f })
            {
                var grid = MakeImage(root, "RadarGrid", new Color(0f, 0.898f, 1f, 0.10f),
                    anchor, new Vector2(d, d), _circleSprite);
                grid.rectTransform.anchoredPosition = centre;
            }
            var hLine = MakeImage(root, "RadarH", new Color(0f, 0.898f, 1f, 0.35f),
                anchor, new Vector2(230f, 2f), null);
            hLine.rectTransform.anchoredPosition = centre;
            var vLine = MakeImage(root, "RadarV", new Color(0f, 0.898f, 1f, 0.35f),
                anchor, new Vector2(2f, 230f), null);
            vLine.rectTransform.anchoredPosition = centre;
            var sweep = MakeImage(root, "RadarSweep", new Color(0f, 0.898f, 1f, 0.80f),
                anchor, new Vector2(115f, 3f), null);
            sweep.rectTransform.pivot = new Vector2(0f, 0.5f);
            sweep.rectTransform.anchoredPosition = centre;
            sweep.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 35f);
            var blip = MakeImage(root, "RadarBlip", Orange, anchor,
                new Vector2(14f, 14f), _circleSprite);
            blip.rectTransform.anchoredPosition = centre + new Vector2(55f, 40f);
            var centreDot = MakeImage(root, "RadarDot", Cyan, anchor,
                new Vector2(10f, 10f), _circleSprite);
            centreDot.rectTransform.anchoredPosition = centre;
        }

        private void BuildPauseOverlay(Transform root)
        {
            var dim = MakeImage(root, "PauseOverlay",
                new Color(0.01f, 0.03f, 0.06f, 0.72f),
                new Vector2(0.5f, 0.5f), new Vector2(1920f, 1080f), null);
            dim.raycastTarget = true; // blocks HUD buttons underneath
            RectTransform dimRect = dim.rectTransform;
            dimRect.anchorMin = Vector2.zero;
            dimRect.anchorMax = Vector2.one;
            dimRect.offsetMin = Vector2.zero;
            dimRect.offsetMax = Vector2.zero;
            _pauseOverlay = dim.gameObject;

            Transform panel = MakePanel(_pauseOverlay.transform, "PausePanel",
                new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(640f, 760f),
                _panelGlassSprite);
            var brand = MakeText(panel, "Brand", "O P E N   F I G H T", 30, Cyan,
                new Vector2(0.5f, 0.5f), new Vector2(0f, 300f), TextAnchor.MiddleCenter);
            brand.rectTransform.sizeDelta = new Vector2(600f, 50f);
            brand.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            var title = MakeText(panel, "Paused", "PAUSED", 84, Color.white,
                new Vector2(0.5f, 0.5f), new Vector2(0f, 232f), TextAnchor.MiddleCenter);
            title.rectTransform.sizeDelta = new Vector2(600f, 110f);
            title.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _pauseInfoText = MakeChip(panel, "PauseInfo", new Vector2(0.5f, 0.5f),
                new Vector2(0f, 142f), new Vector2(520f, 72f),
                "SCORE  <color=#00E5FF>0</color>    •    WAVE <color=#FF7A00>1</color>",
                36, Color.white);
            Button resumeButton = MakeRectButton(panel, "RESUME", new Vector2(0.5f, 0.5f),
                new Vector2(0f, 32f), new Vector2(520f, 104f),
                Orange, Color.white, 44, _btnOrangeSprite);
            resumeButton.onClick.AddListener(ClosePause);
            Button quitButton = MakeRectButton(panel, "QUIT TO MENU", new Vector2(0.5f, 0.5f),
                new Vector2(0f, -98f), new Vector2(520f, 96f),
                Glass, Color.white, 40, _btnGlassSprite);
            quitButton.onClick.AddListener(() =>
            {
                ClosePause(); // restores Time.timeScale before leaving
                OnMenuPressed?.Invoke();
            });
            _pauseOverlay.SetActive(false);
        }

        private void OpenPause()
        {
            if (_isPaused || _pauseOverlay == null) return;
            _isPaused = true;
            OnFireUp();
            if (_pauseInfoText != null)
                _pauseInfoText.text = "SCORE  <color=#00E5FF>" +
                    Score.ToString("#,##0") + "</color>    •    WAVE <color=#FF7A00>" +
                    _wave + "</color>";
            _pauseOverlay.SetActive(true);
            Time.timeScale = 0f;
        }

        private void ClosePause()
        {
            if (!_isPaused) return;
            _isPaused = false;
            if (_pauseOverlay != null) _pauseOverlay.SetActive(false);
            Time.timeScale = 1f;
        }

        private void MakeCrossLine(Transform parent, Vector2 pos, Vector2 size, Color color)
        {
            var line = MakeImage(parent, "CrossLine", color, new Vector2(0.5f, 0.5f), size, null);
            line.rectTransform.anchoredPosition = pos;
            line.raycastTarget = false;
            var shadow = line.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
            shadow.effectDistance = new Vector2(1.5f, -1.5f);
        }

        private Transform MakePanel(Transform parent, string name, Vector2 anchor,
            Vector2 anchoredPosition, Vector2 size, Sprite sprite = null)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            Image image = obj.AddComponent<Image>();
            image.sprite = sprite != null ? sprite : _roundedSprite;
            image.type = Image.Type.Sliced;
            image.color = sprite != null ? Color.white : Glass;
            image.raycastTarget = false;
            RectTransform rect = image.rectTransform;
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = size;
            if (sprite == null) // art panels carry their own edge
            {
                var outline = obj.AddComponent<Outline>();
                outline.effectColor = GlassEdge;
                outline.effectDistance = new Vector2(2f, -2f);
            }
            return obj.transform;
        }

        /// <summary>Dark glass chip with centred text; returns the Text.</summary>
        private Text MakeChip(Transform parent, string name, Vector2 anchor,
            Vector2 anchoredPosition, Vector2 size, string content, int fontSize, Color color)
        {
            Transform chip = MakePanel(parent, name, anchor, anchoredPosition, size,
                _chipDarkSprite);
            Text text = MakeText(chip, "Label", content, fontSize, color,
                new Vector2(0.5f, 0.5f), Vector2.zero, TextAnchor.MiddleCenter);
            text.rectTransform.sizeDelta = size;
            text.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            return text;
        }

        /// <summary>Rectangular glass/orange button (MENU, RESUME, QUIT...).</summary>
        private Button MakeRectButton(Transform parent, string label, Vector2 anchor,
            Vector2 anchoredPosition, Vector2 size, Color background, Color labelColor,
            int fontSize, Sprite sprite = null)
        {
            var obj = new GameObject(label + "Button");
            obj.transform.SetParent(parent, false);
            Image image = obj.AddComponent<Image>();
            image.sprite = sprite != null ? sprite : _roundedSprite;
            image.type = Image.Type.Sliced;
            image.color = sprite != null ? Color.white : background;
            Button button = obj.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.pressedColor = new Color(1f, 0.75f, 0.5f, 0.95f);
            colors.highlightedColor = sprite != null ? Color.white : background;
            button.colors = colors;
            RectTransform rect = image.rectTransform;
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = size;
            if (sprite == null)
            {
                var outline = obj.AddComponent<Outline>();
                outline.effectColor = GlassEdge;
                outline.effectDistance = new Vector2(1.5f, -1.5f);
            }
            Text text = MakeText(obj.transform, "Label", label, fontSize, labelColor,
                new Vector2(0.5f, 0.5f), Vector2.zero, TextAnchor.MiddleCenter);
            text.rectTransform.sizeDelta = size;
            text.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            return button;
        }

        private static Font BuiltinFont()
        {
            return UiFont.Get();
        }

        private static Text MakeText(Transform parent, string name, string content, int size,
            Color color, Vector2 anchor, Vector2 anchoredPosition, TextAnchor alignment)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            Text text = obj.AddComponent<Text>();
            text.text = content;
            text.font = BuiltinFont();
            text.fontSize = size;
            text.fontStyle = FontStyle.Bold;
            text.color = color;
            text.alignment = alignment;
            text.raycastTarget = false;
            var shadow = obj.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
            shadow.effectDistance = new Vector2(2f, -2f);
            RectTransform rect = text.rectTransform;
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = anchor;
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = new Vector2(700f, 80f);
            return text;
        }

        private static Image MakeImage(Transform parent, string name, Color color,
            Vector2 anchor, Vector2 size, Sprite sprite)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            Image image = obj.AddComponent<Image>();
            if (sprite != null) image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
            RectTransform rect = image.rectTransform;
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = size;
            return image;
        }

        private Button MakeCircleButton(Transform parent, string label, Vector2 anchor,
            Vector2 anchoredPosition, float diameter, Color background, Color labelColor, int fontSize,
            Sprite sprite = null, Color? ringColor = null)
        {
            var obj = new GameObject(label + "Button");
            obj.transform.SetParent(parent, false);
            Image image = obj.AddComponent<Image>();
            image.sprite = sprite != null ? sprite : _circleSprite;
            image.color = sprite != null ? Color.white : background;
            Button button = obj.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.pressedColor = new Color(1f, 0.62f, 0.25f, 0.95f);
            colors.highlightedColor = background;
            button.colors = colors;
            RectTransform rect = image.rectTransform;
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = new Vector2(diameter, diameter);

            // Neon ring (plain buttons only; art sprite has its own)
            if (sprite == null)
            {
            var ringObj = new GameObject("Ring");
            ringObj.transform.SetParent(obj.transform, false);
            Image ring = ringObj.AddComponent<Image>();
            ring.sprite = _circleSprite;
            Color rc = ringColor ?? labelColor;
            ring.color = new Color(rc.r, rc.g, rc.b, 0.45f);
            ring.raycastTarget = false;
            RectTransform ringRect = ring.rectTransform;
            ringRect.anchorMin = Vector2.zero;
            ringRect.anchorMax = Vector2.one;
            ringRect.offsetMin = new Vector2(-7f, -7f);
            ringRect.offsetMax = new Vector2(7f, 7f);
            ringObj.transform.SetAsFirstSibling();
            }

            Text text = MakeText(obj.transform, "Label", label, fontSize, labelColor,
                new Vector2(0.5f, 0.5f), Vector2.zero, TextAnchor.MiddleCenter);
            text.rectTransform.sizeDelta = new Vector2(diameter, diameter);
            text.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            return button;
        }

        private static void SetTextAlpha(Text text, float alpha)
        {
            if (text == null) return;
            Color c = text.color;
            c.a = alpha;
            text.color = c;
        }
    }
}
