using UnityEngine;

namespace OpenFight
{
    /// <summary>
    /// v14 hit rules: BLOOD only when a PERSON is hit/killed.
    /// Drones/machines: orange-white metal sparks + smoke, never blood.
    /// </summary>
    public static class HitEffects
    {
        public static void SpawnBlood(Vector3 position, float scale = 1f)
        {
            if (PlayerPrefs.GetInt("of_blood", 1) != 1) return;
            if (PlayerPrefs.GetInt("of_effects", 1) == 0) scale *= 0.55f;
            Burst(position, new Color(0.75f, 0.02f, 0.02f, 1f),
                  new Color(0.45f, 0.0f, 0.0f, 0.9f),
                  26, 1.5f * scale, 0.045f * scale, 1.4f, 0.55f);
            // Fine mist
            Burst(position, new Color(0.85f, 0.05f, 0.05f, 0.55f),
                  new Color(0.6f, 0.0f, 0.0f, 0.0f),
                  14, 0.7f * scale, 0.09f * scale, 0.5f, 0.4f);
        }

        public static void SpawnSparks(Vector3 position, float scale = 1f)
        {
            if (PlayerPrefs.GetInt("of_effects", 1) == 0) scale *= 0.55f;
            // Hot metal sparks (orange/white), like a bullet hitting a machine.
            Burst(position, new Color(1f, 0.85f, 0.45f, 1f),
                  new Color(1f, 0.38f, 0.05f, 0f),
                  22, 2.6f * scale, 0.022f * scale, 1.1f, 0.4f);
            // Grey smoke puff
            Burst(position, new Color(0.45f, 0.45f, 0.48f, 0.5f),
                  new Color(0.25f, 0.25f, 0.28f, 0f),
                  8, 0.55f * scale, 0.09f * scale, -0.25f, 0.7f);
        }

        /// <summary>Drone/machine hit: sparks + smoke. NEVER blood.</summary>
        public static void SpawnDroneHit(Vector3 position, float scale = 1f)
            => SpawnSparks(position, scale);

        /// <summary>Person hit/kill ONLY: blood. Call from person detection.</summary>
        public static void SpawnPersonHit(Vector3 position, float scale = 1f)
            => SpawnBlood(position, scale);

        private static void Burst(Vector3 position, Color start, Color end,
            int count, float speed, float size, float gravity, float life)
        {
            try
            {
                var go = new GameObject("HitBurst");
                go.transform.position = position;
                var ps = go.AddComponent<ParticleSystem>();
                var main = ps.main;
                main.duration = 0.12f;
                main.loop = false;
                main.startLifetime = life;
                main.startSpeed = speed;
                main.startSize = size;
                main.startColor = start;
                main.gravityModifier = gravity;
                main.playOnAwake = false;
                main.maxParticles = 64;
                var emission = ps.emission;
                emission.enabled = false;
                var shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.05f;
                var col = ps.colorOverLifetime;
                col.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] { new GradientColorKey(start, 0f), new GradientColorKey(end, 1f) },
                    new[] { new GradientAlphaKey(start.a, 0f), new GradientAlphaKey(end.a, 1f) });
                col.color = grad;
                var renderer = go.GetComponent<ParticleSystemRenderer>();
                renderer.material = new Material(Shader.Find("Sprites/Default"));
                renderer.material.color = Color.white;
                // premium spark/smoke sprite (blood bursts keep plain discs)
                bool blood = start.r > 0.6f && start.g < 0.1f;
                bool smoke = !blood && System.Math.Abs(start.r - start.g) < 0.05f;
                var ptex = Resources.Load<Texture2D>(blood
                    ? "Textures/premium_blood_splat"
                    : smoke ? "Textures/premium_smoke_puff"
                            : "Textures/premium_spark_particle");
                if (ptex != null) renderer.material.mainTexture = ptex;
                ps.Emit(count);
                Object.Destroy(go, life + 0.3f);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[OpenFight] HitEffect skipped: " + e.Message);
            }
        }
    }
}
