using System.IO;
using OpenFight;
using UnityEditor;
using UnityEngine;

namespace OpenFight.EditorTools
{
    public static class PreviewScreenshot
    {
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

        private static void Curl(Transform arm, float prox, float mid, float dist, float thumb)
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

        public static GameObject BuildGloves(Transform parent, bool pistol)
        {
            var prefab = Resources.Load<GameObject>("Models/meshy_gloves");
            if (prefab == null) { Debug.LogError("[Preview] gloves prefab null"); return null; }
            var gloves = Object.Instantiate(prefab, parent, false);
            gloves.name = "MeshyGloves";
            var right = FindDeep(gloves.transform, "RightHand");
            var left = FindDeep(gloves.transform, "LeftHand");
            Debug.Log("[Preview] right=" + (right != null) + " left=" + (left != null));
            foreach (Transform c in gloves.transform)
                Debug.Log("[Preview] child " + c.name + " pos=" + c.localPosition + " rot=" + c.localEulerAngles + " scale=" + c.localScale);
            Curl(right, -72f, -58f, -32f, -26f);
            Curl(left, -66f, -55f, -30f, -30f);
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
            return gloves;
        }

        private static GameObject PlaceGun(string path, Transform parent, float target)
        {
            var prefab = Resources.Load<GameObject>(path);
            if (prefab == null) { Debug.LogError("[Preview] gun null " + path); return null; }
            var model = Object.Instantiate(prefab, parent, false);
            var b = ModelUtil.WorldBounds(model);
            float maxDim = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            model.transform.localScale *= target / maxDim;
            var b2 = ModelUtil.WorldBounds(model);
            model.transform.localPosition -= parent.InverseTransformPoint(b2.center);
            model.transform.localPosition += new Vector3(0f, 0.02f, 0.08f);
            if (path.Contains("pistol"))
            {
                foreach (var r in model.GetComponentsInChildren<Renderer>(true))
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null) continue;
                        string mn = m.name.ToLowerInvariant();
                        string prefix = mn.Contains("gunmetal") ? "gunmetal" :
                                        mn.Contains("alloy") ? "alloy_dark" :
                                        mn.Contains("polymer") ? "polymer_black" : null;
                        Debug.Log("[Preview] pistol material " + m.name + " prefix=" + prefix);
                        if (prefix == null) continue;
                        m.color = Color.Lerp(m.color, Color.white, 0.22f);
                        var alb = Resources.Load<Texture2D>("Models/Textures/" + prefix + "_albedo");
                        if (alb != null) m.SetTexture("_MainTex", alb);
                        var nrm = Resources.Load<Texture2D>("Models/Textures/" + prefix + "_normal");
                        if (nrm != null) { m.SetTexture("_BumpMap", nrm); m.EnableKeyword("_NORMALMAP"); }
                        var mg = Resources.Load<Texture2D>("Models/Textures/" + prefix + "_metallic_gloss");
                        if (mg != null)
                        {
                            m.SetTexture("_MetallicGlossMap", mg);
                            m.EnableKeyword("_METALLICGLOSSMAP");
                            m.SetFloat("_Metallic", 1f); m.SetFloat("_Glossiness", 1f);
                        }
                    }
            }
            Debug.Log("[Preview] " + path + " bounds=" + ModelUtil.WorldBounds(model).size +
                      " center=" + ModelUtil.WorldBounds(model).center);
            return model;
        }

        private static void Shot(Camera cam, string file, Vector3 pos, Vector3 look)
        {
            cam.transform.position = pos;
            cam.transform.LookAt(look);
            var rt = new RenderTexture(960, 540, 24);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(960, 540, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0);
            tex.Apply();
            File.WriteAllBytes(file, tex.EncodeToPNG());
            cam.targetTexture = null;
            RenderTexture.active = null;
            Debug.Log("[Preview] wrote " + file);
        }

        public static void Render()
        {
            string dir = "/home/hatch/workspace/open-fight-rebuild/previews/sector1";
            Directory.CreateDirectory(dir);
            var camObj = new GameObject("PreviewCam");
            var cam = camObj.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.13f, 0.17f, 0.22f);
            cam.fieldOfView = 55f;
            cam.nearClipPlane = 0.01f;
            var key = new GameObject("Key");
            var kl = key.AddComponent<Light>();
            kl.type = LightType.Directional; kl.intensity = 1.5f;
            key.transform.rotation = Quaternion.Euler(38f, -32f, 0f);
            var rim = new GameObject("Rim");
            var rl = rim.AddComponent<Light>();
            rl.type = LightType.Directional; rl.intensity = 0.7f;
            rl.color = new Color(0.4f, 0.8f, 1f);
            rim.transform.rotation = Quaternion.Euler(-12f, 140f, 0f);
            RenderSettings.ambientLight = new Color(0.55f, 0.58f, 0.62f);
            RenderSettings.ambientIntensity = 1.1f;

            var root = new GameObject("GunRoot").transform;
            PlaceGun("Models/rebuild_rifle", root, 0.95f);
            BuildGloves(root, false);
            Shot(cam, dir + "/v18-rifle-gloves-fps.png",
                 new Vector3(0.26f, 0.10f, -0.55f), new Vector3(0f, -0.05f, 0.25f));
            Shot(cam, dir + "/v18-rifle-gloves-side.png",
                 new Vector3(1.15f, 0.05f, 0.05f), new Vector3(0f, -0.05f, 0.05f));
            Object.DestroyImmediate(root.gameObject);

            var root2 = new GameObject("PistolRoot").transform;
            PlaceGun("Models/rebuild_pistol", root2, 0.42f);
            BuildGloves(root2, true);
            Shot(cam, dir + "/v18-pistol-gloves-fps.png",
                 new Vector3(0.20f, 0.08f, -0.42f), new Vector3(0f, -0.04f, 0.10f));
            Shot(cam, dir + "/v18-pistol-gloves-side.png",
                 new Vector3(0.75f, 0.02f, 0.02f), new Vector3(0f, -0.04f, 0.02f));
            Debug.Log("[Preview] DONE");
        }
    }
}
