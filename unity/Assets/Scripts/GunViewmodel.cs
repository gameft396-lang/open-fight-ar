using System.Collections;
using OpenFight.Menu;
using UnityEngine;

namespace OpenFight
{
    /// <summary>
    /// v14: realistic modern firearm viewmodel (matte black/gunmetal/tan,
    /// red-dot sight, real brass bullet + casing, orange muzzle flash,
    /// real gunshot sound — NO laser, NO neon). Shape changes by equipped
    /// weapon category: pistol / SMG / rifle / shotgun / sniper / heavy.
    /// Blender v14 models are the design reference (models-staging-v14);
    /// this code build guarantees the gun is visible on the phone
    /// (FBX was invisible in v7). Own original design.
    /// </summary>
    public class GunViewmodel : MonoBehaviour
    {
        private Camera _cam;
        private Camera _viewCam;
        private const int GunLayer = 8;
        private HudPlaceholder _hud;
        private Transform _gunRoot;      // sway/bob/recoil applied here
        private Transform _gun;          // model parts
        private Transform _muzzle;
        private Transform _magazine;
        private Light _flashLight;
        private GameObject _flashStar;
        private ParticleSystem _sparks;
        private AudioSource _audio;
        private AudioClip _shotClip, _reloadClip, _emptyClip;

        private Vector3 _hipPos = new Vector3(0.26f, -0.23f, 0.58f);
        private Vector3 _aimPos = new Vector3(0f, -0.155f, 0.55f);
        private Quaternion _hipRot = Quaternion.Euler(2f, -4f, 0f);
        private Quaternion _aimRot = Quaternion.identity;
        private float _aimBlend;
        private float _recoil;           // 0..1 kick amount
        private Vector2 _sway;
        private float _bobTime;
        private float _flashTimer;
        private bool _reloading;
        private AudioClip _gunClip, _hitClip;
        private string _builtSignature;
        private class Projectile
        {
            public Transform body;
            public Vector3 target;
            public bool droneHit; // machine -> sparks, never blood
            public bool personHit; // person -> blood
            public float life;
        }
        private readonly System.Collections.Generic.List<Projectile> _projectiles =
            new System.Collections.Generic.List<Projectile>();
        // v22 pooling: reuse bullet/casing objects + shared materials
        // (no per-shot Instantiate/material alloc -> smoother Mali-G57)
        private readonly System.Collections.Generic.Stack<GameObject> _bulletPool =
            new System.Collections.Generic.Stack<GameObject>();
        private readonly System.Collections.Generic.Stack<GameObject> _casingPool =
            new System.Collections.Generic.Stack<GameObject>();
        private Material _bulletMat, _trailMat, _casingMat;

        private static readonly Color Emerald = new Color(0.05f, 0.95f, 0.55f);
        private static readonly Color Cyan = new Color(0.1f, 0.85f, 1f);

        private void Start()
        {
            CrashSafety();
            try { StartInternal(); }
            catch (System.Exception e) { Debug.LogError("[OpenFight] Gun init failed, game continues without viewmodel: " + e); }
        }

        /// <summary>Crash safety: low quality preset, no shadows/MSAA, memory guard.</summary>
        private void CrashSafety()
        {
            try
            {
                QualitySettings.SetQualityLevel(Mathf.Clamp(PlayerPrefs.GetInt("of_quality",1),0,2), true);
                QualitySettings.shadows = PlayerPrefs.GetInt("of_shadows",0)==1 ? ShadowQuality.All : ShadowQuality.Disable;
                QualitySettings.antiAliasing = PlayerPrefs.GetInt("of_msaa",1)==1 ? 4 : 0;
                AudioListener.volume = PlayerPrefs.GetFloat("of_volume",1f);
                int resMode = PlayerPrefs.GetInt("of_resolution",1);
                if (resMode==0) Screen.SetResolution(1280,720,false);
                else if (resMode==1) Screen.SetResolution(1920,1080,false);
                QualitySettings.vSyncCount = 0;
                QualitySettings.pixelLightCount = 2;
                Application.targetFrameRate = PlayerPrefs.GetInt("of_fps", 60);
                Application.lowMemory += OnLowMemory;
            }
            catch (System.Exception e) { Debug.LogWarning("[OpenFight] CrashSafety: " + e.Message); }
        }

        private void OnLowMemory()
        {
            Debug.LogWarning("[OpenFight] Low memory — freeing unused assets");
            Resources.UnloadUnusedAssets();
            System.GC.Collect();
        }

        private void StartInternal()
        {
            _cam = Camera.main;
            if (_cam == null) _cam = FindAnyObjectByType<Camera>();
            _hud = FindAnyObjectByType<HudPlaceholder>();

            if (_cam != null)
            {
                _cam.fieldOfView = 62f;
                _cam.nearClipPlane = 0.03f;
                _cam.farClipPlane = 100f;
                _cam.depth = 0f;
                _cam.cullingMask &= ~(1 << GunLayer);
                _cam.clearFlags = CameraClearFlags.SolidColor;
                _cam.backgroundColor = Color.black;

                // v6: dedicated viewmodel camera renders ONLY the gun layer,
                // after the main camera + feed canvas, clearing depth only
                // so the room image stays visible behind the gun.
                var viewObj = new GameObject("Viewmodel Camera");
                viewObj.transform.SetParent(_cam.transform, false);
                _viewCam = viewObj.AddComponent<Camera>();
                _viewCam.clearFlags = CameraClearFlags.Depth;
                _viewCam.cullingMask = 1 << GunLayer;
                _viewCam.depth = 1f;
                _viewCam.nearClipPlane = 0.01f;
                _viewCam.farClipPlane = 10f;
                _viewCam.fieldOfView = 55f;
                _viewCam.allowHDR = false;
                _viewCam.allowMSAA = false;
            }
            RenderSettings.ambientLight = new Color(0.55f, 0.58f, 0.62f);
            RenderSettings.ambientIntensity = 1.1f;

            BuildLights();
            BuildGun();
            _builtSignature = Signature();
            BuildEffects();
            BuildAudio();
            SetLayerRecursive(_gunRoot.gameObject, GunLayer);
            if (_sparks != null) SetLayerRecursive(_sparks.gameObject, GunLayer);

            if (_hud != null)
            {
                _hud.OnFirePressed += OnFire;
                _hud.OnAimChanged += aiming => { };
                _hud.OnReloadStarted += OnReload;
            }
            if (SystemInfo.supportsGyroscope) Input.gyro.enabled = true;
        }

        private static string Signature() =>
            WeaponCatalog.Equipped.Id + ":" + StoreState.EquippedSkin + ":" +
            WeaponCatalog.AttachmentSignature(WeaponCatalog.Equipped);

        /// <summary>v15: rebuild when Gunsmith weapon or Store skin changed.</summary>
        public void RefreshIfChanged()
        {
            string sig = Signature();
            if (sig == _builtSignature || _gunRoot == null) return;
            Destroy(_gunRoot.gameObject);
            if (_sparks != null) Destroy(_sparks.gameObject);
            BuildGun(); BuildEffects();
            SetLayerRecursive(_gunRoot.gameObject, GunLayer);
            if (_sparks != null) SetLayerRecursive(_sparks.gameObject, GunLayer);
            _builtSignature = sig;
        }

        private void OnDestroy()
        {
            if (_hud != null)
            {
                _hud.OnFirePressed -= OnFire;
                _hud.OnReloadStarted -= OnReload;
            }
        }

        // ---------------- construction ----------------

        private void BuildLights()
        {
            var key = new GameObject("Viewmodel Key Light");
            Light l = key.AddComponent<Light>();
            l.type = LightType.Directional;
            l.intensity = 1.35f;
            l.color = new Color(1f, 0.97f, 0.9f);
            key.transform.rotation = Quaternion.Euler(38f, -32f, 0f);

            var rim = new GameObject("Viewmodel Rim Light");
            Light r = rim.AddComponent<Light>();
            r.type = LightType.Directional;
            r.intensity = 0.8f;
            r.color = Cyan;
            rim.transform.rotation = Quaternion.Euler(-12f, 140f, 0f);
        }

        private static void SetLayerRecursive(GameObject obj, int layer)
        {
            obj.layer = layer;
            foreach (Transform child in obj.transform)
                SetLayerRecursive(child.gameObject, layer);
        }

        private static Material Mat(Color color, float metallic, float smoothness, Color? emission = null)
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            var m = new Material(shader);
            m.color = color;
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Glossiness", smoothness);
            if (emission.HasValue)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
            }
            return m;
        }

        private static void ApplyTex(Material m, string path, float tiling)
        {
            var tex = Resources.Load<Texture2D>(path);
            if (tex == null || m == null || !m.HasProperty("_MainTex")) return;
            m.mainTexture = tex;
            m.mainTextureScale = new Vector2(tiling, tiling);
            // texture multiplies colour: lift tint so gun is not near-black
            m.color = Color.Lerp(m.color, Color.white, 0.45f);
        }

        private Transform Part(Transform parent, PrimitiveType type, string name,
            Vector3 pos, Vector3 scale, Vector3 euler, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.transform.localEulerAngles = euler;
            go.GetComponent<Renderer>().material = mat;
            return go.transform;
        }

        private void BuildGun()
        {
            _gunRoot = new GameObject("GunRoot").transform;
            if (_viewCam != null) _gunRoot.SetParent(_viewCam.transform, false);
            else if (_cam != null) _gunRoot.SetParent(_cam.transform, false);
            _gunRoot.localPosition = _hipPos;
            _gunRoot.localScale = Vector3.one * 1.25f;
            _gunRoot.localRotation = _hipRot;

            _gun = new GameObject("Blaster").transform;
            _gun.SetParent(_gunRoot, false);

            // v7: Blender V2 modern gun (owner-approved design). Falls back
            // to the code-built gun below if the model fails to load.
            // v8: FBX gun invisible on phone (v7 video) — proven code gun used.
            if (TryBuildPremiumGun()) { BuildAttachmentVisuals(); return; }

            // v15: equipped Store gun skin colours the whole viewmodel.
            var skin = StoreState.Skins[StoreState.EquippedSkin];
            Material body = Mat(skin.Body, 0.55f, 0.42f);
            Material body2 = Mat(skin.Body2, 0.6f, 0.48f);
            Material accent = Mat(skin.Accent, 0.25f, 0.38f,
                StoreState.EquippedSkin == 3 ? skin.Accent * 1.4f : (Color?)null);
            Material cyanGlow = Mat(new Color(0.10f, 0.10f, 0.11f), 0.5f, 0.5f);
            Material rubber = Mat(new Color(0.028f, 0.028f, 0.03f), 0.05f, 0.16f);
            Material glove = Mat(new Color(0.13f, 0.12f, 0.11f), 0.0f, 0.28f);
            // premium PBR-ish albedo (grain only, skin colour still tints)
            ApplyTex(body, "Textures/premium_of_gunmetal_brushed", 3f);
            ApplyTex(body2, "Textures/premium_of_carbon_weave", 4f);
            ApplyTex(rubber, "Textures/premium_of_polymer_speckle", 3f);
            ApplyTex(glove, "Textures/premium_of_glove_fabric", 2f);
            Material glovePad = Mat(new Color(0.09f, 0.085f, 0.08f), 0.0f, 0.32f);
            Material sleeve = Mat(new Color(0.16f, 0.17f, 0.14f), 0.0f, 0.14f); // olive drab
            string cat = WeaponCatalog.Equipped.Category;
            bool isPistol = cat == "pistol", isShotgun = cat == "shotgun";
            bool isSniper = WeaponCatalog.Equipped.Id.Contains("sniper") ||
                            WeaponCatalog.Equipped.Id.Contains("dmr");
            bool isHeavy = cat == "heavy", isSmg = cat == "smg";
            float lenScale = isPistol ? 0.55f : isSmg ? 0.78f : isSniper ? 1.35f : isShotgun ? 1.05f : 1f;
            _gun.localScale = new Vector3(isHeavy ? 1.18f : 1f, isHeavy ? 1.12f : 1f, lenScale);

            // Receiver + upper rail (gun points +Z, muzzle far)
            Part(_gun, PrimitiveType.Cube, "Receiver", new Vector3(0, 0, 0.02f),
                new Vector3(0.052f, 0.085f, 0.34f), Vector3.zero, body);
            Part(_gun, PrimitiveType.Cube, "TopRail", new Vector3(0, 0.052f, 0.03f),
                new Vector3(0.034f, 0.02f, 0.36f), Vector3.zero, body2);
            for (int i = 0; i < 7; i++)
                Part(_gun, PrimitiveType.Cube, "RailSlot", new Vector3(0, 0.066f, -0.11f + i * 0.045f),
                    new Vector3(0.04f, 0.012f, 0.02f), Vector3.zero, rubber);
            // Side panels + glowing energy strips
            Part(_gun, PrimitiveType.Cube, "SidePanelL", new Vector3(-0.028f, -0.005f, 0.05f),
                new Vector3(0.006f, 0.055f, 0.24f), Vector3.zero, body2);
            Part(_gun, PrimitiveType.Cube, "SidePanelR", new Vector3(0.028f, -0.005f, 0.05f),
                new Vector3(0.006f, 0.055f, 0.24f), Vector3.zero, body2);
            Part(_gun, PrimitiveType.Cube, "GlowStripL", new Vector3(-0.032f, 0.012f, 0.06f),
                new Vector3(0.004f, 0.012f, 0.20f), Vector3.zero, accent);
            Part(_gun, PrimitiveType.Cube, "GlowStripR", new Vector3(0.032f, 0.012f, 0.06f),
                new Vector3(0.004f, 0.012f, 0.20f), Vector3.zero, accent);
            Part(_gun, PrimitiveType.Cube, "GlowStripTop", new Vector3(0, 0.045f, 0.16f),
                new Vector3(0.012f, 0.006f, 0.10f), Vector3.zero, cyanGlow);

            // Barrel shroud + barrel + muzzle brake
            Part(_gun, PrimitiveType.Cylinder, "Shroud", new Vector3(0, 0.008f, 0.26f),
                new Vector3(0.052f, 0.11f, 0.052f), new Vector3(90f, 0, 0), body2);
            for (int i = 0; i < 4; i++)
                Part(_gun, PrimitiveType.Cylinder, "ShroudRing", new Vector3(0, 0.008f, 0.20f + i * 0.045f),
                    new Vector3(0.058f, 0.008f, 0.058f), new Vector3(90f, 0, 0),
                    i == 3 ? accent : body);
            Part(_gun, PrimitiveType.Cylinder, "Barrel", new Vector3(0, 0.008f, 0.36f),
                new Vector3(0.026f, 0.05f, 0.026f), new Vector3(90f, 0, 0), body);
            Part(_gun, PrimitiveType.Cylinder, "MuzzleBrake", new Vector3(0, 0.008f, 0.405f),
                new Vector3(0.04f, 0.028f, 0.04f), new Vector3(90f, 0, 0), body2);
            Part(_gun, PrimitiveType.Cylinder, "MuzzleBore", new Vector3(0, 0.008f, 0.42f),
                new Vector3(0.02f, 0.004f, 0.02f), new Vector3(90f, 0, 0), rubber);

            // Energy cell (magazine) — animated on reload
            _magazine = new GameObject("Magazine").transform;
            _magazine.SetParent(_gun, false);
            _magazine.localPosition = new Vector3(0, -0.045f, 0.075f);
            Part(_magazine, PrimitiveType.Cube, "Cell", new Vector3(0, -0.055f, 0),
                new Vector3(0.04f, 0.13f, 0.07f), new Vector3(8f, 0, 0), body2);
            Part(_magazine, PrimitiveType.Cube, "CellGlow", new Vector3(0, -0.055f, 0.037f),
                new Vector3(0.02f, 0.10f, 0.004f), new Vector3(8f, 0, 0), accent);
            Part(_magazine, PrimitiveType.Cube, "CellBase", new Vector3(0, -0.125f, 0.01f),
                new Vector3(0.048f, 0.018f, 0.085f), new Vector3(8f, 0, 0), rubber);

            // Grip + trigger guard
            Part(_gun, PrimitiveType.Cube, "Grip", new Vector3(0, -0.085f, -0.075f),
                new Vector3(0.042f, 0.12f, 0.055f), new Vector3(18f, 0, 0), rubber);
            Part(_gun, PrimitiveType.Cube, "GripPanel", new Vector3(0.023f, -0.085f, -0.078f),
                new Vector3(0.004f, 0.09f, 0.045f), new Vector3(18f, 0, 0), body2);
            Part(_gun, PrimitiveType.Cube, "TriggerGuard", new Vector3(0, -0.062f, -0.015f),
                new Vector3(0.014f, 0.008f, 0.085f), Vector3.zero, body);
            Part(_gun, PrimitiveType.Cube, "Trigger", new Vector3(0, -0.048f, -0.028f),
                new Vector3(0.008f, 0.035f, 0.01f), new Vector3(12f, 0, 0), body2);

            // Stock
            Part(_gun, PrimitiveType.Cube, "StockBar", new Vector3(0, 0.012f, -0.20f),
                new Vector3(0.032f, 0.04f, 0.12f), Vector3.zero, body);
            Part(_gun, PrimitiveType.Cube, "ButtPad", new Vector3(0, -0.01f, -0.27f),
                new Vector3(0.045f, 0.11f, 0.03f), Vector3.zero, rubber);

            // Iron sights: rear ring posts + front post with glowing dot.
            // Sight line sits at y=0.155 so AIM (gun y=-0.155) centres it.
            Part(_gun, PrimitiveType.Cube, "RearSightL", new Vector3(-0.02f, 0.105f, -0.10f),
                new Vector3(0.008f, 0.09f, 0.014f), Vector3.zero, body);
            Part(_gun, PrimitiveType.Cube, "RearSightR", new Vector3(0.02f, 0.105f, -0.10f),
                new Vector3(0.008f, 0.09f, 0.014f), Vector3.zero, body);
            Part(_gun, PrimitiveType.Cube, "RearSightTop", new Vector3(0, 0.152f, -0.10f),
                new Vector3(0.048f, 0.008f, 0.014f), Vector3.zero, body);
            Part(_gun, PrimitiveType.Sphere, "RearDotL", new Vector3(-0.02f, 0.145f, -0.108f),
                Vector3.one * 0.009f, Vector3.zero, accent);
            Part(_gun, PrimitiveType.Sphere, "RearDotR", new Vector3(0.02f, 0.145f, -0.108f),
                Vector3.one * 0.009f, Vector3.zero, accent);
            Part(_gun, PrimitiveType.Cube, "FrontPost", new Vector3(0, 0.105f, 0.30f),
                new Vector3(0.007f, 0.09f, 0.012f), Vector3.zero, body);
            Part(_gun, PrimitiveType.Sphere, "FrontDot", new Vector3(0, 0.152f, 0.30f),
                Vector3.one * 0.011f, Vector3.zero,
                Mat(new Color(0.3f, 0.02f, 0.02f), 0.1f, 0.4f, new Color(1f, 0.08f, 0.05f) * 2.5f));
            // Red-dot sight housing on the rail (modern realistic)
            if (!isPistol)
            {
                Part(_gun, PrimitiveType.Cube, "RedDotBase", new Vector3(0, 0.075f, 0.02f),
                    new Vector3(0.04f, 0.025f, 0.07f), Vector3.zero, body);
                Part(_gun, PrimitiveType.Cylinder, "RedDotTube", new Vector3(0, 0.115f, 0.02f),
                    new Vector3(0.045f, 0.035f, 0.045f), new Vector3(90f, 0, 0), body2);
                Part(_gun, PrimitiveType.Cylinder, "RedDotLens", new Vector3(0, 0.115f, -0.017f),
                    new Vector3(0.038f, 0.003f, 0.038f), new Vector3(90f, 0, 0),
                    Mat(new Color(0.05f, 0.10f, 0.16f), 0.8f, 0.9f, new Color(0.15f, 0.35f, 0.6f) * 0.8f));
            }
            if (isSniper)
            {
                // Long scope + bipod
                Part(_gun, PrimitiveType.Cylinder, "Scope", new Vector3(0, 0.13f, -0.02f),
                    new Vector3(0.042f, 0.11f, 0.042f), new Vector3(90f, 0, 0), body);
                Part(_gun, PrimitiveType.Cylinder, "ScopeBell", new Vector3(0, 0.13f, 0.10f),
                    new Vector3(0.06f, 0.03f, 0.06f), new Vector3(90f, 0, 0), body2);
                Part(_gun, PrimitiveType.Cylinder, "BipodL", new Vector3(-0.045f, -0.10f, 0.30f),
                    new Vector3(0.012f, 0.11f, 0.012f), new Vector3(0, 0, 22f), body2);
                Part(_gun, PrimitiveType.Cylinder, "BipodR", new Vector3(0.045f, -0.10f, 0.30f),
                    new Vector3(0.012f, 0.11f, 0.012f), new Vector3(0, 0, -22f), body2);
            }
            if (isShotgun)
            {
                // Thick barrel + pump grip + shell holder
                Part(_gun, PrimitiveType.Cylinder, "ShotBarrel", new Vector3(0, 0.02f, 0.34f),
                    new Vector3(0.045f, 0.16f, 0.045f), new Vector3(90f, 0, 0), body2);
                Part(_gun, PrimitiveType.Cube, "Pump", new Vector3(0, -0.035f, 0.24f),
                    new Vector3(0.055f, 0.05f, 0.14f), Vector3.zero, accent);
                for (int i = 0; i < 4; i++)
                    Part(_gun, PrimitiveType.Cylinder, "Shell" + i,
                        new Vector3(0.035f, -0.01f - i * 0.0f, -0.02f + i * 0.035f),
                        new Vector3(0.02f, 0.03f, 0.02f), Vector3.zero,
                        Mat(new Color(0.65f, 0.08f, 0.06f), 0.2f, 0.4f));
            }
            if (isHeavy)
            {
                // Big box magazine + carry handle
                Part(_gun, PrimitiveType.Cube, "BoxMag", new Vector3(0, -0.13f, 0.06f),
                    new Vector3(0.09f, 0.13f, 0.11f), Vector3.zero, body2);
                Part(_gun, PrimitiveType.Cube, "CarryHandle", new Vector3(0, 0.10f, 0.05f),
                    new Vector3(0.02f, 0.02f, 0.18f), Vector3.zero, body);
            }
            if (isPistol)
            {
                // Slide + tac light, no stock look (stock scaled away by lenScale)
                Part(_gun, PrimitiveType.Cube, "Slide", new Vector3(0, 0.045f, 0.10f),
                    new Vector3(0.045f, 0.04f, 0.30f), Vector3.zero, body2);
                Part(_gun, PrimitiveType.Cube, "TacLight", new Vector3(0, -0.03f, 0.22f),
                    new Vector3(0.04f, 0.04f, 0.07f), Vector3.zero, body);
            }
            Part(_gun, PrimitiveType.Cube, "FrontGuardL", new Vector3(-0.024f, 0.095f, 0.30f),
                new Vector3(0.006f, 0.07f, 0.012f), Vector3.zero, body2);
            Part(_gun, PrimitiveType.Cube, "FrontGuardR", new Vector3(0.024f, 0.095f, 0.30f),
                new Vector3(0.006f, 0.07f, 0.012f), Vector3.zero, body2);

            // ---- v16 original realistic details ----
            // Ejection port + bolt, charging handle, selector, pins,
            // mag ribs, handguard vents, muzzle slots, optic turrets,
            // sling mount, engraved-style side markings (own design).
            Part(_gun, PrimitiveType.Cube, "EjectionPort", new Vector3(0.028f, 0.022f, 0.02f),
                new Vector3(0.005f, 0.028f, 0.085f), Vector3.zero, rubber);
            Part(_gun, PrimitiveType.Cube, "Bolt", new Vector3(0.030f, 0.022f, 0.005f),
                new Vector3(0.004f, 0.018f, 0.040f), Vector3.zero,
                Mat(new Color(0.42f,0.43f,0.45f), 0.85f, 0.55f));
            Part(_gun, PrimitiveType.Cube, "ChargingHandle", new Vector3(0, 0.045f, -0.155f),
                new Vector3(0.055f, 0.014f, 0.028f), Vector3.zero, body2);
            Part(_gun, PrimitiveType.Cylinder, "Selector", new Vector3(0.030f, -0.018f, -0.055f),
                new Vector3(0.010f, 0.006f, 0.010f), new Vector3(0, 0, 90f), body2);
            Part(_gun, PrimitiveType.Cube, "SelectorLever", new Vector3(0.034f, -0.026f, -0.040f),
                new Vector3(0.006f, 0.010f, 0.034f), new Vector3(-24f, 0, 0), body2);
            for (int i = 0; i < 3; i++)
                Part(_gun, PrimitiveType.Cylinder, "Pin" + i,
                    new Vector3(0.028f, -0.005f, -0.10f + i * 0.11f),
                    new Vector3(0.009f, 0.004f, 0.009f), new Vector3(0, 0, 90f),
                    Mat(new Color(0.35f,0.36f,0.38f), 0.8f, 0.5f));
            for (int i = 0; i < 5; i++)
                Part(_gun, PrimitiveType.Cube, "MagRib" + i,
                    new Vector3(0.021f, -0.075f - i * 0.0f, 0.045f + i * 0.014f),
                    new Vector3(0.003f, 0.105f, 0.007f), new Vector3(8f, 0, 0), rubber);
            for (int i = 0; i < 6; i++)
            {
                Part(_gun, PrimitiveType.Cube, "VentR" + i,
                    new Vector3(0.027f, 0.008f, 0.185f + i * 0.028f),
                    new Vector3(0.004f, 0.020f, 0.014f), Vector3.zero, rubber);
                Part(_gun, PrimitiveType.Cube, "VentL" + i,
                    new Vector3(-0.027f, 0.008f, 0.185f + i * 0.028f),
                    new Vector3(0.004f, 0.020f, 0.014f), Vector3.zero, rubber);
            }
            for (int i = 0; i < 3; i++)
                Part(_gun, PrimitiveType.Cube, "MuzzleSlot" + i,
                    new Vector3(0, 0.030f, 0.392f + i * 0.016f),
                    new Vector3(0.030f, 0.010f, 0.008f), Vector3.zero, rubber);
            Part(_gun, PrimitiveType.Cylinder, "OpticTurret", new Vector3(0, 0.148f, 0.02f),
                new Vector3(0.020f, 0.012f, 0.020f), Vector3.zero, body2);
            Part(_gun, PrimitiveType.Cylinder, "OpticDial", new Vector3(0.028f, 0.115f, 0.02f),
                new Vector3(0.016f, 0.010f, 0.016f), new Vector3(0, 0, 90f), body2);
            Part(_gun, PrimitiveType.Cube, "SlingMount", new Vector3(-0.030f, -0.030f, 0.14f),
                new Vector3(0.006f, 0.030f, 0.012f), Vector3.zero, body2);
            // forward assist + mag release + bolt catch
            Part(_gun, PrimitiveType.Cylinder, "FwdAssist", new Vector3(0.030f, 0.005f, -0.045f),
                new Vector3(0.012f, 0.014f, 0.012f), new Vector3(0, 0, 90f), body2);
            Part(_gun, PrimitiveType.Cylinder, "MagRelease", new Vector3(0.030f, -0.028f, 0.045f),
                new Vector3(0.011f, 0.006f, 0.011f), new Vector3(0, 0, 90f), body2);
            Part(_gun, PrimitiveType.Cube, "BoltCatch", new Vector3(-0.029f, 0.010f, 0.01f),
                new Vector3(0.005f, 0.034f, 0.014f), Vector3.zero, body2);

            // ---- gloved right hand on grip + forearm ----
            Transform hand = new GameObject("GlovedHand").transform;
            hand.SetParent(_gun, false);
            Part(hand, PrimitiveType.Sphere, "Palm", new Vector3(0.012f, -0.085f, -0.095f),
                new Vector3(0.075f, 0.095f, 0.085f), new Vector3(18f, 0, -8f), glove);
            Part(hand, PrimitiveType.Sphere, "KnucklePad", new Vector3(-0.018f, -0.055f, -0.062f),
                new Vector3(0.045f, 0.05f, 0.07f), Vector3.zero, glovePad);
            // Four fingers wrapped around the grip front
            for (int i = 0; i < 4; i++)
            {
                float y = -0.045f - i * 0.027f;
                Part(hand, PrimitiveType.Capsule, "Finger" + i, new Vector3(-0.005f, y, -0.052f),
                    new Vector3(0.021f, 0.032f, 0.021f), new Vector3(0, 0, 90f), glove);
                Part(hand, PrimitiveType.Sphere, "FingerTip" + i, new Vector3(0.026f, y, -0.058f),
                    Vector3.one * 0.02f, Vector3.zero, glovePad);
            }
            // Thumb along the left side
            Part(hand, PrimitiveType.Capsule, "Thumb", new Vector3(-0.032f, -0.055f, -0.075f),
                new Vector3(0.022f, 0.04f, 0.022f), new Vector3(55f, 0, 18f), glove);
            // Wrist + forearm going down-right out of frame
            Part(hand, PrimitiveType.Capsule, "Wrist", new Vector3(0.045f, -0.16f, -0.13f),
                new Vector3(0.062f, 0.07f, 0.062f), new Vector3(38f, 0, -28f), glovePad);
            Part(hand, PrimitiveType.Capsule, "Forearm", new Vector3(0.13f, -0.30f, -0.20f),
                new Vector3(0.105f, 0.22f, 0.105f), new Vector3(30f, 0, -32f), sleeve);
            Part(hand, PrimitiveType.Cylinder, "Cuff", new Vector3(0.075f, -0.205f, -0.155f),
                new Vector3(0.085f, 0.012f, 0.085f), new Vector3(38f, 0, -28f), accent);

            _muzzle = new GameObject("Muzzle").transform;
            _muzzle.SetParent(_gun, false);
            _muzzle.localPosition = new Vector3(0, 0.008f, 0.435f);
            BuildAttachmentVisuals();
        }

        /// v22: visible attachments on the gun (scope / suppressor /
        /// foregrip / extended magazine), dark tactical materials.
        private void BuildAttachmentVisuals()
        {
            var w = WeaponCatalog.Equipped;
            Material dark = Mat(new Color(0.05f, 0.055f, 0.065f), 0.55f, 0.45f);
            Material dark2 = Mat(new Color(0.10f, 0.105f, 0.12f), 0.5f, 0.4f);
            if (WeaponCatalog.HasAttachment(w, "optic"))
            {
                Part(_gun, PrimitiveType.Cylinder, "AttScope",
                    new Vector3(0, 0.115f, 0.02f),
                    new Vector3(0.045f, 0.085f, 0.045f),
                    new Vector3(90f, 0, 0), dark);
                Part(_gun, PrimitiveType.Cylinder, "AttScopeLens",
                    new Vector3(0, 0.115f, 0.105f),
                    new Vector3(0.036f, 0.004f, 0.036f), new Vector3(90f, 0, 0),
                    Mat(new Color(0.02f, 0.10f, 0.16f), 0.8f, 0.9f,
                        new Color(0.1f, 0.5f, 0.9f) * 0.8f));
                Part(_gun, PrimitiveType.Cube, "AttScopeMount",
                    new Vector3(0, 0.075f, 0.02f),
                    new Vector3(0.03f, 0.035f, 0.05f), Vector3.zero, dark2);
            }
            if (WeaponCatalog.Suppressed(w) && _muzzle != null)
            {
                Vector3 mp = _muzzle.localPosition;
                Part(_gun, PrimitiveType.Cylinder, "AttSuppressor",
                    new Vector3(mp.x, mp.y, mp.z + 0.075f),
                    new Vector3(0.052f, 0.075f, 0.052f),
                    new Vector3(90f, 0, 0), dark);
                for(int i=0;i<3;i++) Part(_gun, PrimitiveType.Cylinder, "AttSupRing"+i,
                    new Vector3(mp.x, mp.y, mp.z+0.035f+i*0.045f),
                    new Vector3(0.056f,0.006f,0.056f), new Vector3(90f,0,0), dark2);
                Part(_gun, PrimitiveType.Cylinder, "AttSupCap",
                    new Vector3(mp.x, mp.y, mp.z+0.152f),
                    new Vector3(0.040f,0.004f,0.040f), new Vector3(90f,0,0), dark2);
                _muzzle.localPosition = new Vector3(mp.x, mp.y, mp.z + 0.15f);
            }
            if (WeaponCatalog.HasAttachment(w, "grip")) {
                Part(_gun, PrimitiveType.Cube, "AttForegrip",
                    new Vector3(0, -0.085f, 0.24f),
                    new Vector3(0.04f, 0.11f, 0.05f),
                    new Vector3(12f, 0, 0), dark2);
                for(int i=0;i<3;i++) Part(_gun, PrimitiveType.Cube, "AttGripRib"+i,
                    new Vector3(0,-0.06f-i*0.03f,0.245f-i*0.006f),
                    new Vector3(0.044f,0.008f,0.054f), new Vector3(12f,0,0), dark);
            }
            if (WeaponCatalog.HasAttachment(w, "magazine") && _magazine != null)
                Part(_magazine, PrimitiveType.Cube, "AttExtMag",
                    new Vector3(0, -0.19f, 0.015f),
                    new Vector3(0.042f, 0.09f, 0.072f),
                    new Vector3(8f, 0, 0), dark);
        }


        private bool TryBuildPremiumGun()
        {
            try {
                string cat = WeaponCatalog.Equipped.Category.ToLowerInvariant();
                string wid = WeaponCatalog.Equipped.Id.ToLowerInvariant();
                // Rebuild: realistic CC0 model per category (design visibly changes)
                string path =
                    cat.Contains("pistol") ? "Models/rebuild_pistol" :
                    cat.Contains("shotgun") ? "Models/rebuild_shotgun" :
                    wid.Contains("sniper") || wid.Contains("dmr") ? "Models/rebuild_sniper" :
                    cat.Contains("smg") ? "Models/rebuild_smg" :
                    cat.Contains("heavy") ? "Models/rebuild_heavy" :
                    "Models/rebuild_rifle";
                var prefab = Resources.Load<GameObject>(path);
                if (prefab == null) return false;
                var model = Instantiate(prefab, _gun, false);
                var b = ModelUtil.WorldBounds(model);
                float maxDim = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                if (maxDim < 0.001f) { Destroy(model); return false; }
                float target = cat.Contains("pistol") ? 0.42f : (wid.Contains("sniper") ? 1.15f : 0.95f);
                model.transform.localScale *= target / maxDim;
                var b2 = ModelUtil.WorldBounds(model);
                model.transform.localPosition -= _gun.InverseTransformPoint(b2.center);
                model.transform.localPosition += new Vector3(0f, 0.02f, 0.08f);
                foreach (var r in model.GetComponentsInChildren<Renderer>(true)) {
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    foreach (var m in r.sharedMaterials) {
                        if (m == null) continue;
                        if (m.shader != null && m.shader.name.Contains("Error")) m.shader = Shader.Find("Standard");
                        {
                            // v21 dark tactical tint (was bright cyan toy on phone)
                            string mn0 = m.name.ToLowerInvariant();
                            if (m.HasProperty("_Color") && !mn0.Contains("sight") && !mn0.Contains("lens") && !mn0.Contains("emiss"))
                                m.color = new Color(0.34f, 0.35f, 0.37f, 1f);
                            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.6f);
                            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.42f);
                            // FBX importer does not wire metallic-gloss; assign by material name.
                            string mn = m.name.ToLowerInvariant();
                            string prefix = mn.Contains("gunmetal") ? "gunmetal" :
                                            mn.Contains("alloy") ? "alloy_dark" :
                                            mn.Contains("polymer") ? "polymer_black" : null;
                            if (prefix != null) {
                                var alb = Resources.Load<Texture2D>("Models/Textures/" + prefix + "_albedo");
                                if (alb != null && m.HasProperty("_MainTex")) m.SetTexture("_MainTex", alb);
                                var nrm = Resources.Load<Texture2D>("Models/Textures/" + prefix + "_normal");
                                if (nrm != null && m.HasProperty("_BumpMap")) {
                                    m.SetTexture("_BumpMap", nrm);
                                    m.EnableKeyword("_NORMALMAP");
                                }
                            }
                            if (prefix != null && m.HasProperty("_MetallicGlossMap") &&
                                m.GetTexture("_MetallicGlossMap") == null) {
                                var mg = Resources.Load<Texture2D>("Models/Textures/" + prefix + "_metallic_gloss");
                                if (mg != null) {
                                    m.SetTexture("_MetallicGlossMap", mg);
                                    m.EnableKeyword("_METALLICGLOSSMAP");
                                    m.SetFloat("_Metallic", 1f);
                                    m.SetFloat("_Glossiness", 1f);
                                }
                            }
                        }
                    }
                }
                AttachGloves(cat.Contains("pistol"));
                var anim = model.GetComponentInChildren<Animation>();
                if (anim != null && anim.clip != null) anim.Play();
                _magazine = new GameObject("Magazine").transform;
                _magazine.SetParent(_gun, false); _magazine.localPosition = new Vector3(0f,-0.10f,0.02f);
                _muzzle = new GameObject("Muzzle").transform;
                _muzzle.SetParent(_gun, false); _muzzle.localPosition = new Vector3(0f,0.06f,0.55f);
                Debug.Log("[OpenFight] Premium FBX gun " + path + " bounds=" + ModelUtil.WorldBounds(model).size);
                return true;
            } catch (System.Exception e) {
                Debug.LogWarning("[OpenFight] Premium gun fallback: " + e.Message);
                foreach (Transform c in _gun) Destroy(c.gameObject);
                return false;
            }
        }
        private static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform c in root)
            {
                var f = FindDeep(c, name);
                if (f != null) return f;
            }
            return null;
        }

        private static void CurlFingers(Transform arm, float prox, float mid, float dist, float thumb)
        {
            if (arm == null) return;
            foreach (var f in new[] { "Index", "Middle", "Ring", "Pinky", "Thumb" })
            {
                float a = f == "Thumb" ? thumb : prox;
                float b = f == "Thumb" ? thumb * 0.8f : mid;
                float c = f == "Thumb" ? thumb * 0.6f : dist;
                if (f == "Index") { a *= 0.45f; b *= 0.7f; }
                var p = FindDeep(arm, f + "_Proximal");
                var m = FindDeep(arm, f + "_Middle");
                var d = FindDeep(arm, f + "_Distal");
                if (p != null) p.localRotation = Quaternion.Euler(a, 0, 0);
                if (m != null) m.localRotation = Quaternion.Euler(b, 0, 0);
                if (d != null) d.localRotation = Quaternion.Euler(c, 0, 0);
            }
        }

        /// <summary>Meshy gloves (CC BY 4.0, credited in About): right grip, left forend / pistol support.</summary>
        private void AttachGloves(bool pistol)
        {
            try
            {
                var prefab = Resources.Load<GameObject>("Models/meshy_gloves");
                if (prefab == null) { Debug.LogWarning("[OpenFight] gloves prefab missing"); return; }
                var gloves = Instantiate(prefab, _gun, false);
                gloves.name = "MeshyGloves";
                var right = FindDeep(gloves.transform, "RightHand");
                var left = FindDeep(gloves.transform, "LeftHand");
                CurlFingers(right, -72f, -58f, -32f, -26f);
                CurlFingers(left, -66f, -55f, -30f, -30f);
                if (right != null)
                {
                    right.localPosition = pistol ? new Vector3(0.02f, -0.03f, -0.04f)
                                                 : new Vector3(0.03f, -0.04f, -0.14f);
                    right.localRotation = Quaternion.Euler(258f, -72f, -78f);
                }
                if (left != null)
                {
                    left.localPosition = pistol ? new Vector3(-0.03f, -0.07f, -0.03f)
                                                : new Vector3(-0.015f, 0.005f, 0.24f);
                    left.localRotation = pistol ? Quaternion.Euler(252f, 55f, 72f)
                                                : Quaternion.Euler(268f, 68f, 80f);
                }
                foreach (var r in gloves.GetComponentsInChildren<Renderer>(true))
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                Debug.Log("[OpenFight] Meshy gloves attached pistol=" + pistol);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[OpenFight] gloves attach failed: " + e.Message);
            }
        }

        private bool TryBuildFbxGun()
        {
            try
            {
                Transform wrapper = ModelUtil.LoadOriented(
                    "Models/OpenFight_Gun_V2", _gun,
                    "Buttpad", "EnergyMuzzleRing", 0.95f, false,
                    new Vector3(0f, 0.02f, 0.05f));
                if (wrapper == null) return false;

                // Gloved hand + forearm under the V2 grip (kept from v5 feel).
                Material glove = Mat(new Color(0.09f, 0.10f, 0.11f), 0f, 0.28f);
                Material sleeve = Mat(new Color(0.07f, 0.13f, 0.10f), 0f, 0.15f);
                Material accent = Mat(new Color(0.02f, 0.25f, 0.14f), 0.2f, 0.4f, Emerald * 2.2f);
                Transform hand = new GameObject("GlovedHand").transform;
                hand.SetParent(_gun, false);
                Part(hand, PrimitiveType.Sphere, "Palm", new Vector3(0.02f, -0.17f, -0.18f),
                    new Vector3(0.085f, 0.10f, 0.095f), new Vector3(18f, 0, -8f), glove);
                for (int i = 0; i < 4; i++)
                    Part(hand, PrimitiveType.Capsule, "Finger" + i,
                        new Vector3(-0.01f, -0.12f - i * 0.03f, -0.135f),
                        new Vector3(0.023f, 0.035f, 0.023f), new Vector3(0, 0, 90f), glove);
                Part(hand, PrimitiveType.Capsule, "Forearm", new Vector3(0.16f, -0.38f, -0.28f),
                    new Vector3(0.115f, 0.24f, 0.115f), new Vector3(30f, 0, -32f), sleeve);
                Part(hand, PrimitiveType.Cylinder, "Cuff", new Vector3(0.09f, -0.26f, -0.21f),
                    new Vector3(0.09f, 0.012f, 0.09f), new Vector3(38f, 0, -28f), accent);

                _magazine = new GameObject("Magazine").transform;
                _magazine.SetParent(_gun, false);
                _magazine.localPosition = new Vector3(0f, -0.10f, 0.02f);

                _muzzle = new GameObject("Muzzle").transform;
                _muzzle.SetParent(_gun, false);
                _muzzle.localPosition = new Vector3(0f, 0.10f, 0.55f);
                Debug.Log("[OpenFight] Blender V2 gun in game");
                return true;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[OpenFight] V2 gun failed, code gun fallback: " + e.Message);
                foreach (Transform c in _gun) Destroy(c.gameObject);
                return false;
            }
        }

        private void BuildEffects()
        {
            // Muzzle flash light + additive star planes
            var flashObj = new GameObject("MuzzleFlashLight");
            flashObj.transform.SetParent(_muzzle, false);
            _flashLight = flashObj.AddComponent<Light>();
            _flashLight.type = LightType.Point;
            _flashLight.color = new Color(1f, 0.62f, 0.22f);
            _flashLight.intensity = 0f;
            _flashLight.range = 2.2f;

            _flashStar = new GameObject("MuzzleFlashStar");
            _flashStar.transform.SetParent(_muzzle, false);
            Material flashMat = new Material(Shader.Find("Sprites/Default"));
            flashMat.color = new Color(1f, 0.72f, 0.30f, 0.95f);
            var flashTex = Resources.Load<Texture2D>("Textures/premium_muzzle_flash");
            if (flashTex != null) { flashMat.mainTexture = flashTex; flashMat.color = Color.white; }
            for (int i = 0; i < 3; i++)
            {
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                var col = quad.GetComponent<Collider>();
                if (col != null) Destroy(col);
                quad.transform.SetParent(_flashStar.transform, false);
                quad.transform.localScale = new Vector3(0.16f, 0.045f, 1f);
                quad.transform.localEulerAngles = new Vector3(0, 0, i * 60f);
                quad.GetComponent<Renderer>().material = flashMat;
            }
            var core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var coreCol = core.GetComponent<Collider>();
            if (coreCol != null) Destroy(coreCol);
            core.transform.SetParent(_flashStar.transform, false);
            core.transform.localScale = Vector3.one * 0.045f;
            core.GetComponent<Renderer>().material = flashMat;
            _flashStar.SetActive(false);

            // v14: NO laser tracer — real bullet projectile only.

            // Impact sparks
            var sparkObj = new GameObject("ImpactSparks");
            _sparks = sparkObj.AddComponent<ParticleSystem>();
            var main = _sparks.main;
            main.duration = 0.35f;
            main.loop = false;
            main.startLifetime = 0.35f;
            main.startSpeed = 1.6f;
            main.startSize = 0.02f;
            main.startColor = new Color(1f, 0.80f, 0.42f);
            main.gravityModifier = 0.6f;
            main.playOnAwake = false;
            var emission = _sparks.emission;
            emission.enabled = false;
            var shape = _sparks.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.02f;
            var renderer = sparkObj.GetComponent<ParticleSystemRenderer>();
            renderer.material = new Material(Shader.Find("Sprites/Default"));
            renderer.material.color = new Color(1f, 0.80f, 0.42f);
            var sparkTex = Resources.Load<Texture2D>("Textures/premium_spark_particle");
            if (sparkTex != null) renderer.material.mainTexture = sparkTex;
        }

        // ---------------- synthesized sounds (no audio files needed) ----------------

        private void BuildAudio()
        {
            _audio = gameObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
            string cat = WeaponCatalog.Equipped.Category;
            string shot = cat == "pistol" ? "premium_gunshot_pistol"
                        : cat == "shotgun" ? "premium_gunshot_shotgun"
                        : (WeaponCatalog.Equipped.Id.Contains("sniper") ||
                           WeaponCatalog.Equipped.Id.Contains("dmr"))
                          ? "premium_gunshot_sniper" : "premium_gunshot_rifle";
            _shotClip = ModelUtil.LoadClip(shot, null)
                     ?? ModelUtil.LoadClip("gun_shot", MakeGunshotClip);
            _gunClip = _shotClip;
            _hitClip = ModelUtil.LoadClip("premium_hit_marker", null)
                    ?? ModelUtil.LoadClip("hit_marker", null);
            _reloadClip = ModelUtil.LoadClip("premium_reload", null)
                       ?? ModelUtil.LoadClip("reload", MakeReloadClip);
            _emptyClip = ModelUtil.LoadClip("premium_dry_fire", null)
                      ?? ModelUtil.LoadClip("empty_click", MakeClickClip);
        }

        private static AudioClip MakeGunshotClip()
        {
            const int rate = 44100;
            int n = (int)(rate * 0.22f);
            float[] data = new float[n];
            var rng = new System.Random(7);
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                float env = Mathf.Exp(-t * 30f);
                float crack = (float)(rng.NextDouble() * 2.0 - 1.0) * Mathf.Exp(-t * 140f);
                float boom = Mathf.Sin(2f * Mathf.PI * 68f * t) * Mathf.Exp(-t * 22f);
                data[i] = Mathf.Clamp(crack * 0.9f + boom * 0.8f, -1f, 1f) * env;
            }
            var clip = AudioClip.Create("Gunshot", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip MakeReloadClip()
        {
            const int rate = 44100;
            int n = (int)(rate * 0.9f);
            float[] data = new float[n];
            var rng = new System.Random(11);
            float[] clicks = { 0.05f, 0.38f, 0.72f };
            foreach (float start in clicks)
            {
                int s = (int)(start * rate);
                for (int i = 0; i < rate * 0.07f && s + i < n; i++)
                {
                    float t = (float)i / rate;
                    data[s + i] += (float)(rng.NextDouble() * 2.0 - 1.0) *
                                   Mathf.Exp(-t * 70f) * 0.55f;
                }
            }
            var clip = AudioClip.Create("Reload", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip MakeClickClip()
        {
            const int rate = 44100;
            int n = (int)(rate * 0.08f);
            float[] data = new float[n];
            var rng = new System.Random(3);
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                data[i] = (float)(rng.NextDouble() * 2.0 - 1.0) * Mathf.Exp(-t * 120f) * 0.5f;
            }
            var clip = AudioClip.Create("EmptyClick", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        // ---------------- gameplay ----------------

        private void OnFire()
        {
            _recoil = Mathf.Min(1f, _recoil + (PlayerPrefs.GetInt("of_shake",1)==1 ? 0.85f : 0.35f)
                * WeaponCatalog.RecoilFactor(WeaponCatalog.Equipped)); // v22 grip
            _flashTimer = 0.055f;
            _flashStar.SetActive(PlayerPrefs.GetInt("of_muzzle",1)==1 && PlayerPrefs.GetInt("of_reduce_flash",0)!=1);
            _flashStar.transform.localEulerAngles = new Vector3(0, 0, Random.Range(0f, 360f));
            float s = Random.Range(0.85f, 1.25f);
            bool supp = WeaponCatalog.Suppressed(WeaponCatalog.Equipped);
            _flashStar.transform.localScale = Vector3.one * s * (supp ? 0.35f : 1f);
            _flashLight.intensity = PlayerPrefs.GetInt("of_muzzle",1)==1
                ? (supp ? 0.7f : 2.6f) : 0f; // v22 suppressor

            // Real bullet projectile: flies from muzzle to the crosshair
            // hit point; blood/spark effect + hit sound on arrival, so
            // sight and sound match the impact.
            if (_cam != null)
            {
                Ray ray = _cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
                float range = Mathf.Max(30f, WeaponCatalog.Equipped.RangeMeters);
                Vector3 target = _cam.transform.position + _cam.transform.forward * range;
                bool droneHit = false, personHit = false;
                if (Physics.Raycast(ray, out RaycastHit hit, range))
                {
                    target = hit.point;
                    droneHit = hit.collider.GetComponent<DroneController>() != null;
                    personHit = !droneHit && RealPersonDetector.Instance != null &&
                        RealPersonDetector.Instance.CrosshairOnPerson;
                }
                if (!droneHit && !personHit && RealPersonDetector.Instance != null &&
                    RealPersonDetector.Instance.CrosshairOnPerson)
                {
                    personHit = true;
                    target = _cam.transform.position + _cam.transform.forward * 6f;
                }
                SpawnProjectile(target, droneHit, personHit);
                EjectCasing();
            }

            // Real gunshot sound only (no laser layer).
            bool supp2 = WeaponCatalog.Suppressed(WeaponCatalog.Equipped);
            _audio.pitch = Random.Range(0.94f, 1.06f) * (supp2 ? 0.72f : 1f);
            _audio.PlayOneShot(_shotClip, supp2 ? 0.42f : 0.95f); // v22 quieter
            if (SystemInfo.supportsVibration && PlayerPrefs.GetInt("of_vibration",1)==1) Handheld.Vibrate();
        }


        private GameObject GetPooled(
            System.Collections.Generic.Stack<GameObject> pool,
            PrimitiveType type, string name)
        {
            while (pool.Count > 0)
            {
                var g = pool.Pop();
                if (g != null) { g.SetActive(true); return g; }
            }
            var go = GameObject.CreatePrimitive(type);
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.name = name;
            return go;
        }

        private void SpawnProjectile(Vector3 target, bool droneHit, bool personHit = false)
        {
            if (_projectiles.Count > 28) return; // smooth on Tecno
            try
            {
                var go = GetPooled(_bulletPool, PrimitiveType.Capsule, "Bullet");
                go.transform.position = _muzzle.position;
                go.transform.localScale = new Vector3(0.014f, 0.045f, 0.014f);
                go.transform.rotation = Quaternion.LookRotation(
                    (target - _muzzle.position).normalized) *
                    Quaternion.Euler(90f, 0f, 0f);
                if (_bulletMat == null)
                {
                    _bulletMat = new Material(Shader.Find("Standard"));
                    _bulletMat.color = new Color(0.72f, 0.45f, 0.18f);
                    _bulletMat.SetFloat("_Metallic", 0.9f);
                    _bulletMat.SetFloat("_Glossiness", 0.75f);
                    _trailMat = new Material(Shader.Find("Sprites/Default"));
                }
                go.GetComponent<Renderer>().sharedMaterial = _bulletMat;
                var trail = go.GetComponent<TrailRenderer>();
                if (trail == null) trail = go.AddComponent<TrailRenderer>();
                trail.Clear();
                trail.time = PlayerPrefs.GetInt("of_effects",1)==1 ? 0.14f : 0.07f;
                trail.startWidth = 0.008f;
                trail.endWidth = 0.001f;
                trail.sharedMaterial = _trailMat;
                trail.startColor = new Color(1f, 0.82f, 0.55f, 0.55f);
                trail.endColor = new Color(1f, 0.70f, 0.35f, 0f);
                _projectiles.Add(new Projectile
                {
                    body = go.transform, target = target,
                    droneHit = droneHit, personHit = personHit, life = 2.5f
                });
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[OpenFight] Projectile skipped: " + e.Message);
            }
        }

        private void EjectCasing()
        {
            try
            {
                var go = GetPooled(_casingPool, PrimitiveType.Cylinder, "Casing");
                go.layer = GunLayer;
                go.transform.position = _muzzle.position +
                    _gunRoot.right * 0.05f + Vector3.up * 0.03f;
                go.transform.localScale = new Vector3(0.012f, 0.02f, 0.012f);
                if (_casingMat == null)
                {
                    _casingMat = new Material(Shader.Find("Standard"));
                    _casingMat.color = new Color(0.80f, 0.62f, 0.25f);
                    _casingMat.SetFloat("_Metallic", 0.9f);
                    _casingMat.SetFloat("_Glossiness", 0.8f);
                }
                go.GetComponent<Renderer>().sharedMaterial = _casingMat;
                StartCoroutine(CasingFall(go.transform));
            }
            catch { /* casing is cosmetic */ }
        }

        private IEnumerator CasingFall(Transform t)
        {
            Vector3 vel = _gunRoot.right * 0.7f + Vector3.up * 1.1f;
            float life = 0.7f;
            while (t != null && life > 0f)
            {
                float dt = Time.deltaTime; life -= dt;
                vel += Vector3.down * 5.5f * dt;
                t.position += vel * dt;
                t.Rotate(540f * dt, 320f * dt, 0f);
                yield return null;
            }
            if (t != null)
            {
                t.gameObject.SetActive(false);
                if (_casingPool.Count < 24) _casingPool.Push(t.gameObject);
                else Destroy(t.gameObject);
            }
        }

        private void UpdateProjectiles(float dt)
        {
            const float speed = 95f; // v15 long-range real bullet
            for (int i = _projectiles.Count - 1; i >= 0; i--)
            {
                var pr = _projectiles[i];
                if (pr.body == null) { _projectiles.RemoveAt(i); continue; }
                pr.life -= dt;
                Vector3 pos = pr.body.position;
                Vector3 next = Vector3.MoveTowards(pos, pr.target, speed * dt);
                pr.body.position = next;
                if (Vector3.Distance(next, pr.target) < 0.05f || pr.life <= 0f)
                {
                    if (pr.personHit)
                    {
                        HitEffects.SpawnPersonHit(pr.target, 1.15f);
                        if (_hitClip != null) _audio.PlayOneShot(_hitClip, 0.8f);
                    }
                    else if (pr.droneHit)
                    {
                        // Machine: metal sparks + smoke, NEVER blood.
                        HitEffects.SpawnDroneHit(pr.target, 1.15f);
                        if (_hitClip != null) _audio.PlayOneShot(_hitClip, 0.8f);
                    }
                    else
                    {
                        HitEffects.SpawnSparks(pr.target, 0.7f);
                    }
                    pr.body.gameObject.SetActive(false);
                    if (_bulletPool.Count < 32) _bulletPool.Push(pr.body.gameObject);
                    else Destroy(pr.body.gameObject);
                    _projectiles.RemoveAt(i);
                }
            }
        }

        private void OnReload()
        {
            if (_reloading) return;
            StartCoroutine(ReloadAnim());
        }

        private IEnumerator ReloadAnim()
        {
            _reloading = true;
            _audio.pitch = 1f;
            _audio.PlayOneShot(_reloadClip, 0.8f);
            Vector3 start = _magazine.localPosition;
            // Cell drops out, pauses, slaps back in.
            yield return SlideMagazine(start, start + new Vector3(0, -0.16f, -0.02f), 0.32f);
            yield return new WaitForSeconds(0.28f);
            yield return SlideMagazine(_magazine.localPosition, start, 0.22f);
            _reloading = false;
        }

        private IEnumerator SlideMagazine(Vector3 from, Vector3 to, float seconds)
        {
            float t = 0f;
            while (t < seconds)
            {
                t += Time.deltaTime;
                _magazine.localPosition = Vector3.Lerp(from, to, Mathf.SmoothStep(0f, 1f, t / seconds));
                yield return null;
            }
            _magazine.localPosition = to;
        }

        private void Update()
        {
            UpdateProjectiles(Time.deltaTime);
            float dt = Time.deltaTime;
            bool aiming = _hud != null && _hud.IsAiming;
            _aimBlend = Mathf.MoveTowards(_aimBlend, aiming ? 1f : 0f, dt * 6f);
            float aimEase = Mathf.SmoothStep(0f, 1f, _aimBlend);

            // Sway from gyroscope turn rate (falls back to gentle idle drift).
            Vector2 targetSway = Vector2.zero;
            if (SystemInfo.supportsGyroscope)
            {
                Vector3 rate = Input.gyro.rotationRate;
                targetSway = new Vector2(
                    Mathf.Clamp(-rate.y * 0.03f, -0.07f, 0.07f),
                    Mathf.Clamp(rate.x * 0.025f, -0.06f, 0.06f));
            }
            _sway = Vector2.Lerp(_sway, targetSway, dt * 7f);

            // Idle breathing bob (smaller while aiming).
            _bobTime += dt * 1.7f;
            float bobAmp = Mathf.Lerp(0.006f, 0.0015f, aimEase);
            Vector3 bob = new Vector3(
                Mathf.Sin(_bobTime) * bobAmp,
                Mathf.Sin(_bobTime * 2f) * bobAmp * 0.7f, 0f);

            // Recoil recovery.
            _recoil = Mathf.Max(0f, _recoil - dt * 7f);
            float kick = _recoil * _recoil;

            Vector3 basePos = Vector3.Lerp(_hipPos, _aimPos, aimEase);
            _gunRoot.localPosition = basePos + bob +
                new Vector3(_sway.x, _sway.y, -kick * 0.045f);
            Quaternion baseRot = Quaternion.Slerp(_hipRot, _aimRot, aimEase);
            _gunRoot.localRotation = baseRot * Quaternion.Euler(
                -kick * 5.5f + _sway.y * 60f, _sway.x * 70f, kick * 1.2f);

            if (_viewCam != null)
                _viewCam.fieldOfView = Mathf.Lerp(55f,
                    WeaponCatalog.AimFov(WeaponCatalog.Equipped), aimEase); // v22 optic

            if (_flashTimer > 0f)
            {
                _flashTimer -= dt;
                if (_flashTimer <= 0f)
                {
                    _flashStar.SetActive(false);
                    _flashLight.intensity = 0f;
                }
            }
        }
    }
}
