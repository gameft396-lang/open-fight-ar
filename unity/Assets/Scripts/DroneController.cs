using System;
using UnityEngine;

namespace OpenFight
{
    /// <summary>
    /// v14: realistic quadcopter (matte dark grey/black carbon, camera
    /// gimbal, rotor guards, small nav lights — no silver dome, no neon
    /// ring). Blender v14 drone is the design reference; code build
    /// guarantees visibility on phone (FBX invisible in v7).
    /// Hovers/ strafes in front of the camera, spins rotors, glows red eye,
    /// shows HP bar, flashes on hit, explodes into sparks on death, and
    /// periodically shoots the player (damage via callback).
    /// </summary>
    public class DroneController : MonoBehaviour
    {
        private static int _spawnCounter;
        public int maxHealth = 100;
        public int scoreValue = 150;
        public int playerDamage = 12;          // per drone shot
        public float shootInterval = 2.6f;
        public float moveSpeed = 0.55f;
        public bool isBoss;

        public event Action<DroneController> OnKilled;
        public event Action<int> OnShootPlayer; // damage amount

        public int Health { get; private set; }
        public bool IsDead { get; private set; }

        private Transform _body;
        private Transform[] _rotors;
        private Renderer _eyeRenderer;
        private Material _eyeMat;
        private Transform _hpBarFill;
        private GameObject _hpBarRoot;
        private Camera _cam;
        private Vector3 _anchor;       // hover centre (world)
        private float _phase;          // strafe/bob phase
        private float _shootTimer;
        private float _hitFlash;
        private float _spawnT;         // 0..1 scale-in
        private ParticleSystem _explosion;
        private AudioSource _audio;
        private AudioClip _hitClip, _explodeClip, _shootClip;

        private static readonly Color Emerald = new Color(0.05f, 0.95f, 0.55f);
        private static readonly Color Cyan = new Color(0.1f, 0.85f, 1f);
        private static readonly Color Danger = new Color(1f, 0.22f, 0.18f);

        public void Init(Camera cam, Vector3 anchor, int health, float scale, bool boss, int droneKind = 0)
        {
            _cam = cam;
            _anchor = anchor;
            maxHealth = health;
            Health = health;
            isBoss = boss;
            transform.position = anchor;
            transform.localScale = Vector3.one * 0.01f;
            _targetScale = scale;
            _phase = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            _shootTimer = shootInterval * UnityEngine.Random.Range(0.7f, 1.3f);
            _droneKind = droneKind;
            // Model was built in Awake before kind known: rebuild if mismatch
            if (_builtKind != droneKind && _body != null)
            {
                // BLACK SCREEN ROOT CAUSE: model centring uses
                // InverseTransformPoint; at spawn scale 0.01 the offset
                // became 100x and a giant model part covered the camera.
                transform.localScale = Vector3.one;
                DestroyImmediate(_body.gameObject); BuildModel();
                transform.localScale = Vector3.one * 0.01f;
            }
        }
        private int _droneKind;
        private int _builtKind = -1;

        private float _targetScale = 1f;

        private void Awake()
        {
            BuildModel();
            BuildEffects();
            BuildAudio();
            // Sphere collider for centre-ray hit tests.
            var col = gameObject.AddComponent<SphereCollider>();
            col.radius = 0.42f;
            col.center = Vector3.zero;
        }

        // ---------------- model ----------------

        private static Material Mat(Color color, float metallic, float smoothness, Color? emission = null)
        {
            var m = new Material(Shader.Find("Standard"));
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
            m.color = Color.Lerp(m.color, Color.white, 0.5f);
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

        private void BuildModel()
        {
            _body = new GameObject("DroneBody").transform;
            _body.SetParent(transform, false);
            // v8: FBX drone invisible on phone (v7) — proven code drone.
            if (TryBuildPremiumDrone()) return;

            Material shell = Mat(new Color(0.10f, 0.105f, 0.115f), 0.45f, 0.45f); // matte dark grey
            Material shell2 = Mat(new Color(0.19f, 0.20f, 0.215f), 0.5f, 0.5f);
            Material accent = Mat(new Color(0.05f, 0.05f, 0.055f), 0.3f, 0.35f); // carbon black
            // premium armour/carbon albedo (tint lifted, texture multiplies)
            ApplyTex(shell, "Textures/premium_drone_armor", 1.5f);
            ApplyTex(accent, "Textures/premium_of_carbon_weave", 3f);
            Material cyanGlow = Mat(new Color(0.04f, 0.07f, 0.10f), 0.7f, 0.85f); // camera glass
            _eyeMat = Mat(new Color(0.25f, 0.03f, 0.03f), 0.2f, 0.4f, Danger * 2.4f);

            // Central armoured hull (flattened sphere) + top dome + belly gun
            Part(_body, PrimitiveType.Cube, "Hull", Vector3.zero,
                new Vector3(0.50f, 0.20f, 0.62f), Vector3.zero, shell);
            Part(_body, PrimitiveType.Cube, "TopPlate", new Vector3(0, 0.12f, -0.02f),
                new Vector3(0.38f, 0.06f, 0.46f), Vector3.zero, accent);
            Part(_body, PrimitiveType.Cube, "Battery", new Vector3(0, -0.02f, 0.24f),
                new Vector3(0.30f, 0.14f, 0.18f), Vector3.zero, shell2);
            // Landing legs
            Part(_body, PrimitiveType.Cylinder, "LegL", new Vector3(-0.18f, -0.24f, -0.12f),
                new Vector3(0.03f, 0.16f, 0.03f), Vector3.zero, accent);
            Part(_body, PrimitiveType.Cylinder, "LegR", new Vector3(0.18f, -0.24f, -0.12f),
                new Vector3(0.03f, 0.16f, 0.03f), Vector3.zero, accent);
            Part(_body, PrimitiveType.Cube, "SkidL", new Vector3(-0.18f, -0.32f, -0.05f),
                new Vector3(0.04f, 0.025f, 0.34f), Vector3.zero, accent);
            Part(_body, PrimitiveType.Cube, "SkidR", new Vector3(0.18f, -0.32f, -0.05f),
                new Vector3(0.04f, 0.025f, 0.34f), Vector3.zero, accent);
            Part(_body, PrimitiveType.Cylinder, "BellyGun", new Vector3(0, -0.20f, 0.05f),
                new Vector3(0.09f, 0.12f, 0.09f), Vector3.zero, shell2);
            Part(_body, PrimitiveType.Cylinder, "GunTip", new Vector3(0, -0.30f, 0.05f),
                new Vector3(0.035f, 0.06f, 0.035f), Vector3.zero, _eyeMat);
            // Glowing ring around hull
            Part(_body, PrimitiveType.Cube, "Seam", new Vector3(0, -0.06f, 0),
                new Vector3(0.515f, 0.02f, 0.635f), Vector3.zero, accent);
            // Front eye (faces player = -Z toward camera when spawned facing cam)
            var eye = Part(_body, PrimitiveType.Sphere, "Eye", new Vector3(0, 0.02f, -0.27f),
                Vector3.one * 0.13f, Vector3.zero, _eyeMat);
            _eyeRenderer = eye.GetComponent<Renderer>();
            Part(_body, PrimitiveType.Sphere, "EyeCore", new Vector3(0, 0.02f, -0.33f),
                Vector3.one * 0.05f, Vector3.zero,
                Mat(new Color(0.06f,0.10f,0.16f), 0.8f, 0.9f, new Color(0.2f,0.4f,0.7f)*0.7f));
            // Side sensor pods
            Part(_body, PrimitiveType.Sphere, "PodL", new Vector3(-0.30f, -0.04f, -0.10f),
                Vector3.one * 0.13f, Vector3.zero, shell2);
            Part(_body, PrimitiveType.Sphere, "PodR", new Vector3(0.30f, -0.04f, -0.10f),
                Vector3.one * 0.13f, Vector3.zero, shell2);
            Part(_body, PrimitiveType.Sphere, "PodGlowL", new Vector3(-0.30f, -0.04f, -0.19f),
                Vector3.one * 0.05f, Vector3.zero, cyanGlow);
            Part(_body, PrimitiveType.Sphere, "PodGlowR", new Vector3(0.30f, -0.04f, -0.19f),
                Vector3.one * 0.05f, Vector3.zero, cyanGlow);
            // Antenna + tail fin
            Part(_body, PrimitiveType.Cylinder, "Antenna", new Vector3(0.10f, 0.30f, 0.16f),
                new Vector3(0.015f, 0.16f, 0.015f), new Vector3(-18f, 0, -12f), shell2);
            Part(_body, PrimitiveType.Sphere, "AntennaTip", new Vector3(0.135f, 0.45f, 0.21f),
                Vector3.one * 0.035f, Vector3.zero, _eyeMat);
            Part(_body, PrimitiveType.Cube, "TailFin", new Vector3(0, 0.10f, 0.30f),
                new Vector3(0.02f, 0.20f, 0.14f), new Vector3(-14f, 0, 0), shell2);

            // 4 arms + motor pods + spinning rotors (X layout)
            _rotors = new Transform[4];
            Vector2[] corners = { new Vector2(-1, -1), new Vector2(1, -1),
                                  new Vector2(-1, 1), new Vector2(1, 1) };
            for (int i = 0; i < 4; i++)
            {
                float x = corners[i].x * 0.42f;
                float z = corners[i].y * 0.42f;
                float yaw = Mathf.Atan2(x, z) * Mathf.Rad2Deg;
                Part(_body, PrimitiveType.Cube, "Arm" + i,
                    new Vector3(x * 0.55f, 0.06f, z * 0.55f),
                    new Vector3(0.07f, 0.045f, 0.52f), new Vector3(0, yaw, 0), shell);
                Part(_body, PrimitiveType.Cylinder, "Motor" + i,
                    new Vector3(x, 0.09f, z),
                    new Vector3(0.11f, 0.07f, 0.11f), Vector3.zero, shell2);
                // Small navigation light: red left, green right (real drone)
                Material nav = Mat(new Color(0.2f, 0.02f, 0.02f), 0.1f, 0.4f,
                    (x < 0 ? new Color(1f, 0.08f, 0.05f) : new Color(0.1f, 1f, 0.25f)) * 1.8f);
                Part(_body, PrimitiveType.Sphere, "NavLight" + i,
                    new Vector3(x, 0.02f, z),
                    Vector3.one * 0.035f, Vector3.zero, nav);
                // Rotor guard posts (open ring look, no solid disc)
                for (int g = 0; g < 4; g++)
                {
                    float a = g * Mathf.PI * 0.5f + 0.4f;
                    Part(_body, PrimitiveType.Cube, "GuardPost" + i + "_" + g,
                        new Vector3(x + Mathf.Cos(a) * 0.27f, 0.13f, z + Mathf.Sin(a) * 0.27f),
                        new Vector3(0.02f, 0.07f, 0.02f), Vector3.zero, accent);
                }

                var rotor = new GameObject("Rotor" + i).transform;
                rotor.SetParent(_body, false);
                rotor.localPosition = new Vector3(x, 0.155f, z);
                Material blade = Mat(new Color(0.05f, 0.05f, 0.06f, 0.85f), 0.4f, 0.6f);
                Part(rotor, PrimitiveType.Cube, "BladeA", Vector3.zero,
                    new Vector3(0.52f, 0.008f, 0.055f), Vector3.zero, blade);
                Part(rotor, PrimitiveType.Cube, "BladeB", Vector3.zero,
                    new Vector3(0.055f, 0.008f, 0.52f), Vector3.zero, blade);
                Part(rotor, PrimitiveType.Sphere, "Hub", Vector3.zero,
                    Vector3.one * 0.05f, Vector3.zero, shell2);
                _rotors[i] = rotor;
            }

            BuildHpBar();
        }

        private void BuildHpBar()
        {
            // HP bar (billboarded in Update): dark bg + emerald fill
            _hpBarRoot = new GameObject("HpBar");
            _hpBarRoot.transform.SetParent(transform, false);
            _hpBarRoot.transform.localPosition = new Vector3(0, 0.55f, 0);
            var bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            var bgCol = bg.GetComponent<Collider>(); if (bgCol != null) Destroy(bgCol);
            bg.transform.SetParent(_hpBarRoot.transform, false);
            bg.transform.localScale = new Vector3(0.62f, 0.07f, 1f);
            bg.GetComponent<Renderer>().material =
                new Material(Shader.Find("Sprites/Default")) { color = new Color(0, 0, 0, 0.65f) };
            var fill = GameObject.CreatePrimitive(PrimitiveType.Quad);
            var fillCol = fill.GetComponent<Collider>(); if (fillCol != null) Destroy(fillCol);
            fill.transform.SetParent(_hpBarRoot.transform, false);
            fill.transform.localPosition = new Vector3(0, 0, -0.01f);
            fill.transform.localScale = new Vector3(0.58f, 0.045f, 1f);
            fill.GetComponent<Renderer>().material =
                new Material(Shader.Find("Sprites/Default")) { color = Emerald };
            _hpBarFill = fill.transform;
        }


        private bool TryBuildPremiumDrone()
        {
            try {
                // v20: owner-selected drone only (0 Strike/Mint, 1 Armored)
                _builtKind = _droneKind;
                bool ownerDrone = (_droneKind == 1);
                var prefab = Resources.Load<GameObject>(ownerDrone ? "Models/rebuild_drone_owner" : "Models/rebuild_drone_mint")
                             ?? Resources.Load<GameObject>("Models/premium_drone");
                if (prefab == null) return false;
                var model = Instantiate(prefab, _body, false);
                var b = ModelUtil.WorldBounds(model);
                float maxDim = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                if (maxDim < 0.001f) { Destroy(model); return false; }
                model.transform.localScale *= 1.30f / maxDim; // v21 readable size
                var b2 = ModelUtil.WorldBounds(model);
                model.transform.localPosition -= _body.InverseTransformPoint(b2.center);
                var rotorList = new System.Collections.Generic.List<Transform>();
                foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
                    if (t.name.ToLowerInvariant().Contains("rotor"))
                    {
                        // v21: no rotor discs (looked like black binoculars); model blades spin
                        rotorList.Add(t);
                    }
                // v20 safety: kill any renderer with absurd world bounds
                foreach (var r in model.GetComponentsInChildren<Renderer>(true))
                {
                    Vector3 sz = r.bounds.size;
                    if (Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z)) > 2.2f)
                    { Debug.LogWarning("[OpenFight] Giant drone part disabled: " + r.name + " " + sz); r.enabled = false; }
                }
                // v21: dark realistic tint (was white/toy on phone)
                foreach (var r in model.GetComponentsInChildren<Renderer>(true))
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null || !m.HasProperty("_Color")) continue;
                        string mn2 = m.name.ToLowerInvariant();
                        if (mn2.Contains("eye") || mn2.Contains("lens") || mn2.Contains("light") || mn2.Contains("emiss")) continue;
                        // v22 darker armored + premium armor texture
                        m.color = new Color(0.16f, 0.17f, 0.20f, 1f);
                        if (m.HasProperty("_MainTex"))
                        {
                            var armor = Resources.Load<Texture2D>(
                                "Textures/premium_drone_armor");
                            if (armor != null)
                            {
                                m.SetTexture("_MainTex", armor);
                                m.mainTextureScale = new Vector2(2f, 2f);
                                if(m.HasProperty("_BumpMap")){ m.SetTexture("_BumpMap",armor); m.SetFloat("_BumpScale",0.6f); m.EnableKeyword("_NORMALMAP"); }
                                if(m.HasProperty("_OcclusionMap")) m.SetTexture("_OcclusionMap",armor);
                            }
                            else m.color = new Color(0.045f, 0.05f, 0.06f, 1f);
                        }
                        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.45f);
                        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.35f);
                    }
                _rotors = rotorList.ToArray();
                // v23 LOD: full detail close, culled far (drone gameplay range)
                var lod=model.AddComponent<LODGroup>();
                var rends=model.GetComponentsInChildren<Renderer>(true);
                lod.SetLODs(new[]{ new LOD(0.04f,rends), new LOD(0.0f,new Renderer[0]) });
                lod.RecalculateBounds();
                _eyeMat = Mat(new Color(0.25f,0.03f,0.03f),0.2f,0.4f,Danger*2.4f);
                var anim = model.GetComponentInChildren<Animation>();
                if (anim != null && anim.clip != null) anim.Play();
                BuildHpBar();
                Debug.Log("[OpenFight] Premium FBX drone bounds=" + ModelUtil.WorldBounds(model).size);
                return true;
            } catch (System.Exception e) {
                Debug.LogWarning("[OpenFight] Premium drone fallback: " + e.Message);
                foreach (Transform c in _body) Destroy(c.gameObject);
                return false;
            }
        }
        private bool TryBuildFbxDrone()
        {
            try
            {
                // Eye must face the player (-Z): orient centre->eye to -Z.
                Transform wrapper = ModelUtil.LoadOriented(
                    "Models/OpenFight_Drone_V2", _body,
                    "GimbalBall", "EyeCore", 1f, true,
                    Vector3.zero, new[] { "Prop" }, 0.95f);
                if (wrapper == null) return false;
                var props = new System.Collections.Generic.List<Transform>();
                foreach (Transform t in wrapper.GetComponentsInChildren<Transform>(true))
                    if (t.name.StartsWith("Prop", System.StringComparison.OrdinalIgnoreCase) &&
                        t.GetComponentInChildren<Renderer>() != null)
                        props.Add(t);
                _rotors = props.ToArray();
                _eyeMat = Mat(new Color(0.25f, 0.03f, 0.03f), 0.2f, 0.4f, Danger * 2.4f);
                Transform eye = ModelUtil.FindDeep(wrapper, "EyeCore");
                if (eye != null)
                {
                    var r = eye.GetComponentInChildren<Renderer>();
                    if (r != null) { r.material = _eyeMat; _eyeRenderer = r; }
                }
                BuildHpBar();
                Debug.Log("[OpenFight] Blender V2 drone in game, props=" + _rotors.Length);
                return true;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[OpenFight] V2 drone failed, code drone fallback: " + e.Message);
                foreach (Transform c in _body) Destroy(c.gameObject);
                return false;
            }
        }

        private void BuildEffects()
        {
            var obj = new GameObject("Explosion");
            obj.transform.SetParent(transform, false);
            _explosion = obj.AddComponent<ParticleSystem>();
            var main = _explosion.main;
            main.duration = 0.7f;
            main.loop = false;
            main.startLifetime = 0.7f;
            main.startSpeed = 2.6f;
            main.startSize = 0.05f;
            main.startColor = new Color(1f, 0.62f, 0.22f);
            main.gravityModifier = 0.8f;
            main.playOnAwake = false;
            var emission = _explosion.emission;
            emission.enabled = false;
            var shape = _explosion.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.15f;
            var renderer = obj.GetComponent<ParticleSystemRenderer>();
            renderer.material = new Material(Shader.Find("Sprites/Default"));
            renderer.material.color = new Color(1f, 0.62f, 0.22f);
        }

        private void BuildAudio()
        {
            _audio = gameObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
            _audio.spatialBlend = 0.6f;
            _hitClip = ModelUtil.LoadClip("premium_drone_hit", null)
                    ?? ModelUtil.LoadClip("hit_marker", () => Tone(880f, 520f, 0.09f, 0.5f));
            _explodeClip = ModelUtil.LoadClip("premium_drone_explosion", null)
                    ?? ModelUtil.LoadClip("drone_explosion", () => Noise(0.55f, 0.9f));
            _shootClip = ModelUtil.LoadClip("premium_gunshot_rifle", null)
                    ?? ModelUtil.LoadClip("gun_shot", () => Noise(0.18f, 0.7f));
            // premium hover loop (spatial, quiet)
            var hover = ModelUtil.LoadClip("premium_drone_hover_loop", null)
                     ?? ModelUtil.LoadClip("drone_hum_loop", null);
            if (hover != null)
            {
                var hs = gameObject.AddComponent<AudioSource>();
                hs.clip = hover; hs.loop = true; hs.volume = 0.35f;
                hs.spatialBlend = 0.8f; hs.minDistance = 1f; hs.maxDistance = 14f;
                hs.playOnAwake = false; hs.Play();
            }
        }

        private static AudioClip Tone(float fromHz, float toHz, float seconds, float volume)
        {
            const int rate = 44100;
            int n = (int)(rate * seconds);
            float[] data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                float freq = Mathf.Lerp(fromHz, toHz, t / seconds);
                data[i] = Mathf.Sin(2f * Mathf.PI * freq * t) *
                          Mathf.Exp(-t * 18f) * volume;
            }
            var clip = AudioClip.Create("DroneTone", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip Noise(float seconds, float volume)
        {
            const int rate = 44100;
            int n = (int)(rate * seconds);
            float[] data = new float[n];
            var rng = new System.Random(23);
            float low = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                low = Mathf.Lerp(low, white, 0.12f); // muffled boom
                data[i] = low * Mathf.Exp(-t * 6f) * volume;
            }
            var clip = AudioClip.Create("DroneBoom", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        // ---------------- gameplay ----------------

        public void TakeDamage(int damage)
        {
            if (IsDead) return;
            Health = Mathf.Max(0, Health - damage);
            _hitFlash = 1f;
            UpdateHpBar();
            if (Health <= 0) Die();
            else if (_audio != null) _audio.PlayOneShot(_hitClip, 0.7f);
        }

        private void UpdateHpBar()
        {
            if (_hpBarFill == null) return;
            float frac = maxHealth > 0 ? (float)Health / maxHealth : 0f;
            _hpBarFill.localScale = new Vector3(0.58f * frac, 0.045f, 1f);
            _hpBarFill.localPosition = new Vector3(-0.29f * (1f - frac), 0, -0.01f);
            var mat = _hpBarFill.GetComponent<Renderer>().material;
            mat.color = frac > 0.5f ? Emerald : (frac > 0.25f ? new Color(1f, 0.75f, 0.2f) : Danger);
        }

        private void Die()
        {
            IsDead = true;
            OnKilled?.Invoke(this);
            if (_explosion != null) _explosion.Emit(isBoss ? 90 : 45);
            if (_audio != null) _audio.PlayOneShot(_explodeClip, 1f);
            if (_body != null) _body.gameObject.SetActive(false);
            if (_hpBarRoot != null) _hpBarRoot.SetActive(false);
            var col = GetComponent<Collider>();
            if (col != null) col.enabled = false;
            Destroy(gameObject, 0.9f);
        }

        private void Update()
        {
            if (IsDead) return;
            float dt = Time.deltaTime;

            // Scale-in on spawn
            if (_spawnT < 1f)
            {
                _spawnT = Mathf.Min(1f, _spawnT + dt * 2.2f);
                float s = _targetScale * Mathf.SmoothStep(0f, 1f, _spawnT);
                transform.localScale = Vector3.one * s;
            }

            // Hover: strafe + bob around anchor, slowly drift closer.
            _phase += dt * moveSpeed;
            Vector3 offset = new Vector3(
                Mathf.Sin(_phase) * 0.55f,
                Mathf.Sin(_phase * 1.7f) * 0.22f,
                Mathf.Sin(_phase * 0.6f) * 0.30f);
            transform.position = Vector3.Lerp(transform.position, _anchor + offset, dt * 2.5f);
            if (_cam != null)
            {
                _anchor = Vector3.MoveTowards(_anchor,
                    _cam.transform.position + _cam.transform.forward * 3.2f, dt * 0.05f);
                if (Vector3.Distance(transform.position, _cam.transform.position) < 1.9f)
                    transform.position = _cam.transform.position +
                        (transform.position - _cam.transform.position).normalized * 1.9f;
                // Face the player (eye toward camera), slight banking.
                Vector3 look = _cam.transform.position - transform.position;
                look.y = 0f;
                if (look.sqrMagnitude > 0.001f)
                {
                    Quaternion target = Quaternion.LookRotation(-look.normalized) *
                                        Quaternion.Euler(0, 0, Mathf.Cos(_phase) * 10f);
                    transform.rotation = Quaternion.Slerp(transform.rotation, target, dt * 3f);
                }
                // HP bar billboard
                if (_hpBarRoot != null)
                    _hpBarRoot.transform.rotation = _cam.transform.rotation;
            }

            // Rotors spin (alternating direction)
            if (_rotors != null)
                for (int i = 0; i < _rotors.Length; i++)
                    if (_rotors[i] != null)
                        _rotors[i].Rotate(0f, (i % 2 == 0 ? 1f : -1f) * 2400f * dt, 0f);

            // Eye pulse + hit flash
            _hitFlash = Mathf.Max(0f, _hitFlash - dt * 6f);
            if (_eyeMat != null)
            {
                float pulse = 1.2f + Mathf.Sin(Time.time * 5f) * 0.3f + _hitFlash * 3f;
                _eyeMat.SetColor("_EmissionColor", Danger * pulse);
            }
            if (_body != null)
                _body.localPosition = new Vector3(
                    UnityEngine.Random.Range(-1f, 1f) * _hitFlash * 0.02f,
                    UnityEngine.Random.Range(-1f, 1f) * _hitFlash * 0.02f, 0f);

            // Shoot the player on interval (telegraph: eye brightens first)
            _shootTimer -= dt;
            if (_shootTimer <= 0f)
            {
                _shootTimer = shootInterval * UnityEngine.Random.Range(0.85f, 1.25f);
                if (_audio != null) _audio.PlayOneShot(_shootClip, 0.8f);
                OnShootPlayer?.Invoke(playerDamage);
            }
        }
    }
}
