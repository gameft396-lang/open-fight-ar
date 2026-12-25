using System.Collections.Generic;
using UnityEngine;

namespace OpenFight
{
    /// <summary>
    /// Loads Blender/Kenney FBX models from Resources, orients them by named
    /// parts (robust to FBX axis conversion), normalizes size, boosts glow
    /// materials, and combines meshes per-material so a 269-part model
    /// becomes a handful of draw calls (Mali-G57 friendly, crash/FPS safe).
    /// </summary>
    public static class ModelUtil
    {
        public static Transform FindDeep(Transform root, string namePart)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name.IndexOf(namePart, System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return t;
            return null;
        }

        public static Bounds WorldBounds(GameObject go)
        {
            var renderers = go.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return new Bounds(go.transform.position, Vector3.one);
            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
            return b;
        }

        /// <summary>
        /// Instantiate model under parent. The vector fromPart->toPart is
        /// rotated to point along +Z (or -Z when flip), scaled so that
        /// distance becomes targetLength, and centred on the parent origin
        /// (plus centreOffset). Returns wrapper transform or null.
        /// </summary>
        public static Transform LoadOriented(string resourcePath, Transform parent,
            string fromPart, string toPart, float targetLength, bool flip,
            Vector3 centreOffset, string[] keepSeparatePrefixes = null, float targetBounds = 0f)
        {
            var prefab = Resources.Load<GameObject>(resourcePath);
            if (prefab == null) { Debug.LogWarning("[OpenFight] Model missing: " + resourcePath); return null; }

            var wrapper = new GameObject("Model_" + prefab.name);
            wrapper.transform.SetParent(parent, false);
            GameObject model = Object.Instantiate(prefab, wrapper.transform, false);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one;

            Transform from = FindDeep(model.transform, fromPart);
            Transform to = FindDeep(model.transform, toPart);
            Vector3 dir = (from != null && to != null)
                ? to.position - from.position
                : Vector3.forward;
            float len = dir.magnitude;
            if (len < 0.001f) { dir = Vector3.forward; len = 1f; }

            // Rotate in wrapper space: model is child of wrapper at identity,
            // so world dir == wrapper-local dir.
            Quaternion rot = Quaternion.FromToRotation(dir.normalized,
                flip ? Vector3.back : Vector3.forward);
            model.transform.localRotation = rot;
            float scale = targetLength / len;
            model.transform.localScale = Vector3.one * scale;

            // Centre bounds on wrapper origin.
            Bounds b = WorldBounds(model);
            Vector3 centreLocal = wrapper.transform.InverseTransformPoint(b.center);
            model.transform.localPosition -= centreLocal;
            model.transform.localPosition += centreOffset;

            if (targetBounds > 0f)
            {
                Bounds bb = WorldBounds(model);
                float maxDim = Mathf.Max(bb.size.x, bb.size.y, bb.size.z);
                if (maxDim > 0.001f)
                {
                    model.transform.localScale *= targetBounds / maxDim;
                    Bounds b2 = WorldBounds(model);
                    model.transform.localPosition -=
                        wrapper.transform.InverseTransformPoint(b2.center);
                    model.transform.localPosition += centreOffset;
                }
            }
            PolishMaterials(model);
            CombineByMaterial(model, keepSeparatePrefixes);
            Debug.Log("[OpenFight] Model loaded " + resourcePath +
                      " parts->combined, bounds=" + WorldBounds(wrapper).size);
            return wrapper.transform;
        }

        private static void PolishMaterials(GameObject model)
        {
            Texture2D gunTex = Resources.Load<Texture2D>("Textures/gun_texture_diffuse");
            var seen = new HashSet<Material>();
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || !seen.Add(m)) continue;
                    string n = m.name.ToLowerInvariant();
                    bool glow = n.Contains("glow") || n.Contains("energy") ||
                                n.Contains("emerald") || n.Contains("cyan") ||
                                n.Contains("eye") || n.Contains("lens") ||
                                n.Contains("led") || n.Contains("reticle");
                    if (glow && m.HasProperty("_EmissionColor"))
                    {
                        m.EnableKeyword("_EMISSION");
                        Color c = m.HasProperty("_Color") ? m.color : Color.green;
                        if (c.maxColorComponent < 0.15f) c = new Color(0.05f, 0.95f, 0.55f);
                        m.SetColor("_EmissionColor", c * 2.2f);
                    }
                    if (gunTex != null && (n.Contains("receiver") || n.Contains("body")) &&
                        m.HasProperty("_MainTex") && m.mainTexture == null)
                        m.mainTexture = gunTex;
                }
            }
        }

        /// <summary>Combine static meshes grouped by material. Objects whose
        /// name starts with a keepSeparate prefix (e.g. Prop) stay separate
        /// so they can spin. Originals are destroyed after combining.</summary>
        public static void CombineByMaterial(GameObject model, string[] keepSeparatePrefixes)
        {
            try
            {
                var groups = new Dictionary<Material, List<CombineInstance>>();
                var originals = new List<GameObject>();
                Matrix4x4 rootInv = model.transform.worldToLocalMatrix;
                foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null) continue;
                    bool keep = false;
                    if (keepSeparatePrefixes != null)
                        foreach (var p in keepSeparatePrefixes)
                            if (mf.name.StartsWith(p, System.StringComparison.OrdinalIgnoreCase))
                                keep = true;
                    if (keep) continue;
                    var mr = mf.GetComponent<MeshRenderer>();
                    if (mr == null) continue;
                    for (int sub = 0; sub < mf.sharedMesh.subMeshCount; sub++)
                    {
                        Material mat = sub < mr.sharedMaterials.Length
                            ? mr.sharedMaterials[sub] : mr.sharedMaterial;
                        if (mat == null) continue;
                        if (!groups.TryGetValue(mat, out var list))
                            groups[mat] = list = new List<CombineInstance>();
                        list.Add(new CombineInstance
                        {
                            mesh = mf.sharedMesh,
                            subMeshIndex = sub,
                            transform = rootInv * mf.transform.localToWorldMatrix
                        });
                    }
                    originals.Add(mf.gameObject);
                }
                foreach (var kv in groups)
                {
                    var mesh = new Mesh { name = "Combined_" + kv.Key.name };
                    mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                    mesh.CombineMeshes(kv.Value.ToArray(), true, true);
                    var go = new GameObject("Combined_" + kv.Key.name);
                    go.transform.SetParent(model.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    go.AddComponent<MeshRenderer>().sharedMaterial = kv.Key;
                }
                foreach (var o in originals) Object.Destroy(o);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[OpenFight] Mesh combine skipped: " + e.Message);
            }
        }

        public static AudioClip LoadClip(string name, System.Func<AudioClip> fallback)
        {
            var clip = Resources.Load<AudioClip>("Audio/" + name);
            if (clip != null) return clip;
            return fallback != null ? fallback() : null;
        }
    }
}
