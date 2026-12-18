using System.Collections;
using System.Globalization;
using System.IO;
using AdaptiveCulling.CameraPaths;
using AdaptiveCulling.Controller;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AdaptiveCulling.Benchmark
{
    /// <summary>
    /// Image-correctness check: holds the camera at fixed points on the path and saves one screenshot per
    /// configuration at each point. <c>Tools/analysis/compare_images.py</c> then compares each one with C1.
    /// Time is frozen for the whole check, so moving traffic is in the same place in every image.
    /// </summary>
    /// <remarks>
    /// Because nothing moves, C6 chooses as it would for a static scene. The GPU occlusion sets it can use
    /// while objects move are covered by C3 and C8.
    /// </remarks>
    internal static class VisualCheck
    {
        private const int Points = 10;

        // Enough frames for GPU occlusion (which uses earlier depth) and the culling groups to settle.
        private const int SettleFrames = 30;

        public static IEnumerator Run(AdaptiveCullingController controller, CameraPathFollower path, string outputDirectory)
        {
            string folder = string.IsNullOrEmpty(outputDirectory)
                ? Path.Combine(Application.persistentDataPath, "VisualCheck")
                : outputDirectory;
            Directory.CreateDirectory(folder);
            string scene = SceneManager.GetActiveScene().name;

            float originalTimeScale = Time.timeScale;
            Time.timeScale = 0f;

            for (int p = 0; p < Points; p++)
            {
                path.HoldAt((p + 0.5f) / Points);
                for (int c = 0; c < CullingConfigurationExtensions.Count; c++)
                {
                    var configuration = (CullingConfiguration)c;
                    if (!configuration.IsApplicable(controller.MethodController.Capabilities)) continue;

                    // Wait a frame first so the scene inputs are read from the new camera position.
                    yield return null;
                    controller.SetConfiguration(configuration);
                    for (int i = 0; i < SettleFrames; i++) yield return null;
                    yield return new WaitForEndOfFrame();

                    Texture2D image = ScreenCapture.CaptureScreenshotAsTexture();
                    string file = string.Format(CultureInfo.InvariantCulture, "{0}_p{1:00}_{2}.png", scene, p, configuration.Code());
                    File.WriteAllBytes(Path.Combine(folder, file), image.EncodeToPNG());
                    Object.Destroy(image);
                }
            }

            Time.timeScale = originalTimeScale;
            Debug.Log($"[AdaptiveCulling] Visual check saved to {folder}");
        }
    }
}
