using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AdaptiveCulling.Benchmark
{
    /// <summary>
    /// Entry scene of the player build. With <c>-scene &lt;name&gt;</c> on the command line it loads that
    /// scene immediately (unattended benchmarking); otherwise it shows a simple scene picker for demos.
    /// </summary>
    public sealed class BenchmarkBootstrap : MonoBehaviour
    {
        private readonly List<string> _scenes = new List<string>();
        private GUIStyle _title, _text, _button;

        private void Start()
        {
            for (int i = 0; i < SceneManager.sceneCountInBuildSettings; i++)
            {
                string name = Path.GetFileNameWithoutExtension(SceneUtility.GetScenePathByBuildIndex(i));
                if (i != SceneManager.GetActiveScene().buildIndex) _scenes.Add(name);
            }

            BenchmarkArguments args = BenchmarkArguments.Parse(Environment.GetCommandLineArgs());
            if (string.IsNullOrEmpty(args.SceneName)) return;

            if (_scenes.Contains(args.SceneName))
            {
                SceneManager.LoadScene(args.SceneName);
            }
            else
            {
                Debug.LogError($"[AdaptiveCulling] Scene '{args.SceneName}' is not in the build. Available: {string.Join(", ", _scenes)}");
                Application.Quit(1);
            }
        }

        private void OnGUI()
        {
            EnsureStyles();
            float scale = Screen.height / 1080f;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));

            const float width = 760f;
            float height = 250f + _scenes.Count * 92f;
            GUILayout.BeginArea(new Rect((Screen.width / scale - width) * 0.5f, (1080f - height) * 0.5f, width, height));
            GUILayout.Label("Adaptive Hybrid Culling System", _title);
            GUILayout.Label("Choose a test scene", _text);
            GUILayout.Space(16f);
            foreach (string scene in _scenes)
            {
                if (GUILayout.Button($"{scene}   {Describe(scene)}", _button, GUILayout.Height(80f))) SceneManager.LoadScene(scene);
                GUILayout.Space(8f);
            }
            GUILayout.Space(8f);
            if (GUILayout.Button("Quit", _button, GUILayout.Height(50f))) Application.Quit();
            GUILayout.EndArea();
        }

        private static string Describe(string scene)
        {
            switch (scene)
            {
                case "Dense": return "city, high occlusion";
                case "Open": return "grassland, low occlusion";
                case "Dynamic": return "highway, many moving cars";
                case "Indoor": return "rooms connected by doors";
                case "Mixed": return "all conditions along one path";
                default: return "";
            }
        }

        private void EnsureStyles()
        {
            if (_title != null) return;
            _title = new GUIStyle(GUI.skin.label) { fontSize = 44, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            _text = new GUIStyle(GUI.skin.label) { fontSize = 24, alignment = TextAnchor.MiddleCenter };
            _button = new GUIStyle(GUI.skin.button) { fontSize = 26 };
        }
    }
}
