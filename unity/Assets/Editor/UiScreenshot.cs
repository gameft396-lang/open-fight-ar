using System.IO;
using OpenFight;
using OpenFight.Menu;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace OpenFight.EditorTools
{
    /// <summary>v19 UI screenshot harness: renders every menu screen +
    /// Solo HUD at 1920x1080 in edit mode (WorldSpace canvas 1920x1080
    /// scaled 0.01, ortho camera).</summary>
    public static class UiScreenshot
    {
        private static Camera _cam;
        private static string _dir;

        private static void Shot(string file)
        {
            Canvas.ForceUpdateCanvases();
            var rt = new RenderTexture(1920, 1080, 24);
            _cam.targetTexture = rt;
            _cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
            tex.Apply();
            File.WriteAllBytes(Path.Combine(_dir, file), tex.EncodeToPNG());
            _cam.targetTexture = null;
            RenderTexture.active = null;
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(tex);
            Debug.Log("[UiShot] wrote " + file);
        }

        private static GameObject MakeWorldCanvas(string name, float z)
        {
            var obj = new GameObject(name, typeof(RectTransform));
            var canvas = obj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var rt = obj.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(1920f, 1080f);
            obj.transform.position = new Vector3(0f, 0f, z);
            obj.transform.localScale = Vector3.one * 0.01f;
            return obj;
        }

        public static void RenderAll()
        {
            _dir = "/home/hatch/workspace/open-fight-rebuild/previews/v19-ui";
            Directory.CreateDirectory(_dir);

            var camObj = new GameObject("UiShotCam");
            _cam = camObj.AddComponent<Camera>();
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.02f, 0.04f, 0.08f);
            _cam.orthographic = true;
            _cam.orthographicSize = 5.4f;
            _cam.aspect = 1920f / 1080f;
            _cam.nearClipPlane = 0.1f;
            _cam.farClipPlane = 100f;
            camObj.transform.position = new Vector3(0f, 0f, -10f);

            PlayerPrefs.SetInt("of_coins", 0);
            PlayerPrefs.SetInt("of_total_kills", 0);
            PlayerPrefs.SetInt("of_best_score", 0);
            PlayerPrefs.SetInt("of_best_wave", 0);
            PlayerPrefs.SetString("of_lang", "en");

            var canvasObj = MakeWorldCanvas("UiShotCanvas", 0f);
            var menu = canvasObj.AddComponent<MainMenuUI>();
            typeof(MainMenuUI).GetMethod("Awake",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance).Invoke(menu, null);

            var loading = menu.BuildLoadingOverlay(canvasObj.transform, 0.65f);
            Shot("01-loading.png");
            Object.DestroyImmediate(loading);
            foreach (var t in canvasObj.GetComponentsInChildren<Transform>(true))
                if (t != null && t.name == "Loading")
                    Object.DestroyImmediate(t.gameObject);

            string[] panels =
            {
                "Safety", "Home", "Lobby", "Gunsmith", "GunDetail", "Store",
                "Supply", "Settings", "Profile", "Standings", "Howto", "About"
            };
            string[] files =
            {
                "02-safety.png", "03-home.png", "04-lobby.png",
                "05-gunsmith.png", "06-gun-detail.png", "07-store.png",
                "08-supply.png", "09-settings.png", "10-profile.png",
                "11-standings.png", "12-howto.png", "13-about.png"
            };
            for (int i = 0; i < panels.Length; i++)
            {
                menu.ShowPanel(panels[i]);
                Shot(files[i]);
            }

            menu.ShowPanel("Home");
            menu.ShowResult(true, 1250, 3, 18, 1250, 200);
            Shot("14-victory.png");

            Object.DestroyImmediate(canvasObj);

            // Solo HUD over hangar backdrop
            var backdropObj = MakeWorldCanvas("HudBackdrop", 1f);
            var backdrop = new GameObject("Backdrop", typeof(RectTransform),
                typeof(RawImage));
            backdrop.transform.SetParent(backdropObj.transform, false);
            var brt = backdrop.GetComponent<RectTransform>();
            brt.anchorMin = Vector2.zero; brt.anchorMax = Vector2.one;
            brt.offsetMin = brt.offsetMax = Vector2.zero;
            backdrop.GetComponent<RawImage>().texture =
                Resources.Load<Texture2D>("UI/gemini/hangar_bg");

            var hudObj = new GameObject("HudShot");
            var hud = hudObj.AddComponent<HudPlaceholder>();
            typeof(HudPlaceholder).GetMethod("Awake",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance).Invoke(hud, null);
            var hudCanvasBuilt = GameObject.Find("OpenFight HUD");
            if (hudCanvasBuilt != null)
            {
                var c = hudCanvasBuilt.GetComponent<Canvas>();
                c.renderMode = RenderMode.WorldSpace;
                var hrt = hudCanvasBuilt.GetComponent<RectTransform>();
                hrt.sizeDelta = new Vector2(1920f, 1080f);
                hudCanvasBuilt.transform.position = new Vector3(0f, 0f, 0f);
                hudCanvasBuilt.transform.localScale = Vector3.one * 0.01f;
                var scaler = hudCanvasBuilt.GetComponent<CanvasScaler>();
                if (scaler != null) Object.DestroyImmediate(scaler);
            }
            else Debug.LogWarning("[UiShot] HUD canvas not found");
            hud.StartMatch();
            hud.SetWaveInfo(3, 12, 4);
            Shot("15-solo-hud.png");

            Debug.Log("[UiShot] DONE");
        }

        public static void RenderV20()
        {
            _dir = "/home/hatch/workspace/open-fight-rebuild/previews/v20";
            Directory.CreateDirectory(_dir);
            var camObj = new GameObject("UiShotCam");
            _cam = camObj.AddComponent<Camera>();
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.02f, 0.04f, 0.08f);
            _cam.orthographic = true; _cam.orthographicSize = 5.4f;
            _cam.aspect = 1920f / 1080f;
            _cam.nearClipPlane = 0.1f; _cam.farClipPlane = 100f;
            camObj.transform.position = new Vector3(0f, 0f, -10f);
            PlayerPrefs.SetInt("of_coins", 0);
            PlayerPrefs.SetInt("of_drone", 1);
            PlayerPrefs.SetString("of_lang", "en");
            WeaponCatalog.EquippedId = "shotgun_breacher";
            var canvasObj = MakeWorldCanvas("UiShotCanvas", 0f);
            var menu = canvasObj.AddComponent<MainMenuUI>();
            typeof(MainMenuUI).GetMethod("Awake",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance).Invoke(menu, null);
            foreach (var t in canvasObj.GetComponentsInChildren<Transform>(true))
                if (t != null && t.name == "Loading")
                    Object.DestroyImmediate(t.gameObject);
            menu.ShowPanel("Profile"); Shot("01-drone-select.png");
            menu.ShowPanel("Gunsmith"); Shot("02-gunsmith.png");
            typeof(MainMenuUI).GetField("_selected",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance).SetValue(menu, 18);
            menu.ShowPanel("GunDetail"); Shot("03-gun-equip.png");
            menu.ShowPanel("Lobby");
            var players = new System.Collections.Generic.List<MultiplayerClient.PlayerInfo>
            {
                new MultiplayerClient.PlayerInfo { id="a", name="ZOBAYER", isHost=true, ready=true },
                new MultiplayerClient.PlayerInfo { id="b", name="FRIEND", ready=true },
            };
            typeof(MainMenuUI).GetMethod("OnMpPlayers",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance).Invoke(menu, new object[]{players});
            typeof(MainMenuUI).GetMethod("OnMpRoomCode",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance).Invoke(menu, new object[]{"7PBP"});
            Shot("04-lobby-room.png");
            Object.DestroyImmediate(canvasObj);
            foreach (var go in Object.FindObjectsByType<GameObject>(
                FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (go != null && go != camObj) Object.DestroyImmediate(go);

            // Solo: ONE armored drone over hangar backdrop (camera-feed stand-in)
            _cam.orthographic = false; _cam.fieldOfView = 60f;
            camObj.transform.position = Vector3.zero;
            camObj.transform.rotation = Quaternion.identity;
            var bgQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bgQuad.transform.position = new Vector3(0f, 0f, 9f);
            bgQuad.transform.localScale = new Vector3(19.2f, 10.8f, 1f);
            var bgMat = new Material(Shader.Find("Unlit/Texture"));
            bgMat.mainTexture = Resources.Load<Texture2D>("UI/gemini/hangar_bg");
            bgQuad.GetComponent<Renderer>().material = bgMat;
            var lightObj = new GameObject("ShotLight");
            var light = lightObj.AddComponent<Light>();
            light.type = LightType.Directional; light.intensity = 2.2f;
            lightObj.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            var droneObj = new GameObject("Drone");
            var drone = droneObj.AddComponent<DroneController>();
            typeof(DroneController).GetMethod("Awake",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance).Invoke(drone, null);
            drone.Init(_cam, new Vector3(0.3f, 0.15f, 3.4f), 100, 0.85f, false, 1);
            droneObj.transform.position = new Vector3(0.3f, 0.15f, 3.4f);
            droneObj.transform.localScale = Vector3.one * 0.85f;
            droneObj.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            Shot("05-solo-drone.png");
            Debug.Log("[UiShot] V20 DONE");
        }

        public static void RenderV21()
        {
            _dir = "/home/hatch/workspace/open-fight-rebuild/previews/v21";
            Directory.CreateDirectory(_dir);
            var camObj = new GameObject("UiShotCam");
            _cam = camObj.AddComponent<Camera>();
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.02f, 0.04f, 0.08f);
            _cam.orthographic = true; _cam.orthographicSize = 5.4f;
            _cam.aspect = 1920f / 1080f;
            _cam.nearClipPlane = 0.1f; _cam.farClipPlane = 100f;
            camObj.transform.position = new Vector3(0f, 0f, -10f);
            PlayerPrefs.SetInt("of_coins", 0);
            PlayerPrefs.SetString("of_lang", "en");
            var canvasObj = MakeWorldCanvas("UiShotCanvas", 0f);
            var menu = canvasObj.AddComponent<MainMenuUI>();
            typeof(MainMenuUI).GetMethod("Awake",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance).Invoke(menu, null);
            foreach (var t in canvasObj.GetComponentsInChildren<Transform>(true))
                if (t != null && t.name == "Loading")
                    Object.DestroyImmediate(t.gameObject);
            menu.ShowPanel("Home"); Shot("01-home-quickplay.png");
            menu.ShowPanel("Searching");
            typeof(MainMenuUI).GetMethod("OnMpQueue",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance).Invoke(menu, new object[]{2, 4});
            Shot("02-searching.png");
            menu.ShowPanel("Lobby"); Shot("03-lobby.png");
            Debug.Log("[UiShot] V21 DONE");
        }

        public static void RenderV21Solo()
        {
            _dir = "/home/hatch/workspace/open-fight-rebuild/previews/v21";
            Directory.CreateDirectory(_dir);
            var camObj = new GameObject("UiShotCam");
            _cam = camObj.AddComponent<Camera>();
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.05f,0.08f,0.12f);
            _cam.fieldOfView = 60f; _cam.aspect = 1920f/1080f;
            _cam.nearClipPlane = 0.05f; _cam.farClipPlane = 100f;
            var bgQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bgQuad.transform.position = new Vector3(0f,0f,9f);
            bgQuad.transform.localScale = new Vector3(19.2f,10.8f,1f);
            var bgMat = new Material(Shader.Find("Unlit/Texture"));
            bgMat.mainTexture = Resources.Load<Texture2D>("UI/gemini/hangar_bg");
            bgQuad.GetComponent<Renderer>().material = bgMat;
            var lightObj = new GameObject("ShotLight");
            var light = lightObj.AddComponent<Light>();
            light.type = LightType.Directional; light.intensity = 2.4f;
            lightObj.transform.rotation = Quaternion.Euler(50f,-30f,0f);
            RenderSettings.ambientLight = new Color(0.55f,0.58f,0.62f);
            var droneObj = new GameObject("Drone");
            var drone = droneObj.AddComponent<DroneController>();
            typeof(DroneController).GetMethod("Awake",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(drone,null);
            drone.Init(_cam, new Vector3(0.15f,0.10f,2.6f), 100, 1.15f, false, 1);
            droneObj.transform.position = new Vector3(0.15f,0.10f,2.6f);
            droneObj.transform.localScale = Vector3.one * 1.15f;
            droneObj.transform.rotation = Quaternion.Euler(0f,180f,0f);
            Shot("04-solo-armored-drone.png");
            // Strike for comparison
            Object.DestroyImmediate(droneObj);
            var d2 = new GameObject("Drone2");
            var drone2 = d2.AddComponent<DroneController>();
            typeof(DroneController).GetMethod("Awake",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(drone2,null);
            drone2.Init(_cam, new Vector3(0.15f,0.10f,2.6f), 100, 1.15f, false, 0);
            d2.transform.position = new Vector3(0.15f,0.10f,2.6f);
            d2.transform.localScale = Vector3.one * 1.15f;
            d2.transform.rotation = Quaternion.Euler(0f,180f,0f);
            Shot("05-solo-strike-drone.png");
            Debug.Log("[UiShot] V21SOLO DONE");
        }
        public static void RenderV22()
        {
            _dir = "/home/hatch/workspace/open-fight-rebuild/previews/v22";
            Directory.CreateDirectory(_dir);
            var camObj = new GameObject("UiShotCam");
            _cam = camObj.AddComponent<Camera>();
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.02f, 0.04f, 0.08f);
            _cam.orthographic = true; _cam.orthographicSize = 5.4f;
            _cam.aspect = 1920f / 1080f;
            _cam.nearClipPlane = 0.1f; _cam.farClipPlane = 100f;
            camObj.transform.position = new Vector3(0f, 0f, -10f);
            PlayerPrefs.SetInt("of_coins", 0);
            PlayerPrefs.SetString("of_lang", "en");
            WeaponCatalog.EquippedId = "rifle_vanguard";
            // attachments ON for proof shot
            foreach (var slot in WeaponCatalog.AttachmentSlots)
                PlayerPrefs.SetInt("of_att_rifle_vanguard_" + slot, 1);
            PlayerPrefs.Save();
            var canvasObj = MakeWorldCanvas("UiShotCanvas", 0f);
            var menu = canvasObj.AddComponent<MainMenuUI>();
            typeof(MainMenuUI).GetMethod("Awake",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance).Invoke(menu, null);
            foreach (var t in canvasObj.GetComponentsInChildren<Transform>(true))
                if (t != null && t.name == "Loading")
                    Object.DestroyImmediate(t.gameObject);
            menu.ShowPanel("Home"); Shot("01-home.png");
            typeof(MainMenuUI).GetField("_selected",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance).SetValue(menu, 9);
            menu.ShowPanel("GunDetail"); Shot("02-gunsmith-attachments.png");
            menu.ShowPanel("About"); Shot("03-about-photo.png");
            Object.DestroyImmediate(canvasObj);
            foreach (var go in Object.FindObjectsByType<GameObject>(
                FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (go != null && go != camObj) Object.DestroyImmediate(go);

            // Multiplayer HUD + leaderboard (staged names for editor proof;
            // in game rows come only from real server players)
            var backdropObj = MakeWorldCanvas("HudBackdrop", 1f);
            var backdrop = new GameObject("Backdrop", typeof(RectTransform),
                typeof(RawImage));
            backdrop.transform.SetParent(backdropObj.transform, false);
            var brt = backdrop.GetComponent<RectTransform>();
            brt.anchorMin = Vector2.zero; brt.anchorMax = Vector2.one;
            brt.offsetMin = brt.offsetMax = Vector2.zero;
            backdrop.GetComponent<RawImage>().texture =
                Resources.Load<Texture2D>("UI/gemini/hangar_bg");
            var mpObj = new GameObject("MpShot");
            var mp = mpObj.AddComponent<MultiplayerClient>();
            typeof(MultiplayerClient).GetProperty("Instance",
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.Static)
                .GetSetMethod(true).Invoke(null, new object[]{mp});
            typeof(MultiplayerClient).GetProperty("MyId")
                .GetSetMethod(true).Invoke(mp, new object[]{"a"});
            typeof(MultiplayerClient).GetProperty("Players")
                .GetSetMethod(true).Invoke(mp, new object[]{
                new System.Collections.Generic.List<MultiplayerClient.PlayerInfo>{
                    new MultiplayerClient.PlayerInfo{id="a",name="ZOBAYER",score=300,kills=3,alive=true},
                    new MultiplayerClient.PlayerInfo{id="b",name="FRIEND",score=200,kills=2,alive=true},
                }});
            var hudObj = new GameObject("HudShot");
            var hud = hudObj.AddComponent<HudPlaceholder>();
            typeof(HudPlaceholder).GetMethod("Awake",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance).Invoke(hud, null);
            var hudCanvasBuilt = GameObject.Find("OpenFight HUD");
            if (hudCanvasBuilt != null)
            {
                var c = hudCanvasBuilt.GetComponent<Canvas>();
                c.renderMode = RenderMode.WorldSpace;
                var hrt = hudCanvasBuilt.GetComponent<RectTransform>();
                hrt.sizeDelta = new Vector2(1920f, 1080f);
                hudCanvasBuilt.transform.position = Vector3.zero;
                hudCanvasBuilt.transform.localScale = Vector3.one * 0.01f;
                var scaler = hudCanvasBuilt.GetComponent<CanvasScaler>();
                if (scaler != null) Object.DestroyImmediate(scaler);
            }
            hud.StartMatch();
            hud.SetLeaderboardVisible(true);
            hud.AddKillFeed("ZOBAYER", "FRIEND");
            Shot("04-mp-hud-leaderboard.png");
            Debug.Log("[UiShot] V22 DONE");
        }

        public static void RenderV22Solo()
        {
            _dir = "/home/hatch/workspace/open-fight-rebuild/previews/v22";
            Directory.CreateDirectory(_dir);
            var camObj = new GameObject("UiShotCam");
            _cam = camObj.AddComponent<Camera>();
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.05f,0.08f,0.12f);
            _cam.fieldOfView = 60f; _cam.aspect = 1920f/1080f;
            _cam.nearClipPlane = 0.05f; _cam.farClipPlane = 100f;
            var bgQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bgQuad.transform.position = new Vector3(0f,0f,9f);
            bgQuad.transform.localScale = new Vector3(19.2f,10.8f,1f);
            var bgMat = new Material(Shader.Find("Unlit/Texture"));
            bgMat.mainTexture = Resources.Load<Texture2D>("UI/gemini/hangar_bg");
            bgQuad.GetComponent<Renderer>().material = bgMat;
            var lightObj = new GameObject("ShotLight");
            var light = lightObj.AddComponent<Light>();
            light.type = LightType.Directional; light.intensity = 2.4f;
            lightObj.transform.rotation = Quaternion.Euler(50f,-30f,0f);
            RenderSettings.ambientLight = new Color(0.55f,0.58f,0.62f);
            var droneObj = new GameObject("Drone");
            var drone = droneObj.AddComponent<DroneController>();
            typeof(DroneController).GetMethod("Awake",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(drone,null);
            drone.Init(_cam, new Vector3(-0.35f,0.25f,2.6f), 100, 1.15f, false, 1);
            droneObj.transform.position = new Vector3(-0.35f,0.25f,2.6f);
            droneObj.transform.localScale = Vector3.one * 1.15f;
            droneObj.transform.rotation = Quaternion.Euler(0f,180f,0f);
            // gun + gloves close-up bottom-right
            var gunRoot = new GameObject("GunShot");
            gunRoot.transform.position = new Vector3(0.28f,-0.28f,0.85f);
            gunRoot.transform.rotation = Quaternion.Euler(4f,-14f,0f);
            var prefab = Resources.Load<GameObject>("Models/rebuild_rifle");
            if (prefab != null)
            {
                var model = Object.Instantiate(prefab, gunRoot.transform, false);
                var b = ModelUtil.WorldBounds(model);
                float md = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                model.transform.localScale *= 0.95f / md;
                var b2 = ModelUtil.WorldBounds(model);
                model.transform.localPosition -= gunRoot.transform.InverseTransformPoint(b2.center);
            }
            PreviewScreenshot.BuildGloves(gunRoot.transform, false);
            // perf evidence: renderers / tris in frame
            int rends = 0; long tris = 0;
            foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                rends++;
                var mf = r.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                    tris += mf.sharedMesh.triangles.Length / 3;
                var smr = r as SkinnedMeshRenderer;
                if (smr != null && smr.sharedMesh != null)
                    tris += smr.sharedMesh.triangles.Length / 3;
            }
            Debug.Log("[UiShot] V22SOLO renderers=" + rends + " tris=" + tris);
            Shot("05-solo-drone-gun.png");
            Debug.Log("[UiShot] V22SOLO DONE");
        }

    }
}
