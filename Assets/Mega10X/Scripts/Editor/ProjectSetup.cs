using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.U2D;
using UnityEngine.UI;

namespace Mega10X.EditorTools
{
    /// <summary>
    /// One-time project setup, run automatically the first time the project is opened (and from the
    /// "Mega 10X Pay" menu): sprite atlases, the Main scene, build settings, player settings and the
    /// lobby-card prefab. Also the batch entry points for command-line builds:
    ///   Unity -batchmode -quit -projectPath . -executeMethod Mega10X.EditorTools.ProjectSetup.SetupBatch
    ///   Unity -batchmode -quit -projectPath . -executeMethod Mega10X.EditorTools.ProjectSetup.BuildWindowsBatch
    ///   Unity -batchmode -quit -projectPath . -buildTarget WebGL -executeMethod Mega10X.EditorTools.ProjectSetup.BuildWebGLBatch
    /// </summary>
    [InitializeOnLoad]
    public static class ProjectSetup
    {
        public const string ScenePath = "Assets/Mega10X/Scenes/Main.unity";
        private const string SymbolsFolder = "Assets/Mega10X/Resources/Mega10X/Symbols";
        private const string CardFramesFolder = "Assets/Mega10X/Art/CardAnimation";
        private const string AtlasFolder = "Assets/Mega10X/Atlases";
        private const string PrefabPath = "Assets/Mega10X/Prefabs/LobbyCard.prefab";
        public const string WindowsBuildPath = "Builds/Windows/Mega10XPay.exe";
        /// <summary>Committed to git: Vercel can't run Unity, so it serves this folder as it is (see vercel.json).</summary>
        public const string WebGLBuildPath = "WebBuild";

        static ProjectSetup()
        {
            if (Application.isBatchMode) return; // batch runs call Setup() explicitly
            EditorApplication.delayCall += () =>
            {
                if (!File.Exists(ScenePath)) Setup();
            };
        }

        [MenuItem("Mega 10X Pay/Run Project Setup")]
        public static void Setup()
        {
            AssetDatabase.Refresh();
            ReimportArt();
            CreateAtlases();
            CreateScene();
            CreateLobbyCardPrefab();
            ConfigurePlayer();
            AssetDatabase.SaveAssets();
            Debug.Log("Mega 10X Pay: project setup complete. Open " + ScenePath + " and press Play.");
        }

        /// <summary>Makes sure every PNG under Assets/Mega10X went through Mega10XTextureImporter.</summary>
        private static void ReimportArt()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/Mega10X" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer != null && importer.textureType != TextureImporterType.Sprite)
                {
                    importer.textureType = TextureImporterType.Sprite;
                    importer.spriteImportMode = SpriteImportMode.Single;
                    importer.mipmapEnabled = false;
                    importer.alphaIsTransparency = true;
                    importer.npotScale = TextureImporterNPOTScale.None;
                    importer.textureCompression = TextureImporterCompression.CompressedHQ;
                    importer.SaveAndReimport();
                }
            }
        }

        private static void CreateAtlases()
        {
            EditorSettings.spritePackerMode = SpritePackerMode.SpriteAtlasV2;
            Directory.CreateDirectory(AtlasFolder);
            CreateAtlas(AtlasFolder + "/Symbols.spriteatlasv2", SymbolsFolder);
            CreateAtlas(AtlasFolder + "/LobbyCard.spriteatlasv2", CardFramesFolder);
        }

        /// <summary>A Sprite Atlas (V2) packing every sprite in folder: 4px padding, no rotation or
        /// tight packing (UI Images need full rects), no mipmaps, high-quality compression.</summary>
        private static void CreateAtlas(string atlasPath, string folder)
        {
            if (File.Exists(atlasPath) || !AssetDatabase.IsValidFolder(folder)) return;
            var asset = new SpriteAtlasAsset();
            asset.Add(new[] { AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(folder) });
            SpriteAtlasAsset.Save(asset, atlasPath);
            AssetDatabase.ImportAsset(atlasPath, ImportAssetOptions.ForceSynchronousImport);

            var importer = AssetImporter.GetAtPath(atlasPath) as SpriteAtlasImporter;
            if (importer == null) return;
            importer.includeInBuild = true;
            importer.packingSettings = new SpriteAtlasPackingSettings
            {
                blockOffset = 1,
                padding = 4,
                enableRotation = false,
                enableTightPacking = false,
            };
            importer.textureSettings = new SpriteAtlasTextureSettings
            {
                readable = false,
                generateMipMaps = false,
                sRGB = true,
                filterMode = FilterMode.Bilinear,
            };
            var platform = importer.GetPlatformSettings("DefaultTexturePlatform");
            platform.maxTextureSize = 2048;
            platform.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SetPlatformSettings(platform);
            importer.SaveAndReimport();
        }

        private static void CreateScene()
        {
            if (!File.Exists(ScenePath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

                var cam = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
                cam.tag = "MainCamera";
                var camera = cam.GetComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.orthographic = true;
                camera.cullingMask = 0; // the game is all Screen Space Overlay UI

                new GameObject("Mega10XPay", typeof(Mega10XPayGame));
                EditorSceneManager.SaveScene(scene, ScenePath);
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }

        private static void CreateLobbyCardPrefab()
        {
            if (File.Exists(PrefabPath) || !AssetDatabase.IsValidFolder(CardFramesFolder)) return;
            var frames = AssetDatabase.FindAssets("t:Sprite", new[] { CardFramesFolder })
                .Select(g => AssetDatabase.GUIDToAssetPath(g))
                .OrderBy(p => p, StringComparer.Ordinal)
                .Select(p => AssetDatabase.LoadAssetAtPath<Sprite>(p))
                .Where(s => s != null)
                .ToArray();
            if (frames.Length == 0) return;

            Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
            var go = new GameObject("LobbyCard", typeof(RectTransform), typeof(Image), typeof(SpriteFrameAnimator));
            ((RectTransform)go.transform).sizeDelta = new Vector2(260, 400);
            var image = go.GetComponent<Image>();
            image.sprite = frames[0];
            image.preserveAspect = true;
            go.GetComponent<SpriteFrameAnimator>().Frames = frames;
            PrefabUtility.SaveAsPrefabAsset(go, PrefabPath);
            UnityEngine.Object.DestroyImmediate(go);
        }

        private static void ConfigurePlayer()
        {
            PlayerSettings.productName = "Mega 10X Pay";
            PlayerSettings.runInBackground = true;
            // Desktop: a window at the design size, resizable (the game card scales to fit).
            PlayerSettings.defaultScreenWidth = 1322;
            PlayerSettings.defaultScreenHeight = 605;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.resizableWindow = true;
            // Mobile: landscape only.
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
        }

        // --- Command-line entry points --------------------------------------------------------------

        public static void SetupBatch()
        {
            RunBatch(Setup);
        }

        [MenuItem("Mega 10X Pay/Build Windows Player")]
        public static void BuildWindows()
        {
            Setup();
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = WindowsBuildPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            });
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new Exception("Build failed: " + report.summary.result + " (" + report.summary.totalErrors + " errors)");
            Debug.Log("Mega 10X Pay: built " + WindowsBuildPath + " (" + (report.summary.totalSize / (1024 * 1024)) + " MB)");
        }

        public static void BuildWindowsBatch()
        {
            RunBatch(BuildWindows);
        }

        [MenuItem("Mega 10X Pay/Build WebGL (Vercel)")]
        public static void BuildWebGL()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.WebGL, BuildTarget.WebGL))
                throw new Exception("Web Build Support is not installed. Add it to this editor in Unity Hub.");
            Setup();
            PlayerSettings.WebGL.template = "PROJECT:Mega10X";
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            // The loader can unpack the files itself, so the build also runs on hosts without the
            // Content-Encoding headers that vercel.json sets.
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.WebGL.nameFilesAsHashes = true;
            PlayerSettings.WebGL.dataCaching = true;

            // Hashed names change with every build, so clear out the previous one.
            if (Directory.Exists(WebGLBuildPath)) Directory.Delete(WebGLBuildPath, true);
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = WebGLBuildPath,
                target = BuildTarget.WebGL,
                options = BuildOptions.None,
            });
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new Exception("Build failed: " + report.summary.result + " (" + report.summary.totalErrors + " errors)");
            AssetDatabase.SaveAssets();
            Debug.Log("Mega 10X Pay: built " + WebGLBuildPath + " (" + (report.summary.totalSize / (1024 * 1024)) + " MB)");
        }

        public static void BuildWebGLBatch()
        {
            RunBatch(BuildWebGL);
        }

        private static void RunBatch(Action action)
        {
            try
            {
                action();
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }
    }
}
