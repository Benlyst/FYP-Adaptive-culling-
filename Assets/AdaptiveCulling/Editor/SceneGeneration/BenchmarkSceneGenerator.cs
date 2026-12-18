using System;
using System.Collections.Generic;
using System.IO;
using AdaptiveCulling.Benchmark;
using AdaptiveCulling.CameraPaths;
using AdaptiveCulling.Controller;
using AdaptiveCulling.Culling;
using AdaptiveCulling.Culling.Portals;
using AdaptiveCulling.Decision;
using AdaptiveCulling.Monitoring;
using AdaptiveCulling.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace AdaptiveCulling.EditorTools.SceneGeneration
{
    /// <summary>
    /// Generates the five benchmark scenes of Thesis Section 3.6.1 (Dense, Open, Dynamic, Indoor,
    /// Mixed) plus a Bootstrap scene, wires the adaptive culling system into each one and registers
    /// them in the build settings. Generation is seeded, so the content is identical every time.
    /// </summary>
    internal static class BenchmarkSceneGenerator
    {
        private const string Root = "Assets/AdaptiveCulling";
        private const string ScenesFolder = Root + "/Scenes";
        private const string MaterialsFolder = Root + "/Generated/Materials";
        private const string MeshesFolder = Root + "/Generated/Meshes";
        private const string SettingsFolder = Root + "/Settings";
        private const string SettingsPath = SettingsFolder + "/AdaptiveCullingSettings.asset";
        private const string SmallPropsLayerName = "SmallProps";
        private const string BootstrapSceneName = "Bootstrap";

        private sealed class SceneDefinition
        {
            public readonly string name;
            public readonly int seed;
            public readonly Action<SceneBuilder, Transform> build;

            public SceneDefinition(string name, int seed, Action<SceneBuilder, Transform> build)
            {
                this.name = name;
                this.seed = seed;
                this.build = build;
            }
        }

        // Fixed seeds make every regeneration produce identical content.
        private static readonly SceneDefinition[] Scenes =
        {
            new SceneDefinition("Dense", 1001, BuildDense),
            new SceneDefinition("Open", 2002, BuildOpen),
            new SceneDefinition("Dynamic", 3003, BuildDynamic),
            new SceneDefinition("Indoor", 4004, BuildIndoor),
            new SceneDefinition("Mixed", 5005, BuildMixed),
        };

        [MenuItem("Tools/Adaptive Culling/Generate Benchmark Scenes/High Detail (recommended)", priority = 20)]
        private static void GenerateHigh() => GenerateFromMenu(MeshDetail.High);

        [MenuItem("Tools/Adaptive Culling/Generate Benchmark Scenes/Medium Detail", priority = 21)]
        private static void GenerateMedium() => GenerateFromMenu(MeshDetail.Medium);

        [MenuItem("Tools/Adaptive Culling/Generate Benchmark Scenes/Primitive (Unity primitives)", priority = 22)]
        private static void GeneratePrimitive() => GenerateFromMenu(MeshDetail.Primitive);

        private static void GenerateFromMenu(MeshDetail detail)
        {
            if (EditorApplication.isPlaying)
            {
                EditorUtility.DisplayDialog("Adaptive Culling", "Exit Play mode first.", "OK");
                return;
            }
            bool confirmed = EditorUtility.DisplayDialog("Generate benchmark scenes",
                $"This (re)creates the Bootstrap, Dense, Open, Dynamic, Indoor and Mixed scenes in {ScenesFolder} " +
                $"at {detail} mesh detail and replaces the scene list in Build Settings.\n\n" +
                "Existing generated scenes will be overwritten; bake occlusion again afterwards.",
                "Generate", "Cancel");
            if (confirmed) GenerateAll(detail);
        }

        public static void GenerateAll(MeshDetail detail)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            EnsureFolder(ScenesFolder);
            EnsureFolder(MaterialsFolder);
            EnsureFolder(MeshesFolder);
            EnsureFolder(SettingsFolder);

            int smallPropsLayer = EnsureLayer(SmallPropsLayerName);
            AdaptiveCullingSettings settings = EnsureSettings(smallPropsLayer);
            var materials = new MaterialLibrary(MaterialsFolder);
            var meshes = new DetailMeshes(MeshesFolder, detail);
            var scenePaths = new List<string>();
            var stats = new System.Text.StringBuilder();
            stats.AppendLine($"Generated {DateTime.Now:yyyy-MM-dd HH:mm} with mesh detail: {detail}");
            stats.AppendLine("Scene       Objects   Triangles (whole scene)   Portal cells   Waypoints");

            try
            {
                EditorUtility.DisplayProgressBar("Adaptive Culling", "Bootstrap scene", 0f);
                scenePaths.Add(CreateBootstrapScene());

                for (int i = 0; i < Scenes.Length; i++)
                {
                    SceneDefinition definition = Scenes[i];
                    EditorUtility.DisplayProgressBar("Adaptive Culling", $"Generating {definition.name} scene…", (i + 1f) / (Scenes.Length + 1f));
                    scenePaths.Add(CreateBenchmarkScene(definition.name, definition.seed, definition.build, settings, materials,
                        meshes, smallPropsLayer, stats));
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            var buildScenes = new List<EditorBuildSettingsScene>();
            foreach (string path in scenePaths) buildScenes.Add(new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = buildScenes.ToArray();

            File.WriteAllText($"{ScenesFolder}/SceneStats.txt", stats.ToString());
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorSceneManager.OpenScene(scenePaths[1]);
            Debug.Log("[AdaptiveCulling] Scene statistics:\n" + stats);
            Debug.Log($"[AdaptiveCulling] Generated {scenePaths.Count} scenes. Next: Tools ▸ Adaptive Culling ▸ Bake Occlusion For Benchmark Scenes.");
        }

        // ───────────────────────────── Scene assembly ─────────────────────────────

        private static string CreateBootstrapScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.08f, 0.09f, 0.11f);
            new GameObject("Bootstrap").AddComponent<BenchmarkBootstrap>();

            string path = $"{ScenesFolder}/{BootstrapSceneName}.unity";
            EditorSceneManager.SaveScene(scene, path);
            return path;
        }

        private static string CreateBenchmarkScene(string name, int seed, Action<SceneBuilder, Transform> build,
                                                   AdaptiveCullingSettings settings, MaterialLibrary materials, DetailMeshes meshes,
                                                   int smallPropsLayer, System.Text.StringBuilder stats)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var builder = new SceneBuilder(seed, materials, meshes, smallPropsLayer);

            CreateLighting();
            Transform environment = builder.Group("Environment");
            build(builder, environment);
            CreateRig(builder, settings);

            string path = $"{ScenesFolder}/{name}.unity";
            EditorSceneManager.SaveScene(scene, path);
            stats.AppendLine($"{name,-10} {builder.ObjectCount,8} {builder.TriangleCount,27:N0} {builder.Cells.Count,14} {builder.Waypoints.Count,11}");
            return path;
        }

        private static void CreateLighting()
        {
            var sun = new GameObject("Directional Light");
            var light = sun.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            light.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.55f, 0.62f, 0.72f);
            RenderSettings.ambientEquatorColor = new Color(0.45f, 0.45f, 0.42f);
            RenderSettings.ambientGroundColor = new Color(0.25f, 0.23f, 0.20f);
        }

        private static void CreateRig(SceneBuilder builder, AdaptiveCullingSettings settings)
        {
            // Camera path.
            Transform pathRoot = builder.Group("Camera Path");
            for (int i = 0; i < builder.Waypoints.Count; i++)
            {
                var waypoint = new GameObject($"WP_{i:000}");
                waypoint.transform.SetParent(pathRoot, false);
                waypoint.transform.position = builder.Waypoints[i];
            }

            // Camera.
            var cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            var camera = cameraObject.AddComponent<Camera>();
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 1500f;
            camera.fieldOfView = 60f;
            camera.useOcclusionCulling = true;
            cameraObject.AddComponent<UniversalAdditionalCameraData>();
            if (builder.Waypoints.Count > 0) cameraObject.transform.position = builder.Waypoints[0];

            var follower = cameraObject.AddComponent<CameraPathFollower>();
            follower.Configure(pathRoot, 12f, false);

            // Adaptive culling system.
            var system = new GameObject("Adaptive Culling System");
            system.AddComponent<FrameTimingSampler>();

            PortalCullingSystem portals = null;
            if (builder.Cells.Count > 0)
            {
                portals = system.AddComponent<PortalCullingSystem>();
                portals.Configure(camera);
            }

            system.AddComponent<DistanceCullingSystem>().Configure(camera, settings);

            var methods = system.AddComponent<CullingMethodController>();
            methods.Configure(camera, settings, portals, false);

            var monitor = system.AddComponent<SceneMonitor>();
            monitor.Configure(camera, settings, portals);

            var controller = system.AddComponent<AdaptiveCullingController>();
            controller.Configure(settings, monitor, methods);

            var logger = system.AddComponent<BenchmarkLogger>();
            logger.Configure(controller);

            var hud = system.AddComponent<DiagnosticsHud>();
            var runner = system.AddComponent<BenchmarkRunner>();
            runner.Configure(controller, follower, logger, hud);
            hud.Configure(controller, runner, portals);
        }

        // ───────────────────────────── Scene content ─────────────────────────────

        private static void BuildDense(SceneBuilder b, Transform root)
        {
            const int blocks = 28;
            const float pitch = 32f;
            float S(int k) => EnvironmentBuilders.StreetLine(0f, blocks, pitch, k);
            const float eye = 1.8f;

            b.AddCorneredPath(new[]
            {
                new Vector3(S(8), eye, S(4)),
                new Vector3(S(8), eye, S(20)),
                new Vector3(S(14), eye, S(20)),
                new Vector3(S(14), eye, S(8)),
                new Vector3(S(20), eye, S(8)),
                new Vector3(S(20), eye, S(22)),
            }, 6f);

            EnvironmentBuilders.Ground(b, root, Vector3.zero, new Vector2(blocks * pitch + 200f, blocks * pitch + 200f));
            EnvironmentBuilders.City(b, root, Vector3.zero, blocks, pitch, 10f, new Vector2(12f, 90f), 8);
        }

        private static void BuildOpen(SceneBuilder b, Transform root)
        {
            const float eye = 3f;
            b.AddCorneredPath(new[]
            {
                new Vector3(-600f, eye, -500f),
                new Vector3(-300f, eye, -200f),
                new Vector3(0f, eye, -300f),
                new Vector3(250f, eye, 0f),
                new Vector3(100f, eye, 300f),
                new Vector3(450f, eye, 500f),
            }, 60f);

            EnvironmentBuilders.Ground(b, root, Vector3.zero, new Vector2(1800f, 1800f));
            EnvironmentBuilders.Field(b, root, new Rect(-800f, -800f, 1600f, 1600f), 8000, 12, 4f);
        }

        private static void BuildDynamic(SceneBuilder b, Transform root)
        {
            const float length = 1400f;
            b.Waypoints.Add(new Vector3(0f, 3f, -620f));
            b.Waypoints.Add(new Vector3(0f, 3f, -300f));
            b.Waypoints.Add(new Vector3(0f, 3.5f, 0f));
            b.Waypoints.Add(new Vector3(0f, 3f, 300f));
            b.Waypoints.Add(new Vector3(0f, 3f, 620f));

            EnvironmentBuilders.Ground(b, root, Vector3.zero, new Vector2(600f, length + 200f));
            EnvironmentBuilders.Highway(b, root, Vector3.zero, length, 4, 45, 80, 6f);

            var area = new Rect(-280f, -length * 0.5f, 560f, length);
            EnvironmentBuilders.Field(b, root, area, 1500, 0, 30f);
        }

        private static void BuildIndoor(SceneBuilder b, Transform root)
        {
            const int rooms = 4;
            const float roomSize = 12f;
            Vector3 corner = new Vector3(-rooms * roomSize * 0.5f, 0f, -rooms * roomSize * 0.5f);

            var route = new List<Vector3>();
            EnvironmentBuilders.Ground(b, root, Vector3.zero, new Vector2(400f, 400f));
            EnvironmentBuilders.IndoorComplex(b, root, corner, rooms, rooms, roomSize, 150, route);
            b.Waypoints.AddRange(route);

            float margin = 35f;
            var exclusion = new Rect(corner.x - margin, corner.z - margin, rooms * roomSize + 2f * margin, rooms * roomSize + 2f * margin);
            EnvironmentBuilders.Houses(b, root, new Rect(-190f, -190f, 380f, 380f), 25, exclusion, 10f);
            EnvironmentBuilders.Field(b, root, new Rect(-190f, -190f, 380f, 380f), 600, 0, 4f, exclusion);
        }

        private static void BuildMixed(SceneBuilder b, Transform root)
        {
            // Layout (x axis, west → east): open field · highway · city · indoor complex.
            const int cityBlocks = 12;
            const float pitch = 32f;
            var cityOrigin = new Vector3(250f, 0f, 150f);
            float Sx(int k) => EnvironmentBuilders.StreetLine(cityOrigin.x, cityBlocks, pitch, k);
            float Sz(int k) => EnvironmentBuilders.StreetLine(cityOrigin.z, cityBlocks, pitch, k);

            const int rooms = 3;
            const float roomSize = 12f;
            var buildingCorner = new Vector3(520f, 0f, 60f);
            float entranceX = buildingCorner.x + roomSize * 0.5f;

            b.AddCorneredPath(new[]
            {
                new Vector3(-900f, 3f, -150f),   // open field
                new Vector3(-700f, 3f, 100f),
                new Vector3(-500f, 3f, -60f),
                new Vector3(-320f, 3f, 0f),
                new Vector3(-150f, 6f, 0f),      // above the highway median
                new Vector3(-150f, 6f, Sz(7)),   // along the road
                new Vector3(Sx(6), 1.8f, Sz(7)), // into the city
                new Vector3(Sx(6), 1.8f, Sz(2)),
                new Vector3(entranceX, 1.8f, Sz(2)),
            }, 10f);

            var buildingRoute = new List<Vector3>();
            EnvironmentBuilders.Ground(b, root, new Vector3(-150f, 0f, 50f), new Vector2(1900f, 1000f));
            EnvironmentBuilders.IndoorComplex(b, root, buildingCorner, rooms, rooms, roomSize, 120, buildingRoute);
            // The building route starts 25 m south of the entrance, which continues the street segment above.
            b.Waypoints.AddRange(buildingRoute);

            EnvironmentBuilders.Field(b, root, new Rect(-950f, -300f, 700f, 600f), 2500, 6, 4f);
            EnvironmentBuilders.Highway(b, root, new Vector3(-150f, 0f, 0f), 800f, 3, 30, 30, 12f);
            EnvironmentBuilders.City(b, root, cityOrigin, cityBlocks, pitch, 10f, new Vector2(12f, 70f), 6);
        }

        // ───────────────────────────── Project assets ─────────────────────────────

        private static AdaptiveCullingSettings EnsureSettings(int smallPropsLayer)
        {
            var settings = AssetDatabase.LoadAssetAtPath<AdaptiveCullingSettings>(SettingsPath);
            if (settings != null) return settings;

            settings = ScriptableObject.CreateInstance<AdaptiveCullingSettings>();
            settings.distanceCulledLayers = 1 << smallPropsLayer;
            settings.occluderLayers = ~(1 << smallPropsLayer);
            AssetDatabase.CreateAsset(settings, SettingsPath);
            AssetDatabase.SaveAssets();
            return settings;
        }

        private static int EnsureLayer(string layerName)
        {
            int existing = LayerMask.NameToLayer(layerName);
            if (existing >= 0) return existing;

            Object[] tagManagerAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
            if (tagManagerAssets == null || tagManagerAssets.Length == 0)
                throw new InvalidOperationException("Could not load ProjectSettings/TagManager.asset.");

            var tagManager = new SerializedObject(tagManagerAssets[0]);
            SerializedProperty layers = tagManager.FindProperty("layers");
            for (int i = 8; i < layers.arraySize; i++)
            {
                SerializedProperty layer = layers.GetArrayElementAtIndex(i);
                if (!string.IsNullOrEmpty(layer.stringValue)) continue;
                layer.stringValue = layerName;
                tagManager.ApplyModifiedPropertiesWithoutUndo();
                Debug.Log($"[AdaptiveCulling] Created layer '{layerName}' at index {i}.");
                return i;
            }

            throw new InvalidOperationException($"No free user layer for '{layerName}'.");
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        internal static IEnumerable<string> BenchmarkScenePaths()
        {
            foreach (var scene in Scenes) yield return $"{ScenesFolder}/{scene.name}.unity";
        }
    }
}
