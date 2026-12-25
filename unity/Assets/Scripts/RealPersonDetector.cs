using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace OpenFight
{
    /// <summary>
    /// v16 real-person detection overlay (own code, no ML package):
    /// samples the live camera texture at low rate, finds the largest
    /// skin-tone cluster (face/hands) with YCbCr+RGB rules, expands it
    /// to an estimated body box, and draws a tracking bracket + HP.
    /// Crosshair inside the box + FIRE = hit: blood splatter overlay,
    /// HP drops; HP 0 = KILL + ELIMINATED reaction, then respawn.
    /// Honest limits: heuristic CV, not ML — best with a real face
    /// visible in good light; may miss/false-positive. Toggle in
    /// Settings > Graphics > PERSON DETECTION. Private/consenting
    /// players only.
    /// </summary>
    public class RealPersonDetector : MonoBehaviour
    {
        public static RealPersonDetector Instance { get; private set; }
        public bool PersonVisible { get; private set; }
        public bool CrosshairOnPerson { get; private set; }
        public bool CrosshairOnHead { get; private set; }
        private Rect _faceBox;
        public int PersonHp { get; private set; } = 500;
        public event Action OnPersonKilled;

        private CameraFeed _feed;
        private float _timer;
        private Rect _box;            // viewport coords, x right, y up
        private Rect _smoothBox;
        private float _lostTimer = 99f;
        private float _deadTimer;
        private bool _dead;
        private readonly List<Image> _brackets = new List<Image>();
        private Text _label;
        private Image _hpBg, _hpFill;
        private readonly List<Image> _blood = new List<Image>();
        private readonly List<float> _bloodLife = new List<float>();
        private Text _killBanner;
        private float _bannerTimer;
        private Sprite _circle, _rounded, _bloodSprite;
        private Transform _root;
        private static readonly System.Random Rng = new System.Random(42);

        private void Awake()
        {
            Instance = this;
            _circle = MakeSprite(true);
            var btex = Resources.Load<Texture2D>("Textures/premium_blood_splat");
            if (btex != null)
                _bloodSprite = Sprite.Create(btex,
                    new Rect(0, 0, btex.width, btex.height),
                    new Vector2(0.5f, 0.5f), 100f);
            _rounded = MakeSprite(false);
            var go = new GameObject("Person Detector Canvas");
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 12; // above HUD(10), below menu(50)
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            _root = go.transform;
            for (int i = 0; i < 4; i++)
            {
                var img = MakeImg("Bracket" + i, new Color(1f, 0.30f, 0.16f, 0.95f));
                _brackets.Add(img);
            }
            _hpBg = MakeImg("PersonHpBg", new Color(0f, 0f, 0f, 0.55f));
            _hpFill = MakeImg("PersonHpFill", new Color(1f, 0.25f, 0.18f, 0.95f));
            _label = MakeText("PLAYER DETECTED", 34, new Color(1f, 0.45f, 0.30f));
            _killBanner = MakeText("", 92, new Color(1f, 0.22f, 0.16f));
            _killBanner.rectTransform.anchorMin = _killBanner.rectTransform.anchorMax =
                new Vector2(0.5f, 0.62f);
            _killBanner.rectTransform.sizeDelta = new Vector2(1400f, 140f);
            SetOverlayVisible(false);
        }

        private void Start() => _feed = FindAnyObjectByType<CameraFeed>();

        public bool Enabled => PlayerPrefs.GetInt("of_person_detect", 1) == 1;

        /// <summary>Called on FIRE when no drone was hit. Returns true if
        /// the crosshair is on the detected real person.</summary>
        public bool TryHitPerson(int damage)
        {
            if (!Enabled || !PersonVisible || _dead || !CrosshairOnPerson) return false;
            bool headshot = CrosshairOnHead;
            if (headshot) damage = Mathf.Max(damage, PersonHp); // head shot = kill
            PersonHp = Mathf.Max(0, PersonHp - damage);
            SpawnBloodOverlay();
            if (PersonHp <= 0)
            {
                _dead = true;
                _deadTimer = 3.5f;
                _bannerTimer = 2.6f;
                _killBanner.text = headshot ? "HEADSHOT  •  KILL" : "KILL  •  ELIMINATED";
                SpawnBloodOverlay(); SpawnBloodOverlay();
                OnPersonKilled?.Invoke();
            }
            return true;
        }

        public void ResetPerson()
        {
            PersonHp = 500; _dead = false; _deadTimer = 0f;
        }

        private void Update()
        {
            if (!Enabled)
            {
                PersonVisible = CrosshairOnPerson = CrosshairOnHead = false;
                SetOverlayVisible(false);
                UpdateBlood();
                return;
            }
            _timer -= Time.deltaTime;
            if (_timer <= 0f)
            {
                _timer = 0.16f; // ~6 detections/sec, smooth on Tecno
                Detect();
            }
            _lostTimer += Time.deltaTime;
            PersonVisible = _lostTimer < 0.7f;
            CrosshairOnPerson = PersonVisible && !_dead &&
                _smoothBox.Contains(new Vector2(0.5f, 0.5f));
            // head zone: detected face box (expanded a little)
            Rect head = _faceBox;
            head.xMin -= 0.03f; head.xMax += 0.03f;
            head.yMin -= 0.02f; head.yMax += 0.05f;
            CrosshairOnHead = PersonVisible && !_dead &&
                head.Contains(new Vector2(0.5f, 0.5f));
            if (_dead)
            {
                _deadTimer -= Time.deltaTime;
                if (_deadTimer <= 0f) ResetPerson();
            }
            if (_bannerTimer > 0f)
            {
                _bannerTimer -= Time.deltaTime;
                Color c = _killBanner.color;
                c.a = Mathf.Clamp01(_bannerTimer);
                _killBanner.color = c;
            }
            DrawOverlay();
            UpdateBlood();
        }

        // ---------- detection ----------
        private void Detect()
        {
            if (_feed == null) _feed = FindAnyObjectByType<CameraFeed>();
            var tex = _feed != null ? _feed.CurrentTexture : null;
            if (tex == null || !tex.isPlaying || tex.width < 64) return;
            Color32[] px;
            try { px = tex.GetPixels32(); }
            catch { return; }
            int w = tex.width, h = tex.height;
            const int gw = 96, gh = 54;
            var skin = new bool[gw * gh];
            for (int gy = 0; gy < gh; gy++)
            for (int gx = 0; gx < gw; gx++)
            {
                int sx = gx * w / gw, sy = gy * h / gh;
                int skinCount = 0, total = 0;
                for (int oy = 0; oy < 3; oy++)
                for (int ox = 0; ox < 3; ox++)
                {
                    int x = Mathf.Min(w - 1, sx + ox * Mathf.Max(1, w / gw / 3));
                    int y = Mathf.Min(h - 1, sy + oy * Mathf.Max(1, h / gh / 3));
                    if (IsSkin(px[y * w + x])) skinCount++;
                    total++;
                }
                skin[gy * gw + gx] = skinCount >= 4;
            }
            // largest connected skin cluster (face)
            var seen = new bool[gw * gh];
            int bestArea = 0; Rect best = new Rect();
            var stack = new Stack<int>();
            for (int i = 0; i < skin.Length; i++)
            {
                if (!skin[i] || seen[i]) continue;
                int minX = gw, maxX = 0, minY = gh, maxY = 0, area = 0;
                stack.Push(i); seen[i] = true;
                while (stack.Count > 0)
                {
                    int c = stack.Pop();
                    int cx = c % gw, cy = c / gw;
                    area++;
                    minX = Mathf.Min(minX, cx); maxX = Mathf.Max(maxX, cx);
                    minY = Mathf.Min(minY, cy); maxY = Mathf.Max(maxY, cy);
                    foreach (int n in Neighbours(cx, cy, gw, gh))
                        if (skin[n] && !seen[n]) { seen[n] = true; stack.Push(n); }
                }
                if (area > bestArea)
                {
                    bestArea = area;
                    best = new Rect(minX / (float)gw, minY / (float)gh,
                        (maxX - minX + 1) / (float)gw, (maxY - minY + 1) / (float)gh);
                }
            }
            // face cluster must be plausible size, not whole frame (wall/hand closeup)
            if (bestArea < 30 || best.width > 0.42f || best.height > 0.55f) return;
            // texture space -> viewport space (sensor rotation)
            Rect face = MapToViewport(best, tex.videoRotationAngle,
                tex.videoVerticallyMirrored);
            // expand face to estimated body: head top, body below
            float bodyW = Mathf.Clamp(face.width * 3.4f, 0.14f, 0.62f);
            float bodyH = Mathf.Clamp(face.height * 6.2f, 0.34f, 0.96f);
            _faceBox = face;
            float cx2 = face.center.x;
            float top = Mathf.Min(0.99f, face.yMax + face.height * 0.35f);
            _box = new Rect(cx2 - bodyW / 2f, top - bodyH, bodyW, bodyH);
            if (_lostTimer > 0.7f) _smoothBox = _box;
            else
            {
                _smoothBox.x = Mathf.Lerp(_smoothBox.x, _box.x, 0.45f);
                _smoothBox.y = Mathf.Lerp(_smoothBox.y, _box.y, 0.45f);
                _smoothBox.width = Mathf.Lerp(_smoothBox.width, _box.width, 0.45f);
                _smoothBox.height = Mathf.Lerp(_smoothBox.height, _box.height, 0.45f);
            }
            _lostTimer = 0f;
        }

        private static IEnumerable<int> Neighbours(int x, int y, int gw, int gh)
        {
            if (x > 0) yield return y * gw + x - 1;
            if (x < gw - 1) yield return y * gw + x + 1;
            if (y > 0) yield return (y - 1) * gw + x;
            if (y < gh - 1) yield return (y + 1) * gw + x;
        }

        private static bool IsSkin(Color32 c)
        {
            float r = c.r, g = c.g, b = c.b;
            if (r < 60 || g < 30 || b < 15) return false;
            if (!(r > g && r > b)) return false;
            if (r - Mathf.Min(g, b) < 18) return false;
            float cb = 128f - 0.168736f * r - 0.331264f * g + 0.5f * b;
            float cr = 128f + 0.5f * r - 0.418688f * g - 0.081312f * b;
            return cb >= 72 && cb <= 132 && cr >= 130 && cr <= 178;
        }

        private static Rect MapToViewport(Rect r, int rotation, bool mirrored)
        {
            // GetPixels32: origin bottom-left of sensor frame.
            float x = r.x, y = r.y, w = r.width, h = r.height;
            if (mirrored) y = 1f - y - h;
            switch (((rotation % 360) + 360) % 360)
            {
                case 90:  return new Rect(y, 1f - x - w, h, w);
                case 180: return new Rect(1f - x - w, 1f - y - h, w, h);
                case 270: return new Rect(1f - y - h, x, h, w);
                default:  return new Rect(x, y, w, h);
            }
        }

        // ---------- overlay ----------
        private void DrawOverlay()
        {
            bool show = PersonVisible;
            SetOverlayVisible(show);
            if (!show) return;
            float W = 1920f, H = 1080f;
            float x0 = _smoothBox.x * W, x1 = _smoothBox.xMax * W;
            float y0 = _smoothBox.y * H, y1 = _smoothBox.yMax * H;
            if (_dead) { float drop = (3.5f - _deadTimer) * 90f; y0 -= drop; y1 -= drop; }
            float len = 64f, th = 9f;
            Place(_brackets[0], x0 + len / 2f, y1, len, th);
            Place(_brackets[1], x1 - len / 2f, y1, len, th);
            Place(_brackets[2], x0 + len / 2f, y0, len, th);
            Place(_brackets[3], x1 - len / 2f, y0, len, th);
            Color bc = _dead ? new Color(0.45f, 0.45f, 0.45f, 0.8f)
                : CrosshairOnPerson ? new Color(1f, 0.16f, 0.10f, 1f)
                : new Color(1f, 0.55f, 0.20f, 0.95f);
            foreach (var b in _brackets) b.color = bc;
            float bw = Mathf.Max(160f, x1 - x0);
            Place(_hpBg, (x0 + x1) / 2f, y1 + 34f, bw, 20f);
            float frac = PersonHp / 500f;
            Place(_hpFill, x0 + bw * frac / 2f, y1 + 34f, bw * frac, 20f);
            _label.text = _dead ? "ELIMINATED" :
                "PLAYER  •  HP " + PersonHp + (CrosshairOnPerson ? "  •  FIRE!" : "");
            _label.rectTransform.anchoredPosition =
                new Vector2(Mathf.Clamp((x0 + x1) / 2f, 320f, W - 320f) - W / 2f,
                    Mathf.Clamp(y1 + 78f, 60f, H - 40f) - H / 2f);
        }

        private void Place(Image img, float cx, float cy, float w, float h)
        {
            img.rectTransform.anchorMin = img.rectTransform.anchorMax = Vector2.zero;
            img.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            img.rectTransform.anchoredPosition = new Vector2(cx, cy);
            img.rectTransform.sizeDelta = new Vector2(w, h);
        }

        private void SetOverlayVisible(bool v)
        {
            foreach (var b in _brackets) if (b != null) b.gameObject.SetActive(v);
            if (_hpBg != null) _hpBg.gameObject.SetActive(v);
            if (_hpFill != null) _hpFill.gameObject.SetActive(v);
            if (_label != null) _label.gameObject.SetActive(v);
        }

        private void SpawnBloodOverlay()
        {
            if (PlayerPrefs.GetInt("of_blood", 1) != 1) return;
            for (int i = 0; i < 14; i++)
            {
                var img = MakeImg("Blood", new Color(0.62f, 0.03f, 0.03f,
                    0.55f + (float)Rng.NextDouble() * 0.4f));
                img.sprite = _bloodSprite != null ? _bloodSprite : _circle;
                if (_bloodSprite != null) img.color = new Color(1f, 1f, 1f, img.color.a);
                float a = (float)Rng.NextDouble() * Mathf.PI * 2f;
                float d = 30f + (float)Rng.NextDouble() * 190f;
                float s = 22f + (float)Rng.NextDouble() * 95f;
                Place(img, 960f + Mathf.Cos(a) * d, 540f + Mathf.Sin(a) * d * 0.7f, s, s * 0.82f);
                _blood.Add(img);
                _bloodLife.Add(0.9f + (float)Rng.NextDouble() * 0.7f);
            }
        }

        private void UpdateBlood()
        {
            for (int i = _blood.Count - 1; i >= 0; i--)
            {
                _bloodLife[i] -= Time.deltaTime;
                if (_bloodLife[i] <= 0f)
                {
                    Destroy(_blood[i].gameObject);
                    _blood.RemoveAt(i); _bloodLife.RemoveAt(i);
                    continue;
                }
                var rt = _blood[i].rectTransform;
                rt.anchoredPosition += Vector2.down * Time.deltaTime * 55f; // drip
                Color c = _blood[i].color;
                c.a = Mathf.Min(c.a, _bloodLife[i]);
                _blood[i].color = c;
            }
        }

        private Image MakeImg(string name, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(_root, false);
            var img = go.GetComponent<Image>();
            img.sprite = _rounded; img.type = Image.Type.Sliced;
            img.color = color; img.raycastTarget = false;
            return img;
        }

        private Text MakeText(string content, int size, Color color)
        {
            var go = new GameObject("PersonLabel", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(_root, false);
            var t = go.GetComponent<Text>();
            t.text = content; t.font = UiFont.Get(); t.fontSize = size;
            t.fontStyle = FontStyle.Bold; t.color = color;
            t.alignment = TextAnchor.MiddleCenter; t.raycastTarget = false;
            t.rectTransform.anchorMin = t.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            t.rectTransform.sizeDelta = new Vector2(900f, 70f);
            var sh = go.AddComponent<Shadow>();
            sh.effectColor = new Color(0f, 0f, 0f, 0.9f);
            sh.effectDistance = new Vector2(2f, -2f);
            return t;
        }

        private static Sprite MakeSprite(bool circle)
        {
            const int size = 96;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var px = new Color32[size * size];
            float c = size / 2f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float a;
                if (circle)
                {
                    float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c;
                    a = Mathf.Clamp01((1f - d) * 3.2f);
                }
                else
                {
                    float dx = Mathf.Max(16f - x, x - (size - 17f), 0f);
                    float dy = Mathf.Max(16f - y, y - (size - 17f), 0f);
                    a = Mathf.Clamp01(16f - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                }
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
            tex.SetPixels32(px); tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size),
                new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect,
                new Vector4(16f, 16f, 16f, 16f));
        }
    }
}
