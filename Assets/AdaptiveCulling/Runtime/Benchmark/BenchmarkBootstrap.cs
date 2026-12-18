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
        private Vector2 _scroll;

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
            const float width = 360f;
            GUILayout.BeginArea(new Rect((Screen.width - width) * 0.5f, 60f, width, Screen.height - 120f), GUI.skin.box);
            GUILayout.Label("Adaptive Hybrid Culling — Test Scenes");
            GUILayout.Space(8f);
            _scroll = GUILayout.BeginScrollView(_scroll);
            foreach (string scene in _scenes)
            {
                if (GUILayout.Button(scene, GUILayout.Height(36f))) SceneManager.LoadScene(scene);
            }
            GUILayout.EndScrollView();
            GUILayout.Space(8f);
            if (GUILayout.Button("Quit", GUILayout.Height(28f))) Application.Quit();
            GUILayout.EndArea();
        }
    }
}
