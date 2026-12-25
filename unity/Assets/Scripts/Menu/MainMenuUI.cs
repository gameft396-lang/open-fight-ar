using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace OpenFight.Menu
{
    /// <summary>
    /// v19 Gemini UI rebuild. Owner rejected v18 (blurry baked hangar image
    /// + plain code boxes, layout not matching the Gemini screens).
    /// This is a real uGUI implementation of the 17 Gemini design screens:
    /// dark navy hangar art background (art element only), glass panels with
    /// cyan chamfered edges, orange primary buttons, cyan accents, hero
    /// rifle/drone art, separated tappable buttons with pressed states.
    /// NO baked full-screen UI image, NO hotspots, NO demo data (coins/name/
    /// level/stats are real PlayerPrefs, fresh start = 0 coins, Level 1).
    /// Screens: Loading, Safety, Home, Lobby, Gunsmith list, Gun detail,
    /// Store, Supply Drop, Settings, Profile, Standings, How to Play,
    /// About, Result (Victory/Game Over), Toast.
    /// </summary>
    public class MainMenuUI : MonoBehaviour
    {
        public event Action<string> OnPlayMode;
        public event Action OnCheckUpdate;
        public event Action OnPlayAgain;
        public event Action OnResultMenu;

        // ---- Gemini palette ----
        private static readonly Color Ink = new Color(0.96f, 0.98f, 1f, 1f);
        private static readonly Color InkSoft = new Color(0.62f, 0.74f, 0.86f, 1f);
        private static readonly Color Cyan = new Color(0f, 0.85f, 1f, 1f);
        private static readonly Color CyanDim = new Color(0f, 0.55f, 0.72f, 1f);
        private static readonly Color Orange = new Color(1f, 0.48f, 0f, 1f);
        private static readonly Color OrangeHot = new Color(1f, 0.62f, 0.12f, 1f);
        private static readonly Color Gold = new Color(1f, 0.72f, 0.08f, 1f);
        private static readonly Color Glass = new Color(0.035f, 0.075f, 0.13f, 0.92f);
        private static readonly Color GlassLight = new Color(0.07f, 0.13f, 0.21f, 0.92f);
        private static readonly Color Red = new Color(1f, 0.28f, 0.22f, 1f);

        private bool Bn => Localization.IsBangla;
        private string L(string en, string bn) => Bn ? bn : en;

        private readonly Dictionary<string, GameObject> _panels =
            new Dictionary<string, GameObject>();
        private readonly Dictionary<string, Sprite> _art =
            new Dictionary<string, Sprite>();
        private string _current = "Home";
        private string _selectedMode = "solo";
        private Text _toastText;
        private GameObject _toast, _result, _loadingOverlay;
        private Text _resultTitle, _resultScore, _resultStats;
        private Coroutine _toastCo;
        private static bool _loadingShown;
        private float _animTime;
        private RectTransform _heroRifle, _heroDrone;

        // gunsmith state
        private int _selected = -1;
        private string _gunCategory = "all";
        private readonly List<Image> _gunCardBg = new List<Image>();
        private readonly List<int> _gunCardIdx = new List<int>();
        private Text _equipLabel;

        // lobby state
        private Text _roomCodeText, _readyLabel, _lobbyStatus;
        private readonly List<Text> _slotLabels = new List<Text>();
        private Image _readyBg;
        private bool _ready;
        private InputField _joinInput;
        private Text _searchStatus, _searchCount;

        private Sprite _rounded, _circle, _glow;
        private int _storeSkin = -1;
        private static int _settingsTab;

        private void Awake()
        {
            MakeSprites();
            Build();
            Localization.OnLanguageChanged += Rebuild;
        }
        private void OnDestroy() => Localization.OnLanguageChanged -= Rebuild;
        private void Update()
        {
            _animTime += Time.unscaledDeltaTime;
            if (_current == "Home")
            {
                float bob = Mathf.Sin(_animTime * 1.6f) * 7f;
                if (_heroRifle != null)
                    _heroRifle.anchoredPosition = new Vector2(-40f, bob);
                if (_heroDrone != null)
                    _heroDrone.anchoredPosition =
                        new Vector2(0f, Mathf.Sin(_animTime * 2.1f + 1f) * 11f);
            }
        }
        private void Rebuild()
        {
            foreach (Transform c in transform) Destroy(c.gameObject);
            _panels.Clear(); _gunCardBg.Clear(); _gunCardIdx.Clear(); _slotLabels.Clear();
            _heroRifle = null; _heroDrone = null;
            Build();
            Show(_current);
        }
        private void RebuildKeep(string panel)
        {
            _current = panel;
            Rebuild();
        }

        // ================= root =================
        private void Build()
        {
            var bg = new GameObject("BG", typeof(RectTransform), typeof(RawImage));
            bg.transform.SetParent(transform, false);
            var brt = bg.GetComponent<RectTransform>();
            brt.anchorMin = Vector2.zero; brt.anchorMax = Vector2.one;
            brt.offsetMin = brt.offsetMax = Vector2.zero;
            var raw = bg.GetComponent<RawImage>();
            var hangar = Resources.Load<Texture2D>("UI/gemini/hangar_bg");
            raw.texture = hangar != null ? hangar : MakeGradient();
            raw.raycastTarget = true;
            // darkening veil so panels/text stay readable over art
            var veil = Img(bg.transform, "Veil", null,
                new Color(0.01f, 0.03f, 0.07f, 0.38f),
                new Vector2(0.5f, 0.5f), new Vector2(4000f, 2400f));
            veil.raycastTarget = false;
            CornerFrames(bg.transform);

            BuildHome(bg.transform);
            BuildGunsmith(bg.transform);
            BuildGunDetail(bg.transform);
            BuildLobby(bg.transform);
            BuildSearching(bg.transform);
            BuildStore(bg.transform);
            BuildSupply(bg.transform);
            BuildSettings(bg.transform);
            BuildProfile(bg.transform);
            BuildStandings(bg.transform);
            BuildHowto(bg.transform);
            BuildAbout(bg.transform);
            BuildSafety(bg.transform);
            BuildToast(bg.transform);
            BuildResult(bg.transform);
            Show("Home");
            if (!_loadingShown)
            {
                _loadingShown = true;
                StartCoroutine(Loading(bg.transform));
            }
        }

        private GameObject Panel(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            rt.anchoredPosition = Vector2.zero;
            rt.localScale = Vector3.one;
            _panels[name] = go;
            return go;
        }

        public void ShowHome() => Show("Home");
        public void ShowLobby() => Show("Lobby");
        /// <summary>Editor screenshot harness + navigation.</summary>
        public void ShowPanel(string name) => Show(name);

        private void Show(string name)
        {
            bool changed = _current != name;
            _current = name;
            foreach (var kv in _panels) kv.Value.SetActive(kv.Key == name);
            if (changed) { Click(); if (_panels.TryGetValue(name, out var p)) StartCoroutine(PanelIn(p)); }
        }

        private IEnumerator PanelIn(GameObject p){
            var cg=p.GetComponent<CanvasGroup>() ?? p.AddComponent<CanvasGroup>();
            float t0=Time.unscaledTime;
            while(Time.unscaledTime-t0<DesignTokens.TransitionSec && p.activeSelf){
                float k=(Time.unscaledTime-t0)/DesignTokens.TransitionSec;
                cg.alpha=Mathf.Lerp(0.35f,1f,k); p.transform.localScale=Vector3.one*Mathf.Lerp(0.985f,1f,k);
                yield return null; }
            cg.alpha=1f; p.transform.localScale=Vector3.one; }
        private void Click() => PlayUi("Audio/premium_ui_click", "Audio/ui_click", 0.6f);
        private void Confirm() => PlayUi("Audio/premium_ui_confirm", "Audio/ui_click", 0.8f);
        private static void PlayUi(string premium, string fallback, float vol)
        {
            if (PlayerPrefs.GetInt("of_sound", 1) != 1) return;
            var clip = Resources.Load<AudioClip>(premium)
                    ?? Resources.Load<AudioClip>(fallback);
            if (clip != null) AudioSource.PlayClipAtPoint(clip, Vector3.zero, vol);
        }
        private AudioSource _ambience;
        private void OnEnable()
        {
            if (_ambience == null)
            {
                var clip = Resources.Load<AudioClip>("Audio/premium_menu_ambience_loop");
                if (clip == null) return;
                _ambience = gameObject.AddComponent<AudioSource>();
                _ambience.clip = clip; _ambience.loop = true;
                _ambience.playOnAwake = false;
            }
            _ambience.volume = 0.32f * PlayerPrefs.GetFloat("of_music_volume", 0.6f);
            if (PlayerPrefs.GetInt("of_sound", 1) == 1 &&
                PlayerPrefs.GetInt("of_music", 1) == 1 && !_ambience.isPlaying)
                _ambience.Play();
        }
        private void OnDisable() { if (_ambience != null) _ambience.Stop(); }

        public void ShowToast(string message)
        {
            if (_toast == null) return;
            _toast.SetActive(true);
            _toast.transform.SetAsLastSibling();
            _toastText.text = message;
            if (_toastCo != null) StopCoroutine(_toastCo);
            _toastCo = StartCoroutine(HideToast());
        }
        private IEnumerator HideToast()
        {
            yield return new WaitForSeconds(3.2f);
            if (_toast != null) _toast.SetActive(false);
        }

        // ================= shared chrome (Gemini) =================
        private void CornerFrames(Transform parent)
        {
            var spr = Art("frame_corner");
            if (spr == null) return;
            var corners = new[]
            {
                new Vector2(0.012f, 0.978f), new Vector2(0.988f, 0.978f),
                new Vector2(0.012f, 0.022f), new Vector2(0.988f, 0.022f)
            };
            var rots = new[] { 0f, -90f, 90f, 180f };
            for (int i = 0; i < 4; i++)
            {
                var img = Img(parent, "FrameCorner", spr, Color.white,
                    corners[i], new Vector2(150f, 150f));
                img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, rots[i]);
                img.raycastTarget = false;
            }
        }

        /// <summary>Gemini screen header: back button, OPEN FIGHT eyebrow,
        /// big title with cyan brackets, coins pill + gear top-right.</summary>
        private void Header(Transform parent, string title, string backTo = "Home")
        {
            var back = Btn(parent, "‹", new Vector2(0.035f, 0.935f),
                new Vector2(84f, 84f), GlassLight, Cyan, 64,
                () => Show(backTo), false);
            back.GetComponentInChildren<Text>().rectTransform.anchoredPosition =
                new Vector2(0f, 6f);
            Label(parent, "OPEN FIGHT", 27, CyanDim, new Vector2(0.5f, 0.962f),
                new Vector2(700f, 38f));
            Label(parent, title, 66, Ink, new Vector2(0.5f, 0.905f),
                new Vector2(1300f, 86f));
            // title bracket lines
            var l1 = Img(parent, "TitleLineL", null, Cyan,
                new Vector2(0.5f, 0.905f), new Vector2(90f, 5f));
            l1.rectTransform.anchoredPosition = new Vector2(-430f, 0f);
            var l2 = Img(parent, "TitleLineR", null, Orange,
                new Vector2(0.5f, 0.905f), new Vector2(90f, 5f));
            l2.rectTransform.anchoredPosition = new Vector2(430f, 0f);
            CoinsPill(parent, new Vector2(0.905f, 0.935f));
            GearBtn(parent, new Vector2(0.968f, 0.935f));
        }

        private void CoinsPill(Transform parent, Vector2 anchor)
        {
            var pill = Img(parent, "CoinsPill", Art("chip_dark") ?? _rounded,
                Art("chip_dark") != null ? Color.white : Glass,
                anchor, new Vector2(230f, 72f));
            pill.type = Image.Type.Sliced; pill.raycastTarget = false;
            var coin = Img(pill.transform, "Coin", _circle, Gold,
                new Vector2(0f, 0.5f), new Vector2(44f, 44f));
            coin.rectTransform.anchoredPosition = new Vector2(42f, 0f);
            Label(pill.transform, "$", 28, new Color(0.35f, 0.2f, 0f, 1f),
                new Vector2(0f, 0.5f), new Vector2(44f, 44f))
                .rectTransform.anchoredPosition = new Vector2(42f, 0f);
            Label(pill.transform, StoreState.Coins.ToString(), 38, Ink,
                new Vector2(0.58f, 0.5f), new Vector2(150f, 60f));
        }

        private void GearBtn(Transform parent, Vector2 anchor)
        {
            var b = Btn(parent, "", anchor, new Vector2(84f, 84f),
                GlassLight, Cyan, 40, () => Show("Settings"), false);
            DrawIcon(b.transform, "gear", Cyan, new Vector2(0.5f, 0.5f), 52f);
        }

        private int Level => 1 + PlayerPrefs.GetInt("of_total_kills", 0) / 25;

        // ================= HOME (Gemini screen 3) =================
        private void BuildHome(Transform parent)
        {
            var home = Panel(parent, "Home");

            // profile chip top-left (tap -> Profile)
            var prof = Btn(home.transform, "", new Vector2(0.115f, 0.93f),
                new Vector2(380f, 104f), Glass, Ink, 30,
                () => Show("Profile"), false);
            var av = Img(prof.transform, "Avatar", Art("emblem_drone") ?? _circle,
                Color.white, new Vector2(0f, 0.5f), new Vector2(84f, 84f));
            av.rectTransform.anchoredPosition = new Vector2(58f, 0f);
            av.preserveAspect = true;
            var nm = Label(prof.transform, StoreState.PlayerName.ToUpper(), 34, Ink,
                new Vector2(0f, 0.68f), new Vector2(260f, 44f), TextAnchor.MiddleLeft);
            nm.rectTransform.anchoredPosition = new Vector2(118f, 0f);
            var lv = Label(prof.transform, "LEVEL " + Level, 25, Cyan,
                new Vector2(0f, 0.30f), new Vector2(260f, 36f), TextAnchor.MiddleLeft);
            lv.rectTransform.anchoredPosition = new Vector2(118f, 0f);

            // title center-top
            Label(home.transform, "OPEN <color=#FF7A00>FIGHT</color>", 92, Ink,
                new Vector2(0.5f, 0.925f), new Vector2(1100f, 118f));
            Label(home.transform, L("A R   B A T T L E   A R E N A", "এআর ব্যাটল এরিনা"),
                31, Cyan, new Vector2(0.5f, 0.862f), new Vector2(900f, 44f));
            var tl = Img(home.transform, "TitleLineL", null, Cyan,
                new Vector2(0.5f, 0.925f), new Vector2(80f, 5f));
            tl.rectTransform.anchoredPosition = new Vector2(-470f, 34f);
            var tr = Img(home.transform, "TitleLineR", null, Orange,
                new Vector2(0.5f, 0.925f), new Vector2(80f, 5f));
            tr.rectTransform.anchoredPosition = new Vector2(470f, 34f);

            CoinsPill(home.transform, new Vector2(0.875f, 0.93f));
            GearBtn(home.transform, new Vector2(0.955f, 0.93f));

            // hero art: rifle + drone (Gemini art elements, real UI over)
            Glow(home.transform, new Vector2(0.5f, 0.62f), 900f,
                new Color(0f, 0.65f, 0.95f, 0.30f));
            var rifle = ArtImg(home.transform, "hero_rifle",
                new Vector2(0.47f, 0.635f), new Vector2(1180f, 470f));
            if (rifle != null) _heroRifle = rifle.rectTransform;
            var drone = ArtImg(home.transform, "hero_drone",
                new Vector2(0.815f, 0.72f), new Vector2(430f, 270f));
            if (drone != null) _heroDrone = drone.rectTransform;

            // equipped strip
            var strip = Img(home.transform, "EquippedStrip",
                Art("chip_dark") ?? _rounded,
                Art("chip_dark") != null ? Color.white : Glass,
                new Vector2(0.5f, 0.452f), new Vector2(760f, 66f));
            strip.type = Image.Type.Sliced; strip.raycastTarget = false;
            Label(strip.transform,
                L("EQUIPPED  •  ", "ব্যবহার হচ্ছে  •  ") +
                WeaponCatalog.Equipped.Name.ToUpper(),
                30, Ink, new Vector2(0.44f, 0.5f), new Vector2(560f, 60f));
            Btn(strip.transform, L("CHANGE", "বদলাও"), new Vector2(0.885f, 0.5f),
                new Vector2(165f, 52f), GlassLight, Cyan, 26,
                () => Show("Gunsmith"), false);

            // mode cards (tap card = play that mode, like Gemini)
            ModeCard(home.transform, "solo", 0.205f,
                L("SOLO", "সোলো"), L("DRONE WAVES • OFFLINE", "ড্রোন ঢেউ • অফলাইন"),
                "drone", false);
            ModeCard(home.transform, "quick", 0.5f,
                L("QUICK PLAY", "কুইক প্লে"),
                L("PUBLIC ONLINE • AUTO MATCH", "পাবলিক অনলাইন • অটো ম্যাচ"),
                "cross", true);
            ModeCard(home.transform, "teams", 0.795f,
                L("TEAMS", "দল বনাম দল"), L("3v3 • FRIENDS ONLINE", "3v3 • অনলাইন"),
                "team", false);

            // bottom nav buttons (Gemini row)
            NavBtn(home.transform, "gun", L("GUNSMITH", "গানস্মিথ"), 0.30f,
                () => Show("Gunsmith"));
            NavBtn(home.transform, "store", L("STORE", "দোকান"), 0.50f,
                () => Show("Store"));
            NavBtn(home.transform, "gear", L("SETTINGS", "সেটিংস"), 0.70f,
                () => Show("Settings"));

            // supply drop chip + safety line
            string today = DateTime.Now.ToString("yyyyMMdd");
            bool dropReady = PlayerPrefs.GetString("of_supply_drop", "") != today;
            Btn(home.transform,
                dropReady ? L("SUPPLY DROP  •  CLAIM 200 COINS", "সাপ্লাই ড্রপ  •  200 কয়েন নিন")
                          : L("SUPPLY DROP CLAIMED  •  TOMORROW AGAIN", "সাপ্লাই ড্রপ নেওয়া হয়েছে"),
                new Vector2(0.5f, 0.048f), new Vector2(720f, 62f),
                dropReady ? Gold : GlassLight,
                dropReady ? new Color(0.16f, 0.10f, 0f, 1f) : InkSoft, 29,
                () => Show("Supply"), dropReady);
            Label(home.transform,
                L("PRIVATE SPACE ONLY  •  CONSENTING PLAYERS ONLY",
                  "শুধু নিজের জায়গায়  •  সম্মত খেলোয়াড়দের সাথে"),
                22, InkSoft, new Vector2(0.5f, 0.008f), new Vector2(1400f, 30f));
        }

        private void ModeCard(Transform parent, string mode, float x,
            string title, string sub, string icon, bool featured)
        {
            var card = Btn(parent, "", new Vector2(x, 0.295f),
                new Vector2(500f, 228f),
                featured ? Orange : Glass, Ink, 40,
                () =>
                {
                    _selectedMode = mode;
                    Confirm();
                    if (mode == "quick") StartQuickPlay();
                    else OnPlayMode?.Invoke(mode);
                }, featured);
            if (featured)
                Label(card.transform, L("ONLINE", "অনলাইন"), 22, Ink,
                    new Vector2(0.82f, 0.88f), new Vector2(180f, 34f));
            DrawIcon(card.transform, icon, featured ? Ink : Cyan,
                new Vector2(0.5f, 0.66f), 104f);
            Label(card.transform, title, 46, Ink,
                new Vector2(0.5f, 0.30f), new Vector2(480f, 62f));
            Label(card.transform, sub, 24,
                featured ? new Color(1f, 0.92f, 0.82f, 1f) : InkSoft,
                new Vector2(0.5f, 0.115f), new Vector2(480f, 38f));
        }

        private void NavBtn(Transform parent, string icon, string label, float x,
            Action onClick)
        {
            var b = Btn(parent, "", new Vector2(x, 0.135f),
                new Vector2(350f, 84f), Glass, Ink, 34, onClick, false);
            DrawIcon(b.transform, icon, Orange, new Vector2(0.5f, 0.5f), 52f)
                .GetComponent<RectTransform>().anchoredPosition = new Vector2(-118f, 0f);
            var lab = Label(b.transform, label, 36, Ink,
                new Vector2(0.5f, 0.5f), new Vector2(280f, 70f));
            lab.rectTransform.anchoredPosition = new Vector2(28f, 0f);
        }

        // ================= GUNSMITH (Gemini screens 5+6) =================
        private static string GunArtName(string category)
        {
            switch (category)
            {
                case "pistol": return "gun_pistol";
                case "smg": return "gun_smg";
                case "shotgun": return "gun_shotgun";
                case "heavy": return "gun_heavy";
                default: return "gun_rifle";
            }
        }

        private void BuildGunsmith(Transform parent)
        {
            var panel = Panel(parent, "Gunsmith");
            Header(panel.transform, L("GUNSMITH", "গানস্মিথ"));

            string[] cats = { "all", "rifle", "smg", "shotgun", "pistol", "heavy" };
            string[] catLabels = { L("ALL", "সব"), L("RIFLE", "রাইফেল"), "SMG",
                L("SHOTGUN", "শটগান"), L("PISTOL", "পিস্তল"), L("HEAVY", "ভারী") };
            for (int i = 0; i < cats.Length; i++)
            {
                string cat = cats[i];
                bool on = _gunCategory == cat;
                Btn(panel.transform, catLabels[i],
                    new Vector2(0.185f + i * 0.126f, 0.822f),
                    new Vector2(228f, 68f), on ? Orange : GlassLight,
                    on ? Ink : InkSoft, 30,
                    () => { _gunCategory = cat; RebuildKeep("Gunsmith"); }, on);
            }

            // scrollable grid of weapon cards
            var viewport = new GameObject("Viewport", typeof(RectTransform),
                typeof(Image), typeof(Mask));
            viewport.transform.SetParent(panel.transform, false);
            var vrt = viewport.GetComponent<RectTransform>();
            vrt.anchorMin = new Vector2(0.045f, 0.145f);
            vrt.anchorMax = new Vector2(0.955f, 0.775f);
            vrt.offsetMin = vrt.offsetMax = Vector2.zero;
            viewport.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.01f);
            viewport.GetComponent<Mask>().showMaskGraphic = false;

            var shown = new List<int>();
            for (int i = 0; i < WeaponCatalog.All.Count; i++)
                if (_gunCategory == "all" ||
                    WeaponCatalog.All[i].Category == _gunCategory)
                    shown.Add(i);
            int rows = (shown.Count + 2) / 3;
            float cardW = 545f, cardH = 252f, gapX = 28f, gapY = 24f;
            var content = new GameObject("Content", typeof(RectTransform));
            content.transform.SetParent(viewport.transform, false);
            var crt = content.GetComponent<RectTransform>();
            crt.anchorMin = new Vector2(0.5f, 1f);
            crt.anchorMax = new Vector2(0.5f, 1f);
            crt.pivot = new Vector2(0.5f, 1f);
            crt.sizeDelta = new Vector2(3f * cardW + 2f * gapX,
                rows * cardH + (rows - 1) * gapY + 8f);
            crt.anchoredPosition = Vector2.zero;
            var scroll = viewport.AddComponent<ScrollRect>();
            scroll.viewport = vrt; scroll.content = crt;
            scroll.horizontal = false; scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = true; scroll.decelerationRate = 0.12f;
            scroll.scrollSensitivity = 46f;

            // v20 BUG FIX: was reset to equipped on every rebuild, so any
            // tapped gun reverted to Vanguard and could not be chosen.
            if (_selected < 0 || _selected >= WeaponCatalog.All.Count)
                _selected = Mathf.Max(0, WeaponCatalog.All.FindIndex(
                    w => w.Id == WeaponCatalog.EquippedId));
            for (int s = 0; s < shown.Count; s++)
            {
                int idx = shown[s];
                var w = WeaponCatalog.All[idx];
                int col = s % 3, row = s / 3;
                float x = -crt.sizeDelta.x / 2f + cardW / 2f + col * (cardW + gapX);
                float y = -cardH / 2f - row * (cardH + gapY);
                bool equipped = w.Id == WeaponCatalog.EquippedId;
                var card = Btn(content.transform, "", new Vector2(0.5f, 1f),
                    new Vector2(cardW, cardH),
                    equipped ? Orange : Glass, Ink, 32,
                    () => { _selected = idx;
                            WeaponCatalog.EquippedId = WeaponCatalog.All[idx].Id;
                            Confirm(); RebuildKeep("GunDetail"); },
                    equipped);
                card.GetComponent<RectTransform>().anchoredPosition =
                    new Vector2(x, y);
                _gunCardBg.Add(card.GetComponent<Image>());
                _gunCardIdx.Add(idx);
                var nm = Label(card.transform, w.Name.ToUpper(), 33, Ink,
                    new Vector2(0f, 0.86f), new Vector2(380f, 46f),
                    TextAnchor.MiddleLeft);
                nm.rectTransform.anchoredPosition = new Vector2(28f, 0f);
                if (equipped)
                    Label(card.transform, L("EQUIPPED", "ব্যবহার হচ্ছে"), 23, Ink,
                        new Vector2(1f, 0.86f), new Vector2(190f, 40f),
                        TextAnchor.MiddleRight)
                        .rectTransform.anchoredPosition = new Vector2(-24f, 0f);
                ArtImg(card.transform, GunArtName(w.Category),
                    new Vector2(0.5f, 0.52f), new Vector2(460f, 150f));
                MiniStat(card.transform, L("DAMAGE", "ক্ষতি"),
                    w.Damage / 360f, 0.27f, 0.14f);
                MiniStat(card.transform, L("FIRE RATE", "গতির হার"),
                    w.Rpm / 960f, 0.73f, 0.14f);
            }

            var equip = Btn(panel.transform, "", new Vector2(0.5f, 0.068f),
                new Vector2(560f, 92f), Orange, Ink, 42, EquipSelected, true);
            _equipLabel = Label(equip.transform,
                L("EQUIP  •  ", "বসাও  •  ") +
                WeaponCatalog.All[Mathf.Clamp(_selected,0,WeaponCatalog.All.Count-1)].Name.ToUpper(),
                40, Ink, new Vector2(0.5f, 0.5f), new Vector2(560f, 92f));
        }

        private void MiniStat(Transform parent, string label, float frac,
            float x, float y)
        {
            var lab = Label(parent, label, 21, InkSoft, new Vector2(x, y + 0.055f),
                new Vector2(210f, 30f));
            var bgBar = Img(parent, "MiniBg", _rounded,
                new Color(0.10f, 0.16f, 0.24f, 1f), new Vector2(x, y),
                new Vector2(210f, 13f));
            bgBar.type = Image.Type.Sliced; bgBar.raycastTarget = false;
            var fill = Img(bgBar.transform, "MiniFill", _rounded, OrangeHot,
                new Vector2(0f, 0.5f), new Vector2(210f * Mathf.Clamp01(frac), 13f));
            fill.type = Image.Type.Sliced; fill.raycastTarget = false;
            fill.rectTransform.pivot = new Vector2(0f, 0.5f);
            fill.rectTransform.anchoredPosition = Vector2.zero;
        }

        private void EquipSelected()
        {
            WeaponCatalog.EquippedId = WeaponCatalog.All[_selected].Id;
            Confirm();
            ShowToast(L("EQUIPPED: ", "ব্যবহার হচ্ছে: ") +
                      WeaponCatalog.Equipped.Name.ToUpper());
            RebuildKeep(_current == "GunDetail" ? "GunDetail" : "Gunsmith");
        }

        private void BuildGunDetail(Transform parent)
        {
            var panel = Panel(parent, "GunDetail");
            var w = WeaponCatalog.All[Mathf.Clamp(_selected, 0,
                WeaponCatalog.All.Count - 1)];
            Header(panel.transform, w.Name.ToUpper(), "Gunsmith");
            Label(panel.transform,
                w.Category.ToUpper() + "  •  " + w.FireMode.ToUpper() +
                "  •  TIER " + w.UnlockTier,
                28, Cyan, new Vector2(0.42f, 0.822f), new Vector2(900f, 44f));

            // hero stage left/center
            Glow(panel.transform, new Vector2(0.42f, 0.52f), 980f,
                new Color(0f, 0.65f, 0.95f, 0.32f));
            var disc = Img(panel.transform, "StageDisc", _circle,
                new Color(0f, 0.75f, 0.95f, 0.20f), new Vector2(0.42f, 0.30f),
                new Vector2(760f, 150f));
            disc.raycastTarget = false;
            ArtImg(panel.transform, GunArtName(w.Category),
                new Vector2(0.42f, 0.52f), new Vector2(1080f, 430f));

            // v22 attachment chips: tap = equip/remove, saved per weapon,
            // real gameplay effect (optic zoom / suppressor sound+flash /
            // grip recoil / extended magazine). SKIN cycles owned skins.
            string[] slots = { "optic", "suppressor", "grip", "magazine" };
            string[] slotLabels = { L("OPTIC", "অপটিক"), L("SUPPRESSOR", "সাপ্রেসর"),
                L("GRIP", "গ্রিপ"), L("MAGAZINE", "ম্যাগাজিন") };
            string[] slotFx = { L("AIM ZOOM+", "AIM জুম+"),
                L("QUIET SHOT", "শব্দ কম"), L("RECOIL-40%", "ঝাঁকি-40%"),
                L("MAG +50%", "ম্যাগ +50%") };
            for (int i = 0; i < slots.Length; i++)
            {
                string slot = slots[i]; string lab = slotLabels[i];
                bool on = WeaponCatalog.HasAttachment(w, slot);
                var chip = Btn(panel.transform, "", new Vector2(0.155f + i * 0.133f, 0.175f),
                    new Vector2(228f, 104f), on ? Orange : Glass, on ? Ink : InkSoft, 26,
                    () =>
                    {
                        bool now = WeaponCatalog.ToggleAttachment(w, slot);
                        Confirm();
                        ShowToast(lab + (now ? L(" EQUIPPED", " বসানো হয়েছে")
                                             : L(" REMOVED", " খোলা হয়েছে")));
                        RebuildKeep("GunDetail");
                    }, on);
                DrawIcon(chip.transform, i == 0 ? "cross" : "gun",
                    on ? Ink : Cyan, new Vector2(0.5f, 0.70f), 42f);
                Label(chip.transform, lab, 24, on ? Ink : InkSoft,
                    new Vector2(0.5f, 0.38f), new Vector2(228f, 34f));
                Label(chip.transform, on ? L("ON • ", "চালু • ") + slotFx[i] : slotFx[i],
                    20, on ? Ink : Cyan, new Vector2(0.5f, 0.14f),
                    new Vector2(228f, 30f));
            }
            var skinChip = Btn(panel.transform, "", new Vector2(0.155f + 4 * 0.133f, 0.175f),
                new Vector2(228f, 104f), Glass, InkSoft, 26,
                () =>
                {
                    int cur = StoreState.EquippedSkin;
                    for (int k = 1; k <= StoreState.Skins.Length; k++)
                    {
                        int nxt = (cur + k) % StoreState.Skins.Length;
                        if (StoreState.OwnsSkin(nxt))
                        {
                            StoreState.BuyOrEquipSkin(nxt);
                            Confirm();
                            ShowToast(L("SKIN: ", "স্কিন: ") +
                                      StoreState.Skins[nxt].Name);
                            RebuildKeep("GunDetail");
                            return;
                        }
                    }
                }, false);
            DrawIcon(skinChip.transform, "store", Cyan, new Vector2(0.5f, 0.70f), 42f);
            Label(skinChip.transform, L("SKIN", "স্কিন"), 24, InkSoft,
                new Vector2(0.5f, 0.38f), new Vector2(228f, 34f));
            Label(skinChip.transform, StoreState.Skins[StoreState.EquippedSkin].Name,
                18, Cyan, new Vector2(0.5f, 0.14f), new Vector2(228f, 30f));

            // stats panel right
            var stats = GlassCard(panel.transform, new Vector2(0.855f, 0.52f),
                new Vector2(430f, 560f));
            Label(stats, "STATS", 40, Orange, new Vector2(0.5f, 0.90f),
                new Vector2(380f, 56f));
            StatRow(stats, L("DAMAGE", "ক্ষতি"), w.Damage / 360f,
                w.Damage.ToString(), 0.76f);
            StatRow(stats, L("RANGE", "দূরত্ব"), w.RangeMeters / 95f,
                w.RangeMeters.ToString("0") + "m", 0.58f);
            StatRow(stats, L("FIRE RATE", "গতির হার"), w.Rpm / 960f,
                w.Rpm.ToString(), 0.40f);
            StatRow(stats, L("MAGAZINE", "ম্যাগাজিন"),
                WeaponCatalog.EffectiveMag(w) / 112f,
                WeaponCatalog.EffectiveMag(w).ToString(), 0.22f);

            bool equipped = w.Id == WeaponCatalog.EquippedId;
            Btn(panel.transform,
                equipped ? L("✓ EQUIPPED", "✓ ব্যবহার হচ্ছে") : L("EQUIP", "বসাও"),
                new Vector2(0.855f, 0.175f), new Vector2(430f, 104f),
                equipped ? GlassLight : Orange, Ink, 44,
                EquipSelected, !equipped);
            Btn(panel.transform, L("‹ PREV", "‹ আগের"), new Vector2(0.135f, 0.068f),
                new Vector2(300f, 80f), Glass, InkSoft, 32,
                () => { _selected = (_selected + WeaponCatalog.All.Count - 1) %
                    WeaponCatalog.All.Count; RebuildKeep("GunDetail"); }, false);
            Btn(panel.transform, L("NEXT ›", "পরের ›"), new Vector2(0.705f, 0.068f),
                new Vector2(300f, 80f), Glass, InkSoft, 32,
                () => { _selected = (_selected + 1) % WeaponCatalog.All.Count;
                    RebuildKeep("GunDetail"); }, false);
        }

        private void StatRow(Transform parent, string label, float frac,
            string value, float y)
        {
            var lab = Label(parent, label, 27, InkSoft, new Vector2(0f, y + 0.045f),
                new Vector2(300f, 38f), TextAnchor.MiddleLeft);
            lab.rectTransform.anchoredPosition = new Vector2(34f, 0f);
            var val = Label(parent, value, 29, Ink, new Vector2(1f, y + 0.045f),
                new Vector2(130f, 40f), TextAnchor.MiddleRight);
            val.rectTransform.anchoredPosition = new Vector2(-34f, 0f);
            var bgBar = Img(parent, "StatBg", _rounded,
                new Color(0.10f, 0.16f, 0.24f, 1f), new Vector2(0.5f, y - 0.02f),
                new Vector2(362f, 17f));
            bgBar.type = Image.Type.Sliced; bgBar.raycastTarget = false;
            var fill = Img(bgBar.transform, "StatFill", _rounded, OrangeHot,
                new Vector2(0f, 0.5f),
                new Vector2(362f * Mathf.Clamp01(frac), 17f));
            fill.type = Image.Type.Sliced; fill.raycastTarget = false;
            fill.rectTransform.pivot = new Vector2(0f, 0.5f);
            fill.rectTransform.anchoredPosition = Vector2.zero;
        }

        // ================= LOBBY (Gemini screen 4) =================
        private void BuildLobby(Transform parent)
        {
            var panel = Panel(parent, "Lobby");
            Header(panel.transform, L("LOBBY", "লবি"));

            string[] modes = { "solo", "ffa", "teams" };
            string[] modeLabels = { L("SOLO", "সোলো"),
                L("FREE FOR ALL", "সবাই বনাম সবাই"), L("TEAMS", "দল বনাম দল") };
            string curMode = PlayerPrefs.GetString("of_mode", "ffa");
            for (int i = 0; i < 3; i++)
            {
                string mode = modes[i];
                bool on = curMode == mode;
                Btn(panel.transform, modeLabels[i],
                    new Vector2(0.315f + i * 0.185f, 0.815f),
                    new Vector2(330f, 70f), on ? Orange : GlassLight,
                    on ? Ink : InkSoft, 31,
                    () =>
                    {
                        PlayerPrefs.SetString("of_mode", mode);
                        PlayerPrefs.Save();
                        if (mode == "solo") OnPlayMode?.Invoke("solo");
                        else RebuildKeep("Lobby");
                    }, on);
            }

            // CREATE ROOM card
            var left = GlassCard(panel.transform, new Vector2(0.275f, 0.545f),
                new Vector2(800f, 430f));
            Label(left, L("CREATE ROOM", "রুম বানাও"), 44, OrangeHot,
                new Vector2(0.5f, 0.845f), new Vector2(700f, 62f));
            var codeBox = Img(left, "CodeBox", Art("chip_dark") ?? _rounded,
                Art("chip_dark") != null ? Color.white : GlassLight,
                new Vector2(0.5f, 0.63f), new Vector2(620f, 104f));
            codeBox.type = Image.Type.Sliced; codeBox.raycastTarget = false;
            string code = PlayerPrefs.GetString("of_room", "------");
            _roomCodeText = Label(codeBox.transform,
                L("ROOM CODE:  ", "রুম কোড:  ") + code, 44, Ink,
                new Vector2(0.5f, 0.5f), new Vector2(620f, 104f));
            Btn(left, L("CREATE ROOM", "রুম বানাও"), new Vector2(0.5f, 0.36f),
                new Vector2(520f, 96f), Orange, Ink, 42, () =>
                {
                    var mp = MultiplayerClient.Ensure(); WireMp(mp);
                    mp.CreateRoom(PlayerPrefs.GetString("of_mode", "ffa"),
                        StoreState.PlayerName);
                    ShowToast(L("CONNECTING TO SERVER…", "সার্ভারে যোগ হচ্ছে…"));
                }, true);
            Btn(left, L("COPY CODE", "কোড কপি"), new Vector2(0.5f, 0.135f),
                new Vector2(420f, 72f), GlassLight, Cyan, 31, () =>
                {
                    GUIUtility.systemCopyBuffer =
                        PlayerPrefs.GetString("of_room", "");
                    ShowToast(L("ROOM CODE COPIED", "রুম কোড কপি হয়েছে"));
                }, false);

            // JOIN ROOM card
            var right = GlassCard(panel.transform, new Vector2(0.725f, 0.545f),
                new Vector2(800f, 430f));
            Label(right, L("JOIN ROOM", "রুমে ঢোকো"), 44, Ink,
                new Vector2(0.5f, 0.845f), new Vector2(700f, 62f));
            _joinInput = BuildTextInput(right, new Vector2(0.5f, 0.63f),
                new Vector2(620f, 104f),
                L("ENTER ROOM CODE", "রুম কোড লিখুন"), 6);
            Btn(right, L("JOIN", "ঢোকো"), new Vector2(0.5f, 0.36f),
                new Vector2(520f, 96f), GlassLight, Cyan, 42, () =>
                {
                    string joinCode = _joinInput != null
                        ? _joinInput.text.Trim().ToUpperInvariant() : "";
                    if (string.IsNullOrEmpty(joinCode))
                    {
                        ShowToast(L("ENTER A ROOM CODE FIRST",
                            "আগে রুম কোড দাও"));
                        return;
                    }
                    PlayerPrefs.SetString("of_room", joinCode);
                    PlayerPrefs.Save();
                    var mp = MultiplayerClient.Ensure(); WireMp(mp);
                    mp.JoinRoom(joinCode, StoreState.PlayerName);
                    ShowToast(L("JOINING ROOM…", "রুমে ঢুকছে…"));
                }, false);
            Label(right, L("SERVER LIVE • FREE • SOLO WORKS OFFLINE",
                    "সার্ভার চালু • ফ্রি • Solo অফলাইনে চলবে"),
                26, InkSoft, new Vector2(0.5f, 0.135f), new Vector2(720f, 44f));

            // player slots row
            for (int i = 0; i < 4; i++)
            {
                bool me = i == 0;
                var slot = Img(panel.transform, "PlayerSlot",
                    Art("chip_dark") ?? _rounded,
                    Art("chip_dark") != null ? Color.white : Glass,
                    new Vector2(0.185f + i * 0.21f, 0.245f),
                    new Vector2(380f, 92f));
                slot.type = Image.Type.Sliced; slot.raycastTarget = false;
                var av = Img(slot.transform, "Av", _circle,
                    me ? Orange : CyanDim, new Vector2(0f, 0.5f),
                    new Vector2(58f, 58f));
                av.rectTransform.anchoredPosition = new Vector2(46f, 0f);
                Label(slot.transform,
                    me ? StoreState.PlayerName.Substring(0, 1) : "?",
                    32, Ink, new Vector2(0f, 0.5f), new Vector2(58f, 58f))
                    .rectTransform.anchoredPosition = new Vector2(46f, 0f);
                var nm = Label(slot.transform,
                    me ? StoreState.PlayerName.ToUpper() + "  •  " +
                         (_ready ? L("READY", "প্রস্তুত") : L("HOST", "হোস্ট"))
                       : L("WAITING…", "অপেক্ষা…"),
                    29, me ? Ink : InkSoft, new Vector2(0f, 0.5f),
                    new Vector2(290f, 56f), TextAnchor.MiddleLeft);
                nm.rectTransform.anchoredPosition = new Vector2(88f, 0f);
                _slotLabels.Add(nm);
            }
            Btn(panel.transform, L("▶ QUICK PLAY — PUBLIC ONLINE", "▶ কুইক প্লে — পাবলিক অনলাইন"),
                new Vector2(0.5f, 0.162f), new Vector2(760f, 70f),
                Orange, Ink, 38, () => StartQuickPlay(), true);
            _lobbyStatus = Label(panel.transform,
                L("CREATE A ROOM OR JOIN WITH A CODE — FRIENDS ONLINE",
                  "রুম বানাও বা কোড দিয়ে ঢোকো — বন্ধুরা অনলাইনে"),
                30, Cyan, new Vector2(0.5f, 0.318f), new Vector2(1500f, 44f));

            var ready = Btn(panel.transform, "", new Vector2(0.335f, 0.085f),
                new Vector2(560f, 100f), GlassLight, Ink, 46, () =>
                {
                    _ready = !_ready;
                    _readyLabel.text = _ready
                        ? L("✓ READY!", "✓ প্রস্তুত!") : L("READY", "প্রস্তুত");
                    var mp = MultiplayerClient.Ensure(); WireMp(mp);
                    mp.SetReady(_ready);
                    Confirm();
                }, false);
            _readyBg = ready.GetComponent<Image>();
            _readyLabel = Label(ready.transform, L("READY", "প্রস্তুত"), 46, Ink,
                new Vector2(0.5f, 0.5f), new Vector2(560f, 100f));
            Btn(panel.transform, L("▶ START MATCH", "▶ ম্যাচ শুরু"),
                new Vector2(0.665f, 0.085f), new Vector2(560f, 100f),
                Orange, Ink, 46, () =>
                {
                    var mp = MultiplayerClient.Ensure(); WireMp(mp);
                    mp.StartMatch();
                    ShowToast(L("STARTING… (HOST ONLY, 2+ PLAYERS)",
                        "শুরু হচ্ছে… (শুধু হোস্ট, ২+ খেলোয়াড়)"));
                }, true);
        }


        // ================= QUICK PLAY SEARCHING (v21 public match) =================
        private void BuildSearching(Transform parent)
        {
            var panel = Panel(parent, "Searching");
            Header(panel.transform, L("QUICK PLAY", "কুইক প্লে"));
            var card = GlassCard(panel.transform, new Vector2(0.5f, 0.52f),
                new Vector2(1100f, 560f));
            Label(card, L("SEARCHING FOR PLAYERS…", "খেলোয়াড় খোঁজা হচ্ছে…"),
                56, OrangeHot, new Vector2(0.5f, 0.80f), new Vector2(1000f, 80f));
            _searchCount = Label(card, L("1 PLAYER FOUND", "১ জন খেলোয়াড় পাওয়া গেছে"),
                44, Ink, new Vector2(0.5f, 0.58f), new Vector2(1000f, 70f));
            _searchStatus = Label(card,
                L("Waiting for other Open Fight players online…",
                  "অনলাইনে অন্য Open Fight খেলোয়াড়ের অপেক্ষা…"),
                32, Cyan, new Vector2(0.5f, 0.42f), new Vector2(1000f, 90f));
            Label(card,
                L("Match starts automatically with 2+ players. No fake players.",
                  "২+ খেলোয়াড় হলেই ম্যাচ নিজে শুরু হবে। ভুয়া খেলোয়াড় নেই।"),
                27, InkSoft, new Vector2(0.5f, 0.24f), new Vector2(1000f, 60f));
            Btn(panel.transform, L("✕ CANCEL", "✕ বাতিল"),
                new Vector2(0.5f, 0.13f), new Vector2(520f, 100f),
                GlassLight, Red, 44, () =>
                {
                    var mp = MultiplayerClient.Ensure(); WireMp(mp);
                    mp.CancelQuick();
                    Show("Home");
                    ShowToast(L("SEARCH CANCELLED", "খোঁজা বাতিল"));
                }, false);
        }

        public void StartQuickPlay()
        {
            Show("Searching");
            if (_searchCount != null)
                _searchCount.text = L("CONNECTING…", "যোগ হচ্ছে…");
            if (_searchStatus != null)
                _searchStatus.text = L("Joining public queue…", "পাবলিক কিউতে ঢুকছে…");
            var mp = MultiplayerClient.Ensure(); WireMp(mp);
            mp.QuickPlay(StoreState.PlayerName);
        }

        private void OnMpQueue(int found, int countdown)
        {
            if (_searchCount != null)
                _searchCount.text = found + L(" PLAYER(S) FOUND", " জন খেলোয়াড় পাওয়া গেছে");
            if (_searchStatus != null)
                _searchStatus.text = countdown > 0
                    ? L("MATCH FOUND — STARTING IN ", "ম্যাচ পাওয়া গেছে — শুরু ") + countdown + "s"
                    : L("Waiting for other Open Fight players online…",
                        "অনলাইনে অন্য Open Fight খেলোয়াড়ের অপেক্ষা…");
        }

        private void OnMpRoomCode(string code)
        {
            if (_roomCodeText != null && !string.IsNullOrEmpty(code))
                _roomCodeText.text = L("ROOM CODE:  ", "রুম কোড:  ") + code;
        }
        private void WireMp(MultiplayerClient mp)
        {
            mp.OnStatus -= OnMpStatus; mp.OnStatus += OnMpStatus;
            mp.OnRoomCode -= OnMpRoomCode; mp.OnRoomCode += OnMpRoomCode;
            mp.OnPlayers -= OnMpPlayers; mp.OnPlayers += OnMpPlayers;
            mp.OnQueue -= OnMpQueue; mp.OnQueue += OnMpQueue;
        }
        private void OnMpStatus(string msg)
        {
            if (_lobbyStatus != null) _lobbyStatus.text = msg;
            if (_current == "Searching" && _searchStatus != null &&
                !msg.StartsWith("SEARCHING") && !msg.StartsWith("MATCH FOUND"))
                _searchStatus.text = msg;
            ShowToast(msg);
        }
        private void OnMpPlayers(System.Collections.Generic.List<MultiplayerClient.PlayerInfo> players)
        {
            for (int i = 0; i < _slotLabels.Count; i++)
            {
                if (_slotLabels[i] == null) continue;
                _slotLabels[i].text = i < players.Count
                    ? players[i].name.ToUpper() + (players[i].isHost ? "  •  HOST" : "") +
                      (players[i].ready ? "  ✓" : "")
                    : L("WAITING…", "অপেক্ষা…");
            }
            if (_lobbyStatus != null)
                _lobbyStatus.text = players.Count + L(" PLAYER(S) IN ROOM — HOST TAPS START MATCH",
                    " জন রুমে — হোস্ট START MATCH চাপবে");
        }

        // ================= STORE (Gemini screen 7) =================
        private void BuildStore(Transform parent)
        {
            var panel = Panel(parent, "Store");
            Header(panel.transform, L("STORE", "দোকান"));
            if (_storeSkin < 0) _storeSkin = StoreState.EquippedSkin;
            var sel = StoreState.Skins[_storeSkin];

            // featured bundle
            var feat = GlassCard(panel.transform, new Vector2(0.5f, 0.615f),
                new Vector2(1560f, 380f));
            var featTag = Label(feat, L("FEATURED BUNDLE", "বিশেষ বান্ডল"), 28,
                OrangeHot, new Vector2(0f, 0.82f), new Vector2(500f, 44f),
                TextAnchor.MiddleLeft);
            featTag.rectTransform.anchoredPosition = new Vector2(48f, 0f);
            var featName = Label(feat, sel.Name.ToUpper(), 72, Ink,
                new Vector2(0f, 0.55f), new Vector2(640f, 160f),
                TextAnchor.MiddleLeft);
            featName.rectTransform.anchoredPosition = new Vector2(48f, 0f);
            var featSub = Label(feat,
                L("GUN SKIN  •  FREE COINS ONLY  •  NO REAL MONEY",
                  "গান স্কিন  •  শুধু ফ্রি কয়েন  •  আসল টাকা নয়"),
                27, InkSoft, new Vector2(0f, 0.33f), new Vector2(700f, 44f),
                TextAnchor.MiddleLeft);
            featSub.rectTransform.anchoredPosition = new Vector2(48f, 0f);
            ArtImg(feat, "store_rifle", new Vector2(0.70f, 0.55f),
                new Vector2(780f, 300f));
            bool skinEquipped = _storeSkin == StoreState.EquippedSkin;
            string skinBtn = skinEquipped ? L("✓ EQUIPPED", "✓ ব্যবহার হচ্ছে")
                : StoreState.OwnsSkin(_storeSkin) ? L("EQUIP SKIN", "স্কিন বসাও")
                : L("BUY  •  ", "কিনুন  •  ") + sel.Price + L(" COINS", " কয়েন");
            Btn(feat, skinBtn, new Vector2(0.855f, 0.18f),
                new Vector2(400f, 84f),
                skinEquipped ? GlassLight : Orange, Ink, 34, () =>
                {
                    if (StoreState.BuyOrEquipSkin(_storeSkin))
                    {
                        ShowToast(L("SKIN EQUIPPED: ", "স্কিন বসেছে: ") + sel.Name);
                        RebuildKeep("Store");
                    }
                    else ShowToast(L("NOT ENOUGH COINS — PLAY SOLO TO EARN",
                        "কয়েন কম — Solo খেলে জমাও"));
                }, !skinEquipped);
            // skin swatches
            for (int i = 0; i < StoreState.Skins.Length; i++)
            {
                int idx = i; var sk = StoreState.Skins[i];
                var sw = Btn(feat, StoreState.OwnsSkin(i) ? "✓" : "",
                    new Vector2(0.045f + i * 0.052f, 0.18f),
                    new Vector2(64f, 64f), GlassLight, Ink, 28,
                    () => { _storeSkin = idx; RebuildKeep("Store"); }, false);
                sw.GetComponent<Image>().color = sk.Body2;
            }

            // bottom 4 cards
            StoreCard(panel.transform, 0.155f, "store",
                L("SUPPLY DROP", "সাপ্লাই ড্রপ"),
                L("FREE 200 COINS\nEVERY DAY", "প্রতিদিন ফ্রি\n200 কয়েন"),
                L("OPEN", "খোলো"), () => Show("Supply"));
            StoreCard(panel.transform, 0.385f, "cross",
                L("ENERGY CELL", "এনার্জি সেল"),
                L("OWNED: ", "আছে: ") + StoreState.EnergyCells +
                L("\n+100 HP NEXT SOLO", "\nপরের Solo-তে +100 HP"),
                L("BUY  •  150", "কিনুন  •  150"), () =>
                {
                    if (StoreState.BuyEnergy(1, 150))
                    {
                        ShowToast(L("ENERGY CELL ADDED ✓", "এনার্জি সেল যোগ হয়েছে ✓"));
                        RebuildKeep("Store");
                    }
                    else ShowToast(L("NOT ENOUGH COINS — PLAY SOLO TO EARN",
                        "কয়েন কম — Solo খেলে জমাও"));
                });
            StoreCard(panel.transform, 0.615f, "gun",
                L("ENERGY x3", "এনার্জি x3"),
                L("3 CELLS\nSAVE 50 COINS", "৩টা সেল\n50 কয়েন ছাড়"),
                L("BUY  •  400", "কিনুন  •  400"), () =>
                {
                    if (StoreState.BuyEnergy(3, 400))
                    {
                        ShowToast(L("3 ENERGY CELLS ADDED ✓", "৩টা এনার্জি সেল যোগ হয়েছে ✓"));
                        RebuildKeep("Store");
                    }
                    else ShowToast(L("NOT ENOUGH COINS — PLAY SOLO TO EARN",
                        "কয়েন কম — Solo খেলে জমাও"));
                });
            string passBtn = !StoreState.HasPass
                ? L("BUY  •  800", "কিনুন  •  800")
                : StoreState.CanClaimPassReward
                    ? L("CLAIM REWARD", "Reward নিন")
                    : L("✓ PASS OWNED", "✓ পাস আছে");
            int claimed = StoreState.PassClaimed;
            int totalKills = PlayerPrefs.GetInt("of_total_kills", 0);
            string passSub = StoreState.HasPass
                ? (claimed >= StoreState.PassKillGoals.Length
                    ? L("ALL REWARDS\nCLAIMED ✓", "সব reward\nনেওয়া হয়েছে ✓")
                    : L("NEXT: ", "পরের: ") + totalKills + "/" +
                      StoreState.PassKillGoals[claimed] + L(" KILLS", " kill"))
                : L("2x COINS  •  +50 HP\nKILL REWARDS", "2x কয়েন  •  +50 HP\nKill reward");
            StoreCard(panel.transform, 0.845f, "rank",
                L("SPECIAL PASS", "বিশেষ পাস"), passSub, passBtn, () =>
                {
                    if (!StoreState.HasPass)
                    {
                        if (StoreState.BuyPass())
                        {
                            ShowToast(L("SPECIAL PASS ACTIVE ✓", "বিশেষ পাস চালু ✓"));
                            RebuildKeep("Store");
                        }
                        else ShowToast(L("NOT ENOUGH COINS — PLAY SOLO TO EARN",
                            "কয়েন কম — Solo খেলে জমাও"));
                    }
                    else if (StoreState.CanClaimPassReward)
                    {
                        int r = StoreState.ClaimPassReward();
                        ShowToast("+" + r + L(" COINS CLAIMED ✓", " কয়েন পেয়েছো ✓"));
                        RebuildKeep("Store");
                    }
                    else ShowToast(L("PLAY SOLO — REACH THE KILL GOAL",
                        "Solo খেলো — kill goal পূরণ করো"));
                });
        }

        private void StoreCard(Transform parent, float x, string icon,
            string title, string sub, string btnLabel, Action onClick)
        {
            var card = GlassCard(parent, new Vector2(x, 0.275f),
                new Vector2(400f, 330f));
            DrawIcon(card, icon, OrangeHot, new Vector2(0.5f, 0.78f), 92f);
            Label(card, title, 38, Ink, new Vector2(0.5f, 0.545f),
                new Vector2(380f, 52f));
            Label(card, sub, 27, InkSoft, new Vector2(0.5f, 0.375f),
                new Vector2(380f, 84f));
            Btn(card, btnLabel, new Vector2(0.5f, 0.135f),
                new Vector2(300f, 74f), Orange, Ink, 32, onClick, true);
        }

        // ================= SUPPLY DROP (Gemini screen 8) =================
        private void BuildSupply(Transform parent)
        {
            var panel = Panel(parent, "Supply");
            Header(panel.transform, L("SUPPLY DROP", "সাপ্লাই ড্রপ"));
            string today = DateTime.Now.ToString("yyyyMMdd");
            bool ready = PlayerPrefs.GetString("of_supply_drop", "") != today;
            Label(panel.transform,
                ready ? L("YOUR DAILY DROP IS READY", "আজকের ড্রপ তৈরি")
                      : L("NEXT DROP TOMORROW", "পরের ড্রপ আগামীকাল"),
                30, Cyan, new Vector2(0.5f, 0.815f), new Vector2(1000f, 46f));
            Glow(panel.transform, new Vector2(0.5f, 0.52f), 860f,
                new Color(0f, 0.75f, 1f, 0.38f));
            var disc = Img(panel.transform, "CrateDisc", _circle,
                new Color(0f, 0.75f, 0.95f, 0.20f), new Vector2(0.5f, 0.315f),
                new Vector2(700f, 140f));
            disc.raycastTarget = false;
            ArtImg(panel.transform, "crate", new Vector2(0.5f, 0.52f),
                new Vector2(680f, 460f));
            Btn(panel.transform,
                ready ? L("CLAIM 200 COINS", "200 কয়েন নিন")
                      : L("✓ CLAIMED TODAY", "✓ আজকে নেওয়া হয়েছে"),
                new Vector2(0.5f, 0.205f), new Vector2(600f, 104f),
                ready ? Orange : GlassLight, Ink, 44, () =>
                {
                    if (!ready)
                    {
                        ShowToast(L("ALREADY CLAIMED TODAY", "আজকে নেওয়া হয়ে গেছে"));
                        return;
                    }
                    PlayerPrefs.SetString("of_supply_drop", today);
                    PlayerPrefs.Save();
                    StoreState.AddCoins(200);
                    Confirm();
                    ShowToast(L("+200 COINS  •  BALANCE ", "+200 কয়েন  •  ব্যালান্স ") +
                              StoreState.Coins);
                    RebuildKeep("Supply");
                }, ready);
            // reward chips
            RewardChip(panel.transform, 0.32f, L("200\nCOINS", "200\nকয়েন"));
            RewardChip(panel.transform, 0.50f, L("DAILY\nDROP", "প্রতিদিনের\nড্রপ"));
            RewardChip(panel.transform, 0.68f,
                L("BALANCE\n", "ব্যালান্স\n") + StoreState.Coins);
        }

        private void RewardChip(Transform parent, float x, string text)
        {
            var chip = Img(parent, "RewardChip", Art("chip_dark") ?? _rounded,
                Art("chip_dark") != null ? Color.white : Glass,
                new Vector2(x, 0.075f), new Vector2(300f, 104f));
            chip.type = Image.Type.Sliced; chip.raycastTarget = false;
            Label(chip.transform, text, 30, Ink, new Vector2(0.5f, 0.5f),
                new Vector2(300f, 104f));
        }

        // ================= SETTINGS (Gemini screen 10) =================
        private void BuildSettings(Transform parent)
        {
            var panel = Panel(parent, "Settings");
            Header(panel.transform, Localization.T("settings"));
            string[] tabs = { L("GENERAL", "সাধারণ"), L("GRAPHICS", "গ্রাফিক্স"),
                L("CONTROLS", "কন্ট্রোল"), L("AUDIO", "শব্দ"),
                L("SAFETY", "নিরাপত্তা"), L("ABOUT", "সম্পর্কে") };
            string[] tabIcons = { "gear", "cross", "lobby", "store", "team", "home" };
            var pages = new GameObject[tabs.Length];
            for (int i = 0; i < tabs.Length; i++)
            {
                int idx = i;
                bool on = _settingsTab == i;
                var tab = Btn(panel.transform, "",
                    new Vector2(0.125f, 0.755f - i * 0.108f),
                    new Vector2(380f, 92f), on ? Orange : Glass,
                    on ? Ink : InkSoft, 34,
                    () => { _settingsTab = idx; RebuildKeep("Settings"); }, on);
                DrawIcon(tab.transform, tabIcons[i], on ? Ink : Cyan,
                    new Vector2(0.5f, 0.5f), 48f)
                    .GetComponent<RectTransform>().anchoredPosition =
                        new Vector2(-140f, 0f);
                var tl = Label(tab.transform, tabs[i], 35, on ? Ink : InkSoft,
                    new Vector2(0.5f, 0.5f), new Vector2(280f, 70f),
                    TextAnchor.MiddleLeft);
                tl.rectTransform.anchoredPosition = new Vector2(-100f, 0f);

                var pageCard = GlassCard(panel.transform,
                    new Vector2(0.615f, 0.485f), new Vector2(1280f, 700f));
                pageCard.gameObject.name = "SettingsPage" + i;
                pageCard.gameObject.SetActive(on);
                pages[i] = pageCard.gameObject;
            }
            // GENERAL
            var g = pages[0].transform;
            PageTitle(g, L("GENERAL", "সাধারণ"));
            RowLabel(g, Localization.T("language"), 0.78f);
            SegBtn(g, "ENGLISH", 0.52f, 0.78f, !Bn,
                () => Localization.SetLanguage("en"));
            var bnBtn = SegBtn(g, "বাংলা", 0.80f, 0.78f, Bn,
                () => Localization.SetLanguage("bn"));
            var bnLab = bnBtn.GetComponentInChildren<Text>();
            if (bnLab != null) bnLab.font = UiFont.Bengali();
            RowLabel(g, L("PLAYER NAME", "খেলোয়াড়ের নাম"), 0.62f);
            var nameInput = BuildTextInput(g, new Vector2(0.66f, 0.62f),
                new Vector2(640f, 80f), L("TYPE YOUR NAME", "নাম লিখুন"), 14);
            nameInput.text = StoreState.PlayerName;
            Btn(g, L("SAVE NAME", "নাম সেভ"), new Vector2(0.66f, 0.47f),
                new Vector2(400f, 78f), Orange, Ink, 33, () =>
                {
                    StoreState.PlayerName = nameInput.text;
                    ShowToast(L("PLAYER NAME SAVED: ", "নাম সেভ হয়েছে: ") +
                              StoreState.PlayerName);
                    RebuildKeep("Settings");
                }, true);
            Label(g, "OPEN FIGHT  •  " + L("VERSION ", "সংস্করণ ") +
                     Application.version,
                28, InkSoft, new Vector2(0.5f, 0.30f), new Vector2(900f, 46f));
            Btn(g, L("HOW TO PLAY", "কীভাবে খেলবে"), new Vector2(0.5f, 0.17f),
                new Vector2(520f, 80f), GlassLight, Cyan, 33,
                () => Show("Howto"), false);
            // GRAPHICS
            var gr = pages[1].transform;
            PageTitle(gr, L("GRAPHICS", "গ্রাফিক্স"));
            RowLabel(gr, Localization.T("quality"), 0.80f);
            string[] q = { "low", "medium", "high" };
            int curQ = Mathf.Clamp(PlayerPrefs.GetInt("of_quality", 1), 0, 2);
            for (int i = 0; i < 3; i++)
            {
                int level = i;
                SegBtn(gr, Localization.T(q[i]), 0.42f + i * 0.24f, 0.80f,
                    curQ == i, () =>
                    {
                        QualitySettings.SetQualityLevel(level, true);
                        PlayerPrefs.SetInt("of_quality", level);
                        PlayerPrefs.Save();
                        RebuildKeep("Settings");
                    });
            }
            RowLabel(gr, L("RESOLUTION", "রেজোলিউশন"), 0.66f);
            int res = PlayerPrefs.GetInt("of_resolution", 1);
            string[] resNames = { "720p", "1080p", "NATIVE" };
            for (int i = 0; i < 3; i++)
            {
                int ri = i;
                SegBtn(gr, resNames[i], 0.42f + i * 0.24f, 0.66f, res == i,
                    () =>
                    {
                        PlayerPrefs.SetInt("of_resolution", ri);
                        PlayerPrefs.Save();
                        RebuildKeep("Settings");
                    });
            }
            RowLabel(gr, "FPS", 0.52f);
            int[] fps = { 30, 60, 120 };
            int curFps = PlayerPrefs.GetInt("of_fps", 60);
            for (int i = 0; i < 3; i++)
            {
                int f = fps[i];
                SegBtn(gr, f.ToString(), 0.42f + i * 0.24f, 0.52f,
                    curFps == f, () =>
                    {
                        PlayerPrefs.SetInt("of_fps", f);
                        PlayerPrefs.Save();
                        Application.targetFrameRate = f;
                        RebuildKeep("Settings");
                    });
            }
            ToggleRow(gr, L("SHADOWS", "ছায়া"), 0.38f, "of_shadows", () =>
                QualitySettings.shadows =
                    PlayerPrefs.GetInt("of_shadows", 0) == 1
                        ? ShadowQuality.All : ShadowQuality.Disable);
            ToggleRow(gr, L("ANTI-ALIASING", "অ্যান্টি-অ্যালিয়াসিং"), 0.25f,
                "of_msaa", () =>
                QualitySettings.antiAliasing =
                    PlayerPrefs.GetInt("of_msaa", 1) == 1 ? 4 : 0);
            RowLabel(gr, L("EFFECTS", "ইফেক্ট"), 0.12f);
            int fx = PlayerPrefs.GetInt("of_effects", 1);
            SegBtn(gr, L("LOW", "কম"), 0.54f, 0.12f, fx == 0,
                () => { PlayerPrefs.SetInt("of_effects", 0); PlayerPrefs.Save();
                        RebuildKeep("Settings"); });
            SegBtn(gr, L("HIGH", "বেশি"), 0.78f, 0.12f, fx == 1,
                () => { PlayerPrefs.SetInt("of_effects", 1); PlayerPrefs.Save();
                        RebuildKeep("Settings"); });
            // CONTROLS
            var c = pages[2].transform;
            PageTitle(c, L("CONTROLS", "কন্ট্রোল"));
            RowLabel(c, Localization.T("sensitivity"), 0.80f);
            var sensVal = Label(c,
                PlayerPrefs.GetFloat("of_sensitivity", 1f).ToString("0.0") + "x",
                36, OrangeHot, new Vector2(0.93f, 0.80f), new Vector2(130f, 54f));
            BuildSlider(c, new Vector2(0.64f, 0.80f), new Vector2(500f, 30f),
                0.4f, 2.0f, PlayerPrefs.GetFloat("of_sensitivity", 1f), v =>
                {
                    PlayerPrefs.SetFloat("of_sensitivity", v);
                    PlayerPrefs.Save();
                    sensVal.text = v.ToString("0.0") + "x";
                });
            ToggleRow(c, Localization.T("vibration"), 0.65f, "of_vibration");
            ToggleRow(c, L("SCREEN SHAKE", "স্ক্রিন কাঁপা"), 0.52f, "of_shake");
            ToggleRow(c, L("MUZZLE FLASH", "গুলির আলো"), 0.39f, "of_muzzle");
            ToggleRow(c, L("INVERT AIM Y", "উল্টো নিশানা Y"), 0.26f, "of_invert_y");
            Label(c, L("TURN THE PHONE TO AIM  •  DOUBLE-TAP RECENTERS",
                    "ফোন ঘুরিয়ে নিশানা করো  •  দুইবার ট্যাপে মাঝখানে ফিরবে"),
                27, InkSoft, new Vector2(0.5f, 0.12f), new Vector2(1100f, 46f));
            // AUDIO
            var a = pages[3].transform;
            PageTitle(a, L("AUDIO", "শব্দ"));
            ToggleRow(a, Localization.T("sound"), 0.78f, "of_sound");
            ToggleRow(a, Localization.T("music"), 0.64f, "of_music");
            RowLabel(a, L("MASTER VOLUME", "মূল শব্দ"), 0.48f);
            BuildSlider(a, new Vector2(0.66f, 0.48f), new Vector2(520f, 30f),
                0f, 1f, PlayerPrefs.GetFloat("of_volume", 1f), v =>
                {
                    PlayerPrefs.SetFloat("of_volume", v);
                    PlayerPrefs.Save();
                    AudioListener.volume = v;
                });
            RowLabel(a, L("MUSIC VOLUME", "গানের শব্দ"), 0.33f);
            BuildSlider(a, new Vector2(0.66f, 0.33f), new Vector2(520f, 30f),
                0f, 1f, PlayerPrefs.GetFloat("of_music_volume", 0.6f), v =>
                {
                    PlayerPrefs.SetFloat("of_music_volume", v);
                    PlayerPrefs.Save();
                });
            // SAFETY
            var sf = pages[4].transform;
            PageTitle(sf, L("SAFETY", "নিরাপত্তা"));
            ToggleRow(sf, L("BLOOD (REAL PLAYER)", "রক্ত (আসল খেলোয়াড়)"),
                0.78f, "of_blood");
            ToggleRow(sf, L("PERSON DETECTION", "মানুষ detection"), 0.64f,
                "of_person_detect");
            ToggleRow(sf, L("REDUCE FLASHES", "ঝলক কমাও"), 0.50f,
                "of_reduce_flash");
            ToggleRow(sf, L("COMFORT VIGNETTE", "আরাম ভিনিয়েট"), 0.36f,
                "of_comfort");
            Label(sf, L("PRIVATE SPACE ONLY. CONSENTING PLAYERS ONLY.\nSTAND IN ONE SPOT, CLEAR TRIP HAZARDS, STOP IF DIZZY.",
                    "শুধু নিজের জায়গায়, সম্মতি দেওয়া খেলোয়াড়ের সাথে।\nএক জায়গায় দাঁড়াও, বাধা সরাও, মাথা ঘুরলে থামো।"),
                28, OrangeHot, new Vector2(0.5f, 0.16f), new Vector2(1120f, 110f));
            // ABOUT tab
            var ab = pages[5].transform;
            PageTitle(ab, L("ABOUT", "সম্পর্কে"));
            Label(ab, "OPEN FIGHT\n\n" + L("CREATED BY ZOBAYER", "তৈরি করেছেন ZOBAYER") +
                "\nWhatsApp: 01611649753\n" + L("VERSION ", "সংস্করণ ") +
                Application.version,
                37, Ink, new Vector2(0.5f, 0.58f), new Vector2(1000f, 340f));
            Btn(ab, L("FULL ABOUT PAGE", "পুরো সম্পর্কে পেজ"),
                new Vector2(0.5f, 0.20f), new Vector2(560f, 82f),
                GlassLight, Cyan, 33, () => Show("About"), false);

            Btn(panel.transform, L("RESET", "রিসেট"), new Vector2(0.735f, 0.075f),
                new Vector2(340f, 84f), Glass, InkSoft, 35, () =>
                {
                    foreach (var k in new[] { "of_quality", "of_fps", "of_shadows",
                        "of_sound", "of_music", "of_vibration", "of_effects",
                        "of_blood", "of_shake", "of_muzzle", "of_person_detect",
                        "of_msaa", "of_resolution", "of_invert_y",
                        "of_reduce_flash", "of_comfort" })
                        PlayerPrefs.DeleteKey(k);
                    PlayerPrefs.DeleteKey("of_sensitivity");
                    PlayerPrefs.Save();
                    Application.targetFrameRate = 60;
                    RebuildKeep("Settings");
                    ShowToast(L("SETTINGS RESET", "সেটিংস রিসেট হয়েছে"));
                }, false);
            Btn(panel.transform, L("SAVE", "সেভ"), new Vector2(0.92f, 0.075f),
                new Vector2(340f, 84f), Orange, Ink, 35, () =>
                {
                    PlayerPrefs.Save();
                    Confirm();
                    ShowToast(L("SETTINGS SAVED ✓", "সেটিংস সেভ হয়েছে ✓"));
                }, true);
        }

        private void PageTitle(Transform parent, string text)
        {
            var lab = Label(parent, text, 42, Ink, new Vector2(0f, 0.92f),
                new Vector2(700f, 60f), TextAnchor.MiddleLeft);
            lab.rectTransform.anchoredPosition = new Vector2(48f, 0f);
        }
        private void RowLabel(Transform parent, string text, float y)
        {
            var lab = Label(parent, text, 36, Ink, new Vector2(0f, y),
                new Vector2(520f, 56f), TextAnchor.MiddleLeft);
            lab.rectTransform.anchoredPosition = new Vector2(48f, 0f);
        }
        private Button SegBtn(Transform parent, string text, float x, float y,
            bool on, Action click)
        {
            return Btn(parent, text, new Vector2(x, y), new Vector2(250f, 76f),
                on ? Orange : GlassLight, on ? Ink : InkSoft, 32, click, on);
        }
        private void ToggleRow(Transform parent, string label, float y,
            string pref, Action after = null)
        {
            RowLabel(parent, label, y);
            bool defOff = pref == "of_shadows" || pref == "of_invert_y" ||
                          pref == "of_reduce_flash" || pref == "of_comfort";
            bool on = PlayerPrefs.GetInt(pref, defOff ? 0 : 1) == 1;
            var track = Btn(parent, "", new Vector2(0.80f, y),
                new Vector2(170f, 70f), on ? Orange : GlassLight, Ink, 28,
                null, on);
            var knob = Img(track.transform, "Knob", _circle, Ink,
                new Vector2(0.5f, 0.5f), new Vector2(54f, 54f));
            knob.raycastTarget = false;
            knob.rectTransform.anchoredPosition =
                new Vector2(on ? 50f : -50f, 0f);
            var state = Label(track.transform, on ? "ON" : "OFF", 26, Ink,
                new Vector2(0.5f, 0.5f), new Vector2(170f, 70f));
            state.rectTransform.anchoredPosition =
                new Vector2(on ? -38f : 38f, 0f);
            track.onClick.AddListener(() =>
            {
                bool now = PlayerPrefs.GetInt(pref, defOff ? 0 : 1) != 1;
                PlayerPrefs.SetInt(pref, now ? 1 : 0);
                PlayerPrefs.Save();
                if (after != null) after();
                RebuildKeep("Settings");
            });
        }
        private void BuildSlider(Transform parent, Vector2 anchor, Vector2 size,
            float min, float max, float value, Action<float> onChange)
        {
            var go = new GameObject("Slider", typeof(RectTransform), typeof(Slider));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor; rt.sizeDelta = size;
            var bg = Img(go.transform, "Bg", _rounded,
                new Color(0.10f, 0.16f, 0.24f, 1f), new Vector2(0.5f, 0.5f), size);
            bg.type = Image.Type.Sliced;
            var fillArea = new GameObject("Fill Area", typeof(RectTransform));
            fillArea.transform.SetParent(go.transform, false);
            var fart = fillArea.GetComponent<RectTransform>();
            fart.anchorMin = Vector2.zero; fart.anchorMax = Vector2.one;
            fart.offsetMin = new Vector2(6f, 4f);
            fart.offsetMax = new Vector2(-6f, -4f);
            var fill = Img(fillArea.transform, "Fill", _rounded, Cyan,
                new Vector2(0f, 0.5f), size);
            fill.type = Image.Type.Sliced;
            var handleArea = new GameObject("Handle Slide Area",
                typeof(RectTransform));
            handleArea.transform.SetParent(go.transform, false);
            var hart = handleArea.GetComponent<RectTransform>();
            hart.anchorMin = Vector2.zero; hart.anchorMax = Vector2.one;
            hart.offsetMin = new Vector2(18f, 0f);
            hart.offsetMax = new Vector2(-18f, 0f);
            var handle = Img(handleArea.transform, "Handle", _circle, Ink,
                new Vector2(0.5f, 0.5f), new Vector2(56f, 56f));
            var outline = handle.gameObject.AddComponent<Outline>();
            outline.effectColor = Orange;
            outline.effectDistance = new Vector2(3f, -3f);
            var slider = go.GetComponent<Slider>();
            slider.fillRect = fill.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.minValue = min; slider.maxValue = max; slider.value = value;
            slider.onValueChanged.AddListener(v => onChange(v));
        }

        private InputField BuildTextInput(Transform parent, Vector2 anchor,
            Vector2 size, string placeholderText, int charLimit)
        {
            var go = new GameObject("TextInput", typeof(RectTransform),
                typeof(Image), typeof(InputField));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor; rt.sizeDelta = size;
            var img = go.GetComponent<Image>();
            var spr = Art("chip_dark");
            img.sprite = spr != null ? spr : _rounded;
            img.type = Image.Type.Sliced;
            img.color = spr != null ? Color.white : GlassLight;
            var text = Label(go.transform, "", 40, Ink, new Vector2(0.5f, 0.5f),
                new Vector2(size.x - 40f, size.y));
            var placeholder = Label(go.transform, placeholderText, 34, InkSoft,
                new Vector2(0.5f, 0.5f), new Vector2(size.x - 40f, size.y));
            var input = go.GetComponent<InputField>();
            input.textComponent = text; input.placeholder = placeholder;
            input.characterLimit = charLimit;
            input.contentType = InputField.ContentType.Standard;
            return input;
        }

        // ================= PROFILE (Gemini screen 11) =================
        private void BuildProfile(Transform parent)
        {
            var panel = Panel(parent, "Profile");
            Header(panel.transform, L("PROFILE", "প্রোফাইল"));

            var left = GlassCard(panel.transform, new Vector2(0.20f, 0.47f),
                new Vector2(560f, 700f));
            var emblem = ArtImg(left, "emblem_drone", new Vector2(0.5f, 0.76f),
                new Vector2(320f, 320f));
            if (emblem == null)
                DrawIcon(left, "drone", Cyan, new Vector2(0.5f, 0.76f), 220f);
            var nameInput = BuildTextInput(left, new Vector2(0.5f, 0.47f),
                new Vector2(460f, 76f), L("TYPE YOUR NAME", "নাম লিখুন"), 14);
            nameInput.text = StoreState.PlayerName;
            var lvLab = Label(left, "LEVEL " + Level, 34, Ink,
                new Vector2(0f, 0.345f), new Vector2(300f, 48f),
                TextAnchor.MiddleLeft);
            lvLab.rectTransform.anchoredPosition = new Vector2(48f, 0f);
            var xpBg = Img(left, "XpBg", _rounded,
                new Color(0.10f, 0.16f, 0.24f, 1f), new Vector2(0.5f, 0.28f),
                new Vector2(460f, 20f));
            xpBg.type = Image.Type.Sliced; xpBg.raycastTarget = false;
            int kills = PlayerPrefs.GetInt("of_total_kills", 0);
            float xpFrac = (kills % 25) / 25f;
            var xp = Img(xpBg.transform, "Xp", _rounded, OrangeHot,
                new Vector2(0f, 0.5f), new Vector2(460f * xpFrac, 20f));
            xp.type = Image.Type.Sliced; xp.raycastTarget = false;
            xp.rectTransform.pivot = new Vector2(0f, 0.5f);
            xp.rectTransform.anchoredPosition = Vector2.zero;
            Btn(left, L("CHANGE NAME", "নাম বদলাও"), new Vector2(0.5f, 0.13f),
                new Vector2(460f, 88f), Orange, Ink, 38, () =>
                {
                    StoreState.PlayerName = nameInput.text;
                    Confirm();
                    ShowToast(L("PLAYER NAME SAVED: ", "নাম সেভ হয়েছে: ") +
                              StoreState.PlayerName);
                    RebuildKeep("Profile");
                }, true);

            var mid = GlassCard(panel.transform, new Vector2(0.50f, 0.47f),
                new Vector2(560f, 700f));
            Label(mid, L("CAREER STATS", "ক্যারিয়ার পরিসংখ্যান"), 38, Ink,
                new Vector2(0.5f, 0.915f), new Vector2(520f, 56f));
            StatBox(mid, 0.27f, 0.68f, "trophy",
                PlayerPrefs.GetInt("of_best_score", 0).ToString(),
                L("BEST SCORE", "সেরা স্কোর"));
            StatBox(mid, 0.73f, 0.68f, "cross", kills.ToString(),
                L("TOTAL KILLS", "মোট kill"));
            StatBox(mid, 0.27f, 0.36f, "drone",
                PlayerPrefs.GetInt("of_best_wave", 0).ToString(),
                L("BEST WAVE", "সেরা ওয়েভ"));
            StatBox(mid, 0.73f, 0.36f, "rank", "LEVEL " + Level,
                L("PLAYER LEVEL", "খেলোয়াড় লেভেল"));
            Label(mid, L("PLAY SOLO TO RAISE YOUR STATS!",
                    "Solo খেলে পরিসংখ্যান বাড়াও!"),
                27, InkSoft, new Vector2(0.5f, 0.10f), new Vector2(520f, 44f));

            var right = GlassCard(panel.transform, new Vector2(0.80f, 0.47f),
                new Vector2(560f, 700f));
            Label(right, L("EQUIPPED", "ব্যবহার হচ্ছে"), 38, Ink,
                new Vector2(0.5f, 0.915f), new Vector2(520f, 56f));
            ArtImg(right, GunArtName(WeaponCatalog.Equipped.Category),
                new Vector2(0.5f, 0.72f), new Vector2(480f, 200f));
            Label(right, WeaponCatalog.Equipped.Name.ToUpper(), 38, OrangeHot,
                new Vector2(0.5f, 0.545f), new Vector2(520f, 56f));
            ArtImg(right, "hero_drone", new Vector2(0.5f, 0.40f),
                new Vector2(380f, 210f));
            Label(right, L("ENEMY DRONE — CHOOSE", "শত্রু ড্রোন — বেছে নাও"), 30, Cyan,
                new Vector2(0.5f, 0.255f), new Vector2(520f, 46f));
            string[] droneNames = { L("STRIKE", "স্ট্রাইক"), L("ARMORED", "আর্মর্ড"), L("AUTO", "অটো") };
            int droneSel = PlayerPrefs.GetInt("of_drone", 1); // v21 default Armored
            for (int i = 0; i < 3; i++)
            {
                int di = i;
                Btn(right, droneNames[i], new Vector2(0.20f + i * 0.30f, 0.175f),
                    new Vector2(158f, 66f), droneSel == di ? Orange : GlassLight,
                    droneSel == di ? Ink : InkSoft, 27, () =>
                    {
                        PlayerPrefs.SetInt("of_drone", di); PlayerPrefs.Save();
                        Confirm();
                        ShowToast(L("DRONE: ", "ড্রোন: ") + droneNames[di]);
                        RebuildKeep("Profile");
                    }, droneSel == di);
            }
            Btn(right, L("CHANGE GUN", "গান বদলাও"), new Vector2(0.5f, 0.065f),
                new Vector2(400f, 68f), GlassLight, Cyan, 31,
                () => Show("Gunsmith"), false);
        }

        private void StatBox(Transform parent, float x, float y, string icon,
            string value, string label)
        {
            var box = Img(parent, "StatBox", Art("chip_dark") ?? _rounded,
                Art("chip_dark") != null ? Color.white : GlassLight,
                new Vector2(x, y), new Vector2(240f, 210f));
            box.type = Image.Type.Sliced; box.raycastTarget = false;
            DrawIcon(box.transform, icon, Cyan, new Vector2(0.5f, 0.76f), 62f);
            Label(box.transform, value, 52, Ink, new Vector2(0.5f, 0.44f),
                new Vector2(240f, 70f));
            Label(box.transform, label, 24, InkSoft, new Vector2(0.5f, 0.16f),
                new Vector2(240f, 40f));
        }

        // ================= STANDINGS / VICTORY =================
        private void BuildStandings(Transform parent)
        {
            var panel = Panel(parent, "Standings");
            Header(panel.transform, L("STANDINGS", "র‍্যাংক"));
            int best = PlayerPrefs.GetInt("of_best_score", 0);
            int kills = PlayerPrefs.GetInt("of_total_kills", 0);
            int bestWave = PlayerPrefs.GetInt("of_best_wave", 0);
            Glow(panel.transform, new Vector2(0.42f, 0.50f), 900f,
                new Color(1f, 0.72f, 0.1f, 0.25f));
            ArtImg(panel.transform, "podium", new Vector2(0.42f, 0.48f),
                new Vector2(1050f, 620f));
            var stats = GlassCard(panel.transform, new Vector2(0.84f, 0.50f),
                new Vector2(480f, 600f));
            Label(stats, L("YOUR BEST", "তোমার সেরা"), 40, Orange,
                new Vector2(0.5f, 0.90f), new Vector2(440f, 58f));
            StatRow(stats, L("BEST SCORE", "সেরা স্কোর"),
                Mathf.Clamp01(best / 5000f), best.ToString(), 0.74f);
            StatRow(stats, L("TOTAL KILLS", "মোট kill"),
                Mathf.Clamp01(kills / 500f), kills.ToString(), 0.55f);
            StatRow(stats, L("BEST WAVE", "সেরা ওয়েভ"),
                Mathf.Clamp01(bestWave / 20f), bestWave.ToString(), 0.36f);
            Label(stats, StoreState.PlayerName.ToUpper() + "  •  LEVEL " + Level,
                30, Cyan, new Vector2(0.5f, 0.17f), new Vector2(440f, 48f));
            Btn(panel.transform, L("▶ PLAY SOLO", "▶ Solo খেলো"),
                new Vector2(0.42f, 0.095f), new Vector2(560f, 96f),
                Orange, Ink, 44, () => OnPlayMode?.Invoke("solo"), true);
        }

        // ================= HOW TO PLAY (Gemini screen 16) =================
        private void BuildHowto(Transform parent)
        {
            var panel = Panel(parent, "Howto");
            Header(panel.transform, L("HOW TO PLAY", "কীভাবে খেলবে"));
            string[] icons = { "lobby", "cross", "drone", "gun" };
            string[] titles = Bn
                ? new[] { "ফোন ঘুরিয়ে\nনিশানা করো", "FIRE চাপলে\nগুলি চলবে",
                          "AIM চাপলে\nজুম হবে", "গুলি শেষ হলে\nRELOAD চাপো" }
                : new[] { "MOVE PHONE\nTO AIM", "TAP FIRE\nTO SHOOT",
                          "HOLD AIM\nTO ZOOM", "TAP RELOAD\nWHEN EMPTY" };
            for (int i = 0; i < 4; i++)
            {
                var card = GlassCard(panel.transform,
                    new Vector2(0.155f + i * 0.23f, 0.58f),
                    new Vector2(400f, 420f));
                DrawIcon(card, icons[i], i == 1 ? OrangeHot : Cyan,
                    new Vector2(0.5f, 0.68f), 150f);
                Label(card, titles[i], 38, Ink, new Vector2(0.5f, 0.28f),
                    new Vector2(380f, 120f));
            }
            var banner = Img(panel.transform, "Banner",
                Art("chip_dark") ?? _rounded,
                Art("chip_dark") != null ? Color.white : Glass,
                new Vector2(0.5f, 0.285f), new Vector2(1500f, 130f));
            banner.type = Image.Type.Sliced; banner.raycastTarget = false;
            ArtImg(banner.transform, "hero_drone", new Vector2(0.10f, 0.5f),
                new Vector2(300f, 170f));
            Label(banner.transform,
                L("SHOOT DOWN THE DRONES — THEY ARE THE ENEMY",
                  "ড্রোনগুলোকে গুলি করে নামাও — ওরাই শত্রু"),
                42, Ink, new Vector2(0.56f, 0.5f), new Vector2(1150f, 110f));
            Btn(panel.transform, L("START", "শুরু করো"), new Vector2(0.5f, 0.115f),
                new Vector2(560f, 100f), Orange, Ink, 48,
                () => OnPlayMode?.Invoke("solo"), true);
        }

        // ================= ABOUT (Gemini screen 17) =================
        private void BuildAbout(Transform parent)
        {
            var panel = Panel(parent, "About");
            Header(panel.transform, L("ABOUT", "সম্পর্কে"));

            var left = GlassCard(panel.transform, new Vector2(0.20f, 0.47f),
                new Vector2(560f, 700f));
            Label(left, "OPEN <color=#FF7A00>FIGHT</color>", 58, Ink,
                new Vector2(0.5f, 0.86f), new Vector2(520f, 80f));
            Label(left, L("A R   B A T T L E   A R E N A", "এআর ব্যাটল এরিনা"),
                26, Cyan, new Vector2(0.5f, 0.775f), new Vector2(520f, 42f));
            Label(left, L("VERSION ", "সংস্করণ ") + Application.version,
                28, InkSoft, new Vector2(0.5f, 0.715f), new Vector2(520f, 44f));
            ArtImg(left, "hero_rifle", new Vector2(0.5f, 0.46f),
                new Vector2(520f, 260f));
            ArtImg(left, "hero_drone", new Vector2(0.72f, 0.20f),
                new Vector2(280f, 180f));

            var mid = GlassCard(panel.transform, new Vector2(0.50f, 0.47f),
                new Vector2(560f, 700f));
            // v22: real owner photo (Resources/UI/gemini/owner_photo)
            var ring = Img(mid, "AvatarRing", _circle, Orange,
                new Vector2(0.5f, 0.72f), new Vector2(238f, 238f));
            ring.raycastTarget = false;
            var photo = ArtImg(mid, "owner_photo", new Vector2(0.5f, 0.72f),
                new Vector2(222f, 222f));
            if (photo == null)
            {
                var av = Img(mid, "Avatar", _circle, Orange,
                    new Vector2(0.5f, 0.72f), new Vector2(220f, 220f));
                av.raycastTarget = false;
                Label(mid, "Z", 110, Ink, new Vector2(0.5f, 0.72f),
                    new Vector2(220f, 220f));
            }
            Label(mid, "ZOBAYER", 56, Ink, new Vector2(0.5f, 0.50f),
                new Vector2(520f, 76f));
            Label(mid, L("FOUNDER & DEVELOPER", "প্রতিষ্ঠাতা ও ডেভেলপার"),
                30, OrangeHot, new Vector2(0.5f, 0.425f), new Vector2(520f, 48f));
            Label(mid, "Sherwood International\nPrivate School and College\n" +
                       "HSC  •  Science\nSherpur, Bogura",
                30, InkSoft, new Vector2(0.5f, 0.24f), new Vector2(520f, 190f));

            var right = GlassCard(panel.transform, new Vector2(0.80f, 0.47f),
                new Vector2(560f, 700f));
            Label(right, L("CONTACT & CREDITS", "যোগাযোগ ও ক্রেডিট"), 36, Ink,
                new Vector2(0.5f, 0.90f), new Vector2(520f, 56f));
            Label(right,
                "WhatsApp\n01611649753\n\n" +
                L("Based on OpenLightWars AR\nby HrshD1eux (MIT License)",
                  "OpenLightWars AR ভিত্তিতে\nHrshD1eux (MIT License)") +
                "\n\nGlove model created with Meshy\n– CC BY 4.0 License\n\n" +
                L("Drone-only enemies.\nPrivate, consenting play only.",
                  "শত্রু শুধু ড্রোন।\nশুধু নিজের জায়গায়, সম্মত খেলোয়াড়।"),
                29, InkSoft, new Vector2(0.5f, 0.52f), new Vector2(520f, 560f));
        }

        // ================= SAFETY (Gemini screen 2) =================
        private void BuildSafety(Transform parent)
        {
            var panel = Panel(parent, "Safety");
            Label(panel.transform, "OPEN <color=#FF7A00>FIGHT</color>", 64, Ink,
                new Vector2(0.5f, 0.925f), new Vector2(1000f, 90f));
            Label(panel.transform, L("A R   B A T T L E   A R E N A", "এআর ব্যাটল এরিনা"),
                27, Cyan, new Vector2(0.5f, 0.862f), new Vector2(900f, 42f));
            var card = GlassCard(panel.transform, new Vector2(0.5f, 0.52f),
                new Vector2(1050f, 560f));
            Label(card, L("PLAY SAFE", "নিরাপদে খেলো"), 64, OrangeHot,
                new Vector2(0.5f, 0.865f), new Vector2(900f, 90f));
            string[] rows = Bn
                ? new[] { "শুধু সম্মত খেলোয়াড়দের সাথে খেলো",
                          "নিজের পরিষ্কার, খালি জায়গা ব্যবহার করো",
                          "ক্যামেরা শুধু ঘরে ড্রোন দেখায় — রেকর্ড হয় না" }
                : new[] { "Play only with consenting players",
                          "Use a private, clear space",
                          "Camera only shows AR drones — nothing is recorded" };
            string[] icons = { "team", "lobby", "cross" };
            for (int i = 0; i < 3; i++)
            {
                var row = Img(card, "SafetyRow", Art("chip_dark") ?? _rounded,
                    Art("chip_dark") != null ? Color.white : GlassLight,
                    new Vector2(0.5f, 0.68f - i * 0.20f),
                    new Vector2(920f, 96f));
                row.type = Image.Type.Sliced; row.raycastTarget = false;
                DrawIcon(row.transform, icons[i], Cyan, new Vector2(0f, 0.5f), 56f)
                    .GetComponent<RectTransform>().anchoredPosition =
                        new Vector2(62f, 0f);
                var lab = Label(row.transform, rows[i], 34, Ink,
                    new Vector2(0f, 0.5f), new Vector2(790f, 80f),
                    TextAnchor.MiddleLeft);
                lab.rectTransform.anchoredPosition = new Vector2(118f, 0f);
            }
            Btn(panel.transform, L("CONTINUE", "চালিয়ে যাও"),
                new Vector2(0.5f, 0.165f), new Vector2(620f, 104f),
                Orange, Ink, 48, () =>
                {
                    PlayerPrefs.SetInt("of_safety_ok", 1);
                    PlayerPrefs.Save();
                    Confirm();
                    Show("Home");
                }, true);
            Btn(panel.transform, L("NOT NOW", "এখন নয়"),
                new Vector2(0.5f, 0.065f), new Vector2(420f, 72f),
                Glass, Cyan, 32, () => Show("Home"), false);
        }

        // ================= LOADING (Gemini screen 1) =================
        /// <summary>Static loading screen (also used by screenshot harness).</summary>
        public GameObject BuildLoadingOverlay(Transform parent, float frac)
        {
            var overlay = new GameObject("Loading", typeof(RectTransform),
                typeof(RawImage));
            overlay.transform.SetParent(parent, false);
            overlay.transform.SetAsLastSibling();
            var rt = overlay.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            var raw = overlay.GetComponent<RawImage>();
            var hangar = Resources.Load<Texture2D>("UI/gemini/hangar_bg");
            raw.texture = hangar != null ? hangar : MakeGradient();
            raw.raycastTarget = true;
            var veil = Img(overlay.transform, "Veil", null,
                new Color(0.01f, 0.03f, 0.07f, 0.30f),
                new Vector2(0.5f, 0.5f), new Vector2(4000f, 2400f));
            veil.raycastTarget = false;
            CornerFrames(overlay.transform);
            Label(overlay.transform, "OPEN <color=#FF7A00>FIGHT</color>", 118, Ink,
                new Vector2(0.5f, 0.855f), new Vector2(1500f, 150f));
            Label(overlay.transform,
                L("A R   B A T T L E   A R E N A", "এআর ব্যাটল এরিনা"),
                36, Cyan, new Vector2(0.5f, 0.765f), new Vector2(1200f, 52f));
            Glow(overlay.transform, new Vector2(0.5f, 0.52f), 900f,
                new Color(0f, 0.65f, 0.95f, 0.32f));
            ArtImg(overlay.transform, "hero_rifle", new Vector2(0.47f, 0.52f),
                new Vector2(1250f, 500f));
            ArtImg(overlay.transform, "hero_drone", new Vector2(0.82f, 0.60f),
                new Vector2(440f, 280f));
            var barCard = GlassCard(overlay.transform, new Vector2(0.5f, 0.185f),
                new Vector2(1150f, 190f));
            Label(barCard, L("LOADING…", "লোড হচ্ছে…"), 40, Ink,
                new Vector2(0.5f, 0.72f), new Vector2(800f, 58f));
            var barBg = Img(barCard, "LoadBg", _rounded,
                new Color(0.10f, 0.16f, 0.24f, 1f), new Vector2(0.5f, 0.42f),
                new Vector2(980f, 34f));
            barBg.type = Image.Type.Sliced; barBg.raycastTarget = false;
            var fill = Img(barBg.transform, "LoadFill", _rounded, OrangeHot,
                new Vector2(0f, 0.5f), new Vector2(980f * frac, 34f));
            fill.type = Image.Type.Sliced; fill.raycastTarget = false;
            fill.rectTransform.pivot = new Vector2(0f, 0.5f);
            fill.rectTransform.anchoredPosition = Vector2.zero;
            fill.name = "LoadFill";
            Label(barCard,
                L("TIP: Keep your play area clear and well lit.",
                  "টিপস: খেলার জায়গা পরিষ্কার ও আলোকিত রাখো।"),
                27, Cyan, new Vector2(0.5f, 0.14f), new Vector2(1000f, 44f));
            _loadingOverlay = overlay;
            return overlay;
        }

        private IEnumerator Loading(Transform parent)
        {
            var overlay = BuildLoadingOverlay(parent, 0f);
            var fill = overlay.transform.Find("LoadFill");
            // fill is nested in bar card; find deep
            Image fillImg = null;
            foreach (var img in overlay.GetComponentsInChildren<Image>(true))
                if (img.name == "LoadFill") fillImg = img;
            float t = 0f;
            while (t < 1.7f)
            {
                t += Time.deltaTime;
                float f = Mathf.Clamp01(t / 1.7f);
                f = f * f * (3f - 2f * f);
                if (fillImg != null)
                    fillImg.rectTransform.sizeDelta = new Vector2(980f * f, 34f);
                yield return null;
            }
            Destroy(overlay);
            _loadingOverlay = null;
            if (PlayerPrefs.GetInt("of_safety_ok", 0) != 1) Show("Safety");
        }

        // ================= RESULT (Gemini screen 15) =================
        private void BuildResult(Transform parent)
        {
            _result = new GameObject("Result", typeof(RectTransform),
                typeof(Image));
            _result.transform.SetParent(parent, false);
            var rt = _result.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            _result.GetComponent<Image>().color =
                new Color(0.01f, 0.02f, 0.05f, 0.94f);
            _resultTitle = Label(_result.transform, "VICTORY", 110, Gold,
                new Vector2(0.42f, 0.87f), new Vector2(1100f, 140f));
            Glow(_result.transform, new Vector2(0.42f, 0.50f), 900f,
                new Color(1f, 0.72f, 0.1f, 0.28f));
            ArtImg(_result.transform, "podium", new Vector2(0.42f, 0.47f),
                new Vector2(1050f, 620f));
            var stats = GlassCard(_result.transform, new Vector2(0.84f, 0.52f),
                new Vector2(480f, 560f));
            Label(stats, L("MATCH STATS", "ম্যাচ পরিসংখ্যান"), 40, Ink,
                new Vector2(0.5f, 0.90f), new Vector2(440f, 58f));
            _resultScore = Label(stats, "0", 84, OrangeHot,
                new Vector2(0.5f, 0.72f), new Vector2(440f, 110f));
            Label(stats, L("SCORE", "স্কোর"), 27, InkSoft,
                new Vector2(0.5f, 0.60f), new Vector2(440f, 42f));
            _resultStats = Label(stats, "", 34, InkSoft,
                new Vector2(0.5f, 0.42f), new Vector2(450f, 170f));
            Btn(_result.transform, L("▶ PLAY AGAIN", "▶ আবার খেলো"),
                new Vector2(0.42f, 0.105f), new Vector2(560f, 100f),
                Orange, Ink, 46, () =>
                {
                    _result.SetActive(false);
                    OnPlayAgain?.Invoke();
                }, true);
            Btn(_result.transform, L("MENU", "মেনু"),
                new Vector2(0.84f, 0.105f), new Vector2(480f, 100f),
                Glass, Ink, 44, () =>
                {
                    _result.SetActive(false);
                    Show("Home");
                    OnResultMenu?.Invoke();
                }, false);
            _result.SetActive(false);
        }

        public void ShowResult(bool victory, int score, int wave, int kills,
            int best, int coinsEarned)
        {
            if (_result == null) return;
            _resultTitle.text = victory ? L("VICTORY", "জয়!") : L("GAME OVER", "খেলা শেষ");
            _resultTitle.color = victory ? Gold : Red;
            _resultScore.text = score.ToString();
            _resultStats.text =
                L("WAVE ", "ওয়েভ ") + wave + "\n" +
                L("KILLS ", "মারা ") + kills + "\n" +
                L("BEST ", "সেরা ") + best +
                (coinsEarned > 0
                    ? "\n+" + coinsEarned + L(" COINS", " কয়েন") : "");
            _result.SetActive(true);
            _result.transform.SetAsLastSibling();
            if (victory) PlayUi("Audio/premium_victory_sting", "Audio/ui_click", 0.9f);
        }

        private void BuildToast(Transform parent)
        {
            _toast = new GameObject("Toast", typeof(RectTransform), typeof(Image));
            _toast.transform.SetParent(parent, false);
            var rt = _toast.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.16f);
            rt.sizeDelta = new Vector2(1250f, 84f);
            var img = _toast.GetComponent<Image>();
            var spr = Art("chip_dark");
            img.sprite = spr != null ? spr : _rounded;
            img.type = Image.Type.Sliced;
            img.color = spr != null ? Color.white
                : new Color(0.04f, 0.07f, 0.12f, 0.96f);
            img.raycastTarget = false;
            _toastText = Label(_toast.transform, "", 33, Ink,
                new Vector2(0.5f, 0.5f), new Vector2(1200f, 84f));
            _toast.SetActive(false);
        }

        // ================= primitives =================
        private Transform GlassCard(Transform parent, Vector2 anchor, Vector2 size)
        {
            var spr = Art("panel_glass");
            var img = Img(parent, "GlassCard", spr != null ? spr : _rounded,
                spr != null ? Color.white : Glass, anchor, size);
            img.type = Image.Type.Sliced;
            img.raycastTarget = false;
            return img.transform;
        }

        private Button Btn(Transform parent, string text, Vector2 anchor,
            Vector2 size, Color bg, Color fg, int fontSize, Action onClick,
            bool primary)
        {
            var go = new GameObject("Button", typeof(RectTransform),
                typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor;
            rt.sizeDelta = size;
            var img = go.GetComponent<Image>();
            var spr = primary ? Art("btn_orange") : Art("btn_glass");
            if (spr != null)
            {
                img.sprite = spr;
                img.color = primary ? Color.white
                    : Color.Lerp(Color.white, bg, 0.35f);
            }
            else
            {
                img.sprite = _rounded;
                img.color = bg;
            }
            img.type = Image.Type.Sliced;
            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1f, 1f, 1f, 0.92f);
            colors.pressedColor = new Color(0.68f, 0.72f, 0.80f, 1f);
            colors.selectedColor = Color.white;
            colors.fadeDuration = 0.06f;
            btn.colors = colors;
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            if (!string.IsNullOrEmpty(text))
                Label(go.transform, text, fontSize, fg, new Vector2(0.5f, 0.5f),
                    size);
            return btn;
        }

        private Image Img(Transform parent, string name, Sprite sprite,
            Color color, Vector2 anchor, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor;
            rt.sizeDelta = size;
            var img = go.GetComponent<Image>();
            if (sprite != null) img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        private Image Glow(Transform parent, Vector2 anchor, float diameter,
            Color color)
        {
            var img = Img(parent, "Glow", _glow, color, anchor,
                new Vector2(diameter, diameter));
            img.raycastTarget = false;
            return img;
        }

        private Text Label(Transform parent, string text, int size, Color color,
            Vector2 anchor, Vector2 sizeDelta,
            TextAnchor align = TextAnchor.MiddleCenter)
        {
            var go = new GameObject("Label", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor;
            rt.sizeDelta = sizeDelta;
            if (align == TextAnchor.MiddleLeft || align == TextAnchor.UpperLeft ||
                align == TextAnchor.LowerLeft)
                rt.pivot = new Vector2(0f, 0.5f);
            else if (align == TextAnchor.MiddleRight ||
                     align == TextAnchor.UpperRight ||
                     align == TextAnchor.LowerRight)
                rt.pivot = new Vector2(1f, 0.5f);
            var t = go.GetComponent<Text>();
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.fontStyle = FontStyle.Bold;
            t.alignment = align;
            t.font = UiFont.Get();
            t.raycastTarget = false;
            t.supportRichText = true;
            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
            shadow.effectDistance = new Vector2(2f, -2f);
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = Mathf.Max(15, size - 16);
            t.resizeTextMaxSize = size;
            return t;
        }

        private Image Rect(Transform parent, Color color, Vector2 pos,
            Vector2 size, float rotZ)
        {
            var img = Img(parent, "Rect", _rounded, color,
                new Vector2(0.5f, 0.5f), size);
            img.type = Image.Type.Sliced;
            img.raycastTarget = false;
            img.rectTransform.anchoredPosition = pos;
            img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, rotZ);
            return img;
        }

        // ---- art loading (Gemini art elements) ----
        private Sprite Art(string name)
        {
            if (_art.TryGetValue(name, out var cached)) return cached;
            var tex = Resources.Load<Texture2D>("UI/gemini/" + name);
            Sprite spr = null;
            if (tex != null)
            {
                Vector4 border = Vector4.zero;
                if (name == "panel_glass") border = new Vector4(64, 64, 64, 64);
                else if (name == "btn_orange" || name == "btn_glass")
                    border = new Vector4(48, 48, 48, 48);
                else if (name == "chip_dark") border = new Vector4(36, 36, 36, 36);
                spr = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height),
                    new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect,
                    border);
            }
            _art[name] = spr;
            return spr;
        }

        private Image ArtImg(Transform parent, string name, Vector2 anchor,
            Vector2 size)
        {
            var spr = Art(name);
            if (spr == null) return null;
            var img = Img(parent, "Art_" + name, spr, Color.white, anchor, size);
            img.preserveAspect = true;
            img.raycastTarget = false;
            return img;
        }

        // ---- procedural icons (shapes, no emoji) ----
        private GameObject DrawIcon(Transform parent, string kind, Color color,
            Vector2 anchor, float s)
        {
            var root = new GameObject("Icon_" + kind, typeof(RectTransform));
            root.transform.SetParent(parent, false);
            var rt = root.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor;
            rt.sizeDelta = new Vector2(s, s);
            Transform p = root.transform;
            float u = s / 100f;
            switch (kind)
            {
                case "home":
                    Rect(p, color, new Vector2(0f, 16f * u), new Vector2(64f * u, 16f * u), 45f);
                    Rect(p, color, new Vector2(0f, 16f * u), new Vector2(64f * u, 16f * u), -45f);
                    Rect(p, color, new Vector2(0f, -18f * u), new Vector2(56f * u, 48f * u), 0f);
                    break;
                case "gun":
                    Rect(p, color, new Vector2(-6f * u, 8f * u), new Vector2(78f * u, 20f * u), 0f);
                    Rect(p, color, new Vector2(38f * u, 12f * u), new Vector2(30f * u, 11f * u), 0f);
                    Rect(p, color, new Vector2(-40f * u, -2f * u), new Vector2(20f * u, 34f * u), 20f);
                    Rect(p, color, new Vector2(-8f * u, -22f * u), new Vector2(16f * u, 36f * u), 10f);
                    Rect(p, color, new Vector2(16f * u, -18f * u), new Vector2(14f * u, 30f * u), -8f);
                    break;
                case "lobby":
                    Circle(p, color, new Vector2(0f, 18f * u), 44f * u);
                    Rect(p, color, new Vector2(0f, -28f * u), new Vector2(68f * u, 40f * u), 0f);
                    break;
                case "rank":
                    Rect(p, color, new Vector2(-32f * u, -18f * u), new Vector2(22f * u, 52f * u), 0f);
                    Rect(p, color, new Vector2(0f, -2f * u), new Vector2(22f * u, 84f * u), 0f);
                    Rect(p, color, new Vector2(32f * u, -28f * u), new Vector2(22f * u, 32f * u), 0f);
                    break;
                case "store":
                    Rect(p, color, new Vector2(0f, -14f * u), new Vector2(66f * u, 62f * u), 0f);
                    Rect(p, color, new Vector2(-16f * u, 26f * u), new Vector2(12f * u, 30f * u), 0f);
                    Rect(p, color, new Vector2(16f * u, 26f * u), new Vector2(12f * u, 30f * u), 0f);
                    Rect(p, color, new Vector2(0f, 40f * u), new Vector2(44f * u, 12f * u), 0f);
                    break;
                case "gear":
                    for (int i = 0; i < 4; i++)
                        Rect(p, color, Vector2.zero, new Vector2(88f * u, 20f * u), i * 45f);
                    Circle(p, color, Vector2.zero, 62f * u);
                    Circle(p, new Color(0.04f, 0.08f, 0.14f, 1f), Vector2.zero, 28f * u);
                    break;
                case "drone":
                    Rect(p, color, Vector2.zero, new Vector2(52f * u, 34f * u), 0f);
                    Circle(p, Orange, Vector2.zero, 22f * u);
                    foreach (var d in new[] { new Vector2(-42f, 26f),
                        new Vector2(42f, 26f), new Vector2(-42f, -26f),
                        new Vector2(42f, -26f) })
                    {
                        Rect(p, color, d * 0.55f * u, new Vector2(52f * u, 9f * u),
                            Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
                        var rotor = Img(p, "Rotor", _circle,
                            new Color(color.r, color.g, color.b, 0.45f),
                            new Vector2(0.5f, 0.5f), new Vector2(40f * u, 14f * u));
                        rotor.rectTransform.anchoredPosition = d * u;
                        rotor.raycastTarget = false;
                        Circle(p, color, d * u, 13f * u);
                    }
                    break;
                case "cross":
                    Circle(p, new Color(color.r, color.g, color.b, 0.25f),
                        Vector2.zero, 84f * u);
                    Rect(p, color, new Vector2(0f, 34f * u), new Vector2(9f * u, 30f * u), 0f);
                    Rect(p, color, new Vector2(0f, -34f * u), new Vector2(9f * u, 30f * u), 0f);
                    Rect(p, color, new Vector2(-34f * u, 0f), new Vector2(30f * u, 9f * u), 0f);
                    Rect(p, color, new Vector2(34f * u, 0f), new Vector2(30f * u, 9f * u), 0f);
                    Circle(p, Orange, Vector2.zero, 16f * u);
                    break;
                case "team":
                    Circle(p, color, new Vector2(0f, 22f * u), 40f * u);
                    Rect(p, color, new Vector2(0f, -24f * u), new Vector2(56f * u, 44f * u), 0f);
                    Circle(p, new Color(color.r, color.g, color.b, 0.55f),
                        new Vector2(-38f * u, 12f * u), 30f * u);
                    Circle(p, new Color(color.r, color.g, color.b, 0.55f),
                        new Vector2(38f * u, 12f * u), 30f * u);
                    Rect(p, new Color(color.r, color.g, color.b, 0.55f),
                        new Vector2(-38f * u, -26f * u), new Vector2(40f * u, 36f * u), 0f);
                    Rect(p, new Color(color.r, color.g, color.b, 0.55f),
                        new Vector2(38f * u, -26f * u), new Vector2(40f * u, 36f * u), 0f);
                    break;
                case "trophy":
                    Rect(p, color, new Vector2(0f, 18f * u), new Vector2(58f * u, 52f * u), 0f);
                    Circle(p, color, new Vector2(-38f * u, 26f * u), 30f * u);
                    Circle(p, color, new Vector2(38f * u, 26f * u), 30f * u);
                    Rect(p, color, new Vector2(0f, -18f * u), new Vector2(18f * u, 30f * u), 0f);
                    Rect(p, Orange, new Vector2(0f, -40f * u), new Vector2(56f * u, 16f * u), 0f);
                    break;
            }
            return root;
        }

        private void Circle(Transform parent, Color color, Vector2 pos,
            float diameter)
        {
            var img = Img(parent, "Circle", _circle, color,
                new Vector2(0.5f, 0.5f), new Vector2(diameter, diameter));
            img.rectTransform.anchoredPosition = pos;
            img.raycastTarget = false;
        }

        // ---- procedural fallback sprites ----
        private Texture2D MakeGradient()
        {
            var tex = new Texture2D(4, 512, TextureFormat.RGBA32, false);
            var top = new Color(0.05f, 0.10f, 0.18f);
            var mid = new Color(0.03f, 0.06f, 0.11f);
            var bot = new Color(0.01f, 0.02f, 0.04f);
            for (int y = 0; y < 512; y++)
            {
                float f = y / 511f;
                Color c = f < 0.5f ? Color.Lerp(bot, mid, f * 2f)
                                   : Color.Lerp(mid, top, (f - 0.5f) * 2f);
                for (int x = 0; x < 4; x++) tex.SetPixel(x, y, c);
            }
            tex.Apply();
            return tex;
        }

        private void MakeSprites()
        {
            if (_rounded != null) return;
            _circle = MakeRadial(128, 24f);
            _glow = MakeRadial(128, 2.2f);
            const int size = 64; const float radius = 18f;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(radius - x, x - (size - 1 - radius), 0f);
                float dy = Mathf.Max(radius - y, y - (size - 1 - radius), 0f);
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(radius - d + 0.5f);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
            tex.SetPixels32(px);
            tex.Apply();
            _rounded = Sprite.Create(tex, new Rect(0, 0, size, size),
                new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect,
                new Vector4(radius, radius, radius, radius));
        }

        private static Sprite MakeRadial(int size, float sharpness)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var px = new Color32[size * size];
            float c = size / 2f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c;
                float a = Mathf.Clamp01((1f - d) * sharpness);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size),
                new Vector2(0.5f, 0.5f));
        }
    }
}
