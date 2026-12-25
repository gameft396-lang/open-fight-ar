using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using OpenFight.Menu;

namespace OpenFight
{
    /// <summary>
    /// Sector 3: Solo drone mode. Waves of drones spawn in front of the
    /// camera (real room behind them), player shoots with the Sector 2 gun:
    /// every FIRE does a centre-screen raycast — hit drone takes damage,
    /// HUD hitmarker + score, kill gives bonus. Drones shoot back and drain
    /// player HP (500). Wave clear -> next wave, harder. Every 5th wave a
    /// big boss drone. HP 0 -> game over banner + tap FIRE to restart.
    ///
    /// Merge note: uses only existing HudPlaceholder public API
    /// (OnFirePressed, ShowHitmarker, SetHealth, Health) — no HUD edits.
    /// Add this component to one empty GameObject in the scene; it finds
    /// Camera + HUD itself.
    /// </summary>
    public class SoloWaveManager : MonoBehaviour
    {
        [Header("Wave tuning")]
        public int baseDronesPerWave = 3;
        public int dronesGrowthPerWave = 1;
        public int maxAliveAtOnce = 1; // v20 owner: ONE drone at a time
        public int droneBaseHealth = 100;
        public int droneHealthGrowth = 25;
        public int gunDamagePerShot = 34;      // 3 shots per normal drone
        public int killScoreBonus = 150;
        public int bossEveryWaves = 5;
        public float spawnDistance = 3.1f;
        public float secondsBetweenWaves = 3f;

        /// <summary>v10: victory, score, wave, kills, coinsEarned</summary>
        public event System.Action<bool, int, int, int, int> OnGameFinished;
        public int CurrentWave { get; private set; }
        public int Kills { get; private set; }
        public bool GameOver { get; private set; }

        private Camera _cam;
        private HudPlaceholder _hud;
        private readonly List<DroneController> _alive = new List<DroneController>();
        private int _toSpawnThisWave;
        private bool _waveRunning;
        private Text _bannerText;
        private Text _waveText;
        private float _bannerTimer;

        private static readonly Color Emerald = new Color(0.05f, 0.95f, 0.55f);
        private static readonly Color Cyan = new Color(0.1f, 0.85f, 1f);

        private void Start()
        {
            _cam = Camera.main;
            if (_cam == null) _cam = FindAnyObjectByType<Camera>();
            _hud = FindAnyObjectByType<HudPlaceholder>();
            BuildBannerUi();
            if (_hud != null)
            {
                _hud.OnFirePressed += OnPlayerFired;
                _hud.OnTimeUp += () => { if (!GameOver) EndGame(true); };
            }
            var det = FindAnyObjectByType<RealPersonDetector>();
            if (det != null) det.OnPersonKilled += OnRealPersonKilled;
            // v9: do NOT auto-start behind the menu. GameFlow calls BeginSolo().
        }

        private void OnDestroy()
        {
            if (_hud != null) _hud.OnFirePressed -= OnPlayerFired;
        }

        public void BeginSolo()
        {
            // v10: every PLAY / PLAY AGAIN starts a fresh run.
            StopAllCoroutines();
            ClearDrones();
            GameOver = false;
            Kills = 0;
            CurrentWave = 0;
            enabled = true;
            StartCoroutine(BeginAfterDelay(0.6f));
        }

        public void StopSolo()
        {
            StopAllCoroutines();
            ClearDrones();
            GameOver = true;
            _waveRunning = false;
            if (_bannerText != null) _bannerText.text = "";
        }

        private void ClearDrones()
        {
            foreach (var drone in _alive)
                if (drone != null) Destroy(drone.gameObject);
            _alive.Clear();
        }

        private IEnumerator BeginAfterDelay(float seconds)
        {
            string bonus = _hud != null && _hud.LastEnergyBonus > 0
                ? "\nENERGY CELL +" + _hud.LastEnergyBonus + " HP" : "";
            if (StoreState.HasPass) bonus += "\nSPECIAL PASS: 2x COINS";
            ShowBanner((Localization.IsBangla
                ? "SOLO MODE\nশুধু ড্রোন আসছে — FIRE করো!"
                : "SOLO MODE\nDRONES ONLY — FIRE!") + bonus, 2.8f);
            var beep = Resources.Load<AudioClip>("Audio/premium_countdown_beep");
            if (beep != null && PlayerPrefs.GetInt("of_sound", 1) == 1)
                AudioSource.PlayClipAtPoint(beep, Vector3.zero, 0.8f);
            yield return new WaitForSeconds(seconds);
            StartWave(1);
        }

        // ---------------- waves ----------------

        private void StartWave(int wave)
        {
            CurrentWave = wave;
            _waveRunning = true;
            bool bossWave = wave % bossEveryWaves == 0;
            _toSpawnThisWave = bossWave ? 1 : baseDronesPerWave + (wave - 1) * dronesGrowthPerWave;
            if (wave > PlayerPrefs.GetInt("of_best_wave", 0))
            { PlayerPrefs.SetInt("of_best_wave", wave); PlayerPrefs.Save(); }
            ShowBanner(bossWave ? "⚠ BOSS DRONE ⚠\nWAVE " + wave : "WAVE " + wave + "\nDRONES INCOMING", 2.2f);
            if (bossWave)
            {
                var alarm = Resources.Load<AudioClip>("Audio/premium_drone_alarm");
                if (alarm != null && PlayerPrefs.GetInt("of_sound", 1) == 1)
                    AudioSource.PlayClipAtPoint(alarm, Vector3.zero, 0.8f);
            }
            UpdateWaveText();
            StartCoroutine(SpawnLoop(bossWave));
        }

        private IEnumerator SpawnLoop(bool bossWave)
        {
            while (_toSpawnThisWave > 0 && !GameOver)
            {
                if (_alive.Count < maxAliveAtOnce)
                {
                    SpawnDrone(bossWave);
                    _toSpawnThisWave--;
                    yield return new WaitForSeconds(0.9f);
                }
                else
                {
                    yield return new WaitForSeconds(0.4f);
                }
            }
        }

        private void SpawnDrone(bool boss)
        {
            if (_cam == null) return;
            var go = new GameObject(boss ? "BossDrone" : "Drone");
            var drone = go.AddComponent<DroneController>();

            // Spawn spread across the view, in front of the real room.
            float spreadX = boss ? 0f : Random.Range(-1.5f, 1.5f);
            float spreadY = boss ? 0.25f : Random.Range(-0.45f, 0.75f);
            Vector3 anchor = _cam.transform.position
                             + _cam.transform.forward * spawnDistance
                             + _cam.transform.right * spreadX
                             + _cam.transform.up * spreadY;

            int health = boss
                ? droneBaseHealth * 6 + CurrentWave * 40
                : droneBaseHealth + (CurrentWave - 1) * droneHealthGrowth;
            drone.playerDamage = boss ? 26 : 10 + CurrentWave;
            drone.shootInterval = Mathf.Max(1.4f, 2.8f - CurrentWave * 0.12f);
            drone.moveSpeed = 0.5f + CurrentWave * 0.05f;
            drone.scoreValue = boss ? 1000 : killScoreBonus;
            if (!boss)
            {
                // v16 drone classes (own design): scout fast/weak,
                // bulwark slow/tough, hunter aggressive.
                int kind = (CurrentWave + _alive.Count) % 4;
                if (kind == 0) { drone.moveSpeed *= 1.7f; health = (int)(health * 0.7f); }
                else if (kind == 2) { drone.moveSpeed *= 0.6f; health = (int)(health * 1.9f); drone.scoreValue += 100; }
                else if (kind == 3) { drone.shootInterval *= 0.65f; drone.playerDamage += 6; drone.scoreValue += 50; }
            }
            // v20: owner drone select (0 Strike/Mint, 1 Armored/owner, 2 Auto)
            int sel = PlayerPrefs.GetInt("of_drone", 1); // v21 default Armored
            int droneKind = sel == 2 ? (CurrentWave % 2 == 1 ? 0 : 1) : sel;
            if (boss && sel == 2) droneKind = 1;
            drone.Init(_cam, anchor, health, boss ? 1.7f : 1.15f, boss, droneKind);
            drone.OnKilled += OnDroneKilled;
            drone.OnShootPlayer += OnDroneShotPlayer;
            _alive.Add(drone);
        }

        private void OnRealPersonKilled()
        {
            Kills++;
            PlayerPrefs.SetInt("of_total_kills",
                PlayerPrefs.GetInt("of_total_kills", 0) + 1);
            PlayerPrefs.Save();
            if (_hud != null)
            {
                _hud.ShowHitmarker(250);
                _hud.ShowKill(true, 250); // real person -> KILL + blood overlay
            }
            UpdateWaveText();
        }

        private void OnDroneKilled(DroneController drone)
        {
            _alive.Remove(drone);
            Kills++;
            PlayerPrefs.SetInt("of_total_kills",
                PlayerPrefs.GetInt("of_total_kills", 0) + 1);
            if (_hud != null && _hud.Score > PlayerPrefs.GetInt("of_best_score", 0))
                PlayerPrefs.SetInt("of_best_score", _hud.Score);
            PlayerPrefs.Save();
            if (_hud != null)
            {
                _hud.ShowHitmarker(drone.scoreValue); // kill bonus -> score
                _hud.ShowKill(false, drone.scoreValue); // DRONE DOWN (not KILL, no blood)
            }
            UpdateWaveText();
            CheckWaveClear();
        }

        private void CheckWaveClear()
        {
            if (!_waveRunning || GameOver) return;
            if (_toSpawnThisWave > 0 || _alive.Count > 0) return;
            _waveRunning = false;
            int heal = 60;
            if (_hud != null)
                _hud.SetHealth(Mathf.Min(_hud.maxHealth, _hud.Health + heal));
            ShowBanner("WAVE " + CurrentWave + " CLEAR!  +" + heal + " HP", secondsBetweenWaves);
            if (_hud != null && _hud.Score > PlayerPrefs.GetInt("of_best_score", 0))
            { PlayerPrefs.SetInt("of_best_score", _hud.Score); PlayerPrefs.Save(); }
            StartCoroutine(NextWaveAfterDelay());
        }

        private IEnumerator NextWaveAfterDelay()
        {
            yield return new WaitForSeconds(secondsBetweenWaves);
            if (!GameOver) StartWave(CurrentWave + 1);
        }

        // ---------------- combat ----------------

        private void OnPlayerFired()
        {
            if (GameOver) return; // v10: result panel buttons restart
            if (_cam == null) return;
            // Centre-screen ray: crosshair is where the shot goes.
            Ray ray = _cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            float range = Mathf.Max(30f, WeaponCatalog.Equipped.RangeMeters);
            if (Physics.Raycast(ray, out RaycastHit hit, range))
            {
                var drone = hit.collider.GetComponent<DroneController>();
                if (drone != null && !drone.IsDead)
                {
                    drone.TakeDamage(WeaponCatalog.Equipped.Damage);
                    if (_hud != null) _hud.ShowHitmarker(10);
                    if (SystemInfo.supportsVibration &&
                        PlayerPrefs.GetInt("of_vibration", 1) == 1) Handheld.Vibrate();
                }
                else TryRealPersonHit();
            }
            else TryRealPersonHit();
        }

        private void TryRealPersonHit()
        {
            var det = RealPersonDetector.Instance;
            if (det != null && det.TryHitPerson(WeaponCatalog.Equipped.Damage))
            {
                if (_hud != null) _hud.ShowHitmarker(15);
                if (SystemInfo.supportsVibration &&
                    PlayerPrefs.GetInt("of_vibration", 1) == 1) Handheld.Vibrate();
            }
        }

        private void OnDroneShotPlayer(int damage)
        {
            if (GameOver || _hud == null) return;
            _hud.SetHealth(_hud.Health - damage); // red vignette inside HUD
            // Player hurt: red vignette (HUD) only — no blood burst floating in air.
            var hurt = Resources.Load<AudioClip>("Audio/premium_player_hurt")
                        ?? Resources.Load<AudioClip>("Audio/player_hurt");
            if (hurt != null && _cam != null)
                AudioSource.PlayClipAtPoint(hurt, _cam.transform.position, 0.8f);
            if (_hud.Health <= 0) EndGame(false);
        }

        private void EndGame(bool victory)
        {
            if (GameOver) return;
            GameOver = true;
            _waveRunning = false;
            StopAllCoroutines();
            ClearDrones();
            int score = _hud != null ? _hud.Score : 0;
            if (score > PlayerPrefs.GetInt("of_best_score", 0))
                PlayerPrefs.SetInt("of_best_score", score);
            int coins = (Kills * 10 + (victory ? 100 : 0)) * StoreState.CoinMultiplier;
            PlayerPrefs.SetInt("of_coins", PlayerPrefs.GetInt("of_coins", 0) + coins);
            PlayerPrefs.Save();
            if (_hud != null) _hud.StopMatch();
            ShowBanner(victory ? "VICTORY!" : "GAME OVER", 1.2f);
            OnGameFinished?.Invoke(victory, score, CurrentWave, Kills, coins);
        }

        // ---------------- banner UI (code-built, matches HUD style) ----------------

        private void BuildBannerUi()
        {
            var canvasObject = new GameObject("Solo Banner Canvas");
            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 20;
            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            Transform root = canvasObject.transform;

            _bannerText = MakeText(root, "Banner", "", 72, Emerald,
                new Vector2(0.5f, 0.72f), TextAnchor.MiddleCenter);
            _waveText = MakeText(root, "WaveInfo", "", 36, Cyan,
                new Vector2(0.5f, 0.06f), TextAnchor.MiddleCenter);
        }

        private static Text MakeText(Transform parent, string name, string content, int size,
            Color color, Vector2 anchor, TextAnchor alignment)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            Text text = obj.AddComponent<Text>();
            text.text = content;
            text.font = UiFont.Get();
            text.fontSize = size;
            text.fontStyle = FontStyle.Bold;
            text.color = color;
            text.alignment = alignment;
            text.raycastTarget = false;
            var shadow = obj.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.9f);
            shadow.effectDistance = new Vector2(3f, -3f);
            RectTransform rect = text.rectTransform;
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(1400f, 260f);
            return text;
        }

        private void ShowBanner(string message, float seconds)
        {
            if (_bannerText == null) return;
            _bannerText.text = message;
            _bannerTimer = seconds;
            Color c = _bannerText.color;
            c.a = 1f;
            _bannerText.color = c;
        }

        private void UpdateWaveText()
        {
            if (_waveText != null)
                _waveText.text = "";
            if (_hud != null)
                _hud.SetWaveInfo(CurrentWave, Kills, _alive.Count + _toSpawnThisWave);
        }

        private void Update()
        {
            if (_bannerTimer > 0f && _bannerText != null)
            {
                _bannerTimer -= Time.deltaTime;
                if (_bannerTimer < 0.6f)
                {
                    Color c = _bannerText.color;
                    c.a = Mathf.Clamp01(_bannerTimer / 0.6f);
                    _bannerText.color = c;
                }
                if (_bannerTimer <= 0f) _bannerText.text = "";
            }
            UpdateWaveText();
        }
    }
}
