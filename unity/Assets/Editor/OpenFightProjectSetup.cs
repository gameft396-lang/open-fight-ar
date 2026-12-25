using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace OpenFight.EditorTools
{
    /// <summary>
    /// One-click Sector 2 scene after the owner activates the free Personal
    /// license: menu "Open Fight > Create Sector 2 Camera Test Scene".
    /// Builds camera feed + gyro probe + HUD, saves the scene, adds it to
    /// Build Settings and applies Android player settings for the
    /// Tecno SPARK 50 5G (ARM64, IL2CPP, landscape, package com.openfight.ar).
    /// </summary>
    public static class OpenFightProjectSetup
    {
        private const string ScenePath = "Assets/Scenes/Sector2_CameraTest.unity";

        [MenuItem("Open Fight/Create Sector 2 Camera Test Scene")]
        public static void CreateSector2Scene()
        {
            Directory.CreateDirectory("Assets/Scenes");

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            Camera mainCamera = cameraObject.AddComponent<Camera>();
            mainCamera.clearFlags = CameraClearFlags.SolidColor;
            mainCamera.backgroundColor = Color.black;
            mainCamera.nearClipPlane = 0.03f;
            mainCamera.farClipPlane = 100f;
            mainCamera.depth = 0f;
            mainCamera.cullingMask &= ~(1 << 8); // gun layer: viewmodel cam
            cameraObject.AddComponent<AudioListener>();

            // Full-screen camera image. ScreenSpaceCamera (NOT overlay):
            // overlay renders after every camera and covered the 3D gun.
            var canvasObject = new GameObject("Camera Canvas");
            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = mainCamera;
            canvas.planeDistance = 8f;
            canvas.sortingOrder = 0;
            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasObject.AddComponent<GraphicRaycaster>();

            var feedObject = new GameObject("CameraFeed");
            feedObject.transform.SetParent(canvasObject.transform, false);
            RawImage rawImage = feedObject.AddComponent<RawImage>();
            rawImage.color = Color.black; // white only after first camera frame
            rawImage.raycastTarget = false;
            RectTransform feedRect = rawImage.rectTransform;
            feedRect.anchorMin = Vector2.zero;
            feedRect.anchorMax = Vector2.one;
            feedRect.offsetMin = Vector2.zero;
            feedRect.offsetMax = Vector2.zero;

            var statusObject = new GameObject("StatusText");
            statusObject.transform.SetParent(canvasObject.transform, false);
            Text statusText = statusObject.AddComponent<Text>();
            statusText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            statusText.fontSize = 34;
            statusText.color = Color.white;
            statusText.alignment = TextAnchor.LowerLeft;
            statusText.raycastTarget = false;
            RectTransform statusRect = statusText.rectTransform;
            statusRect.anchorMin = new Vector2(0f, 0f);
            statusRect.anchorMax = new Vector2(1f, 0f);
            statusRect.pivot = new Vector2(0f, 0f);
            statusRect.anchoredPosition = new Vector2(24f, 16f);
            statusRect.sizeDelta = new Vector2(-48f, 60f);

            var gyroObject = new GameObject("GyroText");
            gyroObject.transform.SetParent(canvasObject.transform, false);
            Text gyroText = gyroObject.AddComponent<Text>();
            gyroText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            gyroText.fontSize = 28;
            gyroText.color = new Color(0.1f, 0.9f, 1f, 1f);
            gyroText.alignment = TextAnchor.UpperLeft;
            gyroText.raycastTarget = false;
            RectTransform gyroRect = gyroText.rectTransform;
            gyroRect.anchorMin = new Vector2(0f, 1f);
            gyroRect.anchorMax = new Vector2(0f, 1f);
            gyroRect.pivot = new Vector2(0f, 1f);
            gyroRect.anchoredPosition = new Vector2(24f, -140f);
            gyroRect.sizeDelta = new Vector2(900f, 560f);

            var systems = new GameObject("OpenFight Systems");
            CameraFeed feed = systems.AddComponent<CameraFeed>();
            feed.targetImage = rawImage;
            feed.statusText = statusText;

            GyroProbe probe = systems.AddComponent<GyroProbe>();
            probe.outputText = gyroText;

            systems.AddComponent<HudPlaceholder>();
            systems.AddComponent<GunViewmodel>();
            systems.AddComponent<UpdateChecker>();
            systems.AddComponent<SoloWaveManager>();
            systems.AddComponent<RealPersonDetector>();
            systems.AddComponent<GyroAim>();
            systems.AddComponent<GameFlow>();

            var eventSystem = new GameObject("EventSystem");
            eventSystem.AddComponent<EventSystem>();
            eventSystem.AddComponent<StandaloneInputModule>();

            EditorSceneManager.SaveScene(scene, ScenePath);

            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true)
            };

            ApplyPlayerSettings();
            AssetDatabase.SaveAssets();
            Debug.Log("[OpenFight] Sector 2 scene created at " + ScenePath +
                      ". Remember: Player > Active Input Handling = Both, then Build And Run (Android).");
        }

        private static void ApplyPlayerSettings()
        {
            PlayerSettings.companyName = "Zobayer";
            PlayerSettings.productName = "Open Fight";
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.openfight.ar");
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.forceInternetPermission = true;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            EnsureAlwaysIncludedShaders();
        }

        /// <summary>Gun materials are created in code via Shader.Find —
        /// without this, Standard/Sprites shaders can be stripped.</summary>
        private static void EnsureAlwaysIncludedShaders()
        {
            string[] names = { "Standard", "Sprites/Default", "UI/Default" };
            var graphics = AssetDatabase.LoadAssetAtPath<Object>(
                "ProjectSettings/GraphicsSettings.asset");
            if (graphics == null) return;
            var so = new SerializedObject(graphics);
            SerializedProperty list = so.FindProperty("m_AlwaysIncludedShaders");
            if (list == null) return;
            foreach (string name in names)
            {
                Shader shader = Shader.Find(name);
                if (shader == null) continue;
                bool found = false;
                for (int i = 0; i < list.arraySize; i++)
                    if (list.GetArrayElementAtIndex(i).objectReferenceValue == shader)
                        found = true;
                if (!found)
                {
                    list.arraySize++;
                    list.GetArrayElementAtIndex(list.arraySize - 1)
                        .objectReferenceValue = shader;
                }
            }
            so.ApplyModifiedProperties();
        }
    }
}
