using System.Collections.Generic;
using AdaptiveCulling.Culling.Portals;
using UnityEditor;
using UnityEngine;

namespace AdaptiveCulling.EditorTools.SceneGeneration
{
    /// <summary>How a generated object participates in culling.</summary>
    internal enum ObjectRole
    {
        /// <summary>Large static geometry: occluder and occludee static, keeps its collider (used by the occlusion estimate).</summary>
        Occluder,
        /// <summary>Small static detail: occludee static only, no collider, on the distance-culled layer.</summary>
        Prop,
        /// <summary>Static surfaces that should never be culled by Unity's occlusion (ground, roads).</summary>
        Surface,
        /// <summary>Moving geometry: not static, keeps its collider so it can act as a moving occluder.</summary>
        Dynamic,
    }

    /// <summary>
    /// Deterministic helpers for procedurally building a test scene. Every random value comes from a
    /// seeded <see cref="System.Random"/>, so regenerating a scene reproduces identical content
    /// (controlled variable: same objects, positions and counts — Thesis Section 3.6.2).
    /// </summary>
    internal sealed class SceneBuilder
    {
        private readonly System.Random _random;

        public MaterialLibrary Materials { get; }
        public DetailMeshes Meshes { get; }
        public int SmallPropsLayer { get; }
        public long TriangleCount { get; private set; }
        public List<Vector3> Waypoints { get; } = new List<Vector3>();
        public List<PortalCell> Cells { get; } = new List<PortalCell>();
        public int ObjectCount { get; private set; }

        public SceneBuilder(int seed, MaterialLibrary materials, DetailMeshes meshes, int smallPropsLayer)
        {
            _random = new System.Random(seed);
            Materials = materials;
            Meshes = meshes;
            SmallPropsLayer = smallPropsLayer;
        }

        public float Range(float min, float max) => min + (float)_random.NextDouble() * (max - min);
        public int RangeInt(int min, int maxExclusive) => _random.Next(min, maxExclusive);
        public bool Chance(float probability) => _random.NextDouble() < probability;
        public T Pick<T>(IReadOnlyList<T> items) => items[_random.Next(items.Count)];

        public Transform Group(string name, Transform parent = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        public GameObject Box(string name, Transform parent, Vector3 localCenter, Vector3 size, Material material, ObjectRole role,
                              Quaternion? localRotation = null)
        {
            return Primitive(PrimitiveType.Cube, name, parent, localCenter, size, material, role, localRotation);
        }

        public GameObject Primitive(PrimitiveType type, string name, Transform parent, Vector3 localPosition, Vector3 scale,
                                    Material material, ObjectRole role, Quaternion? localRotation = null)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = localRotation ?? Quaternion.identity;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = material;

            var filter = go.GetComponent<MeshFilter>();
            Mesh detailed = Meshes?.Get(type);
            if (detailed != null) filter.sharedMesh = detailed;
            TriangleCount += filter.sharedMesh != null ? (long)filter.sharedMesh.GetIndexCount(0) / 3 : 0;

            StaticEditorFlags flags = 0;
            switch (role)
            {
                case ObjectRole.Occluder:
                    flags = StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic;
                    break;
                case ObjectRole.Prop:
                    flags = StaticEditorFlags.OccludeeStatic;
                    go.layer = SmallPropsLayer;
                    Object.DestroyImmediate(go.GetComponent<Collider>());
                    break;
                case ObjectRole.Surface:
                    flags = 0;
                    break;
                case ObjectRole.Dynamic:
                    flags = 0;
                    break;
            }
            GameObjectUtility.SetStaticEditorFlags(go, flags);
            ObjectCount++;
            return go;
        }

        /// <summary>True when the XZ position lies within <paramref name="clearance"/> metres of the camera path.</summary>
        public bool IsNearPath(Vector3 position, float clearance)
        {
            if (Waypoints.Count < 2) return false;
            var p = new Vector2(position.x, position.z);
            float clearanceSq = clearance * clearance;
            for (int i = 1; i < Waypoints.Count; i++)
            {
                var a = new Vector2(Waypoints[i - 1].x, Waypoints[i - 1].z);
                var b = new Vector2(Waypoints[i].x, Waypoints[i].z);
                if (DistanceSqToSegment(p, a, b) < clearanceSq) return true;
            }
            return false;
        }

        /// <summary>
        /// Adds corner points to a polyline so that the Catmull–Rom path makes tight, predictable turns
        /// (e.g. at street intersections) instead of overshooting into buildings.
        /// </summary>
        public void AddCorneredPath(IReadOnlyList<Vector3> corners, float cornerRadius)
        {
            for (int i = 0; i < corners.Count; i++)
            {
                Vector3 c = corners[i];
                bool interior = i > 0 && i < corners.Count - 1;
                if (!interior)
                {
                    Waypoints.Add(c);
                    continue;
                }

                Vector3 toPrev = corners[i - 1] - c;
                Vector3 toNext = corners[i + 1] - c;
                float r = Mathf.Min(cornerRadius, toPrev.magnitude * 0.45f, toNext.magnitude * 0.45f);
                Waypoints.Add(c + toPrev.normalized * r);
                Waypoints.Add(c);
                Waypoints.Add(c + toNext.normalized * r);
            }
        }

        private static float DistanceSqToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lengthSq = ab.sqrMagnitude;
            float t = lengthSq > 0f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / lengthSq) : 0f;
            return (a + ab * t - p).sqrMagnitude;
        }
    }

    /// <summary>Creates (or reuses) URP Lit materials saved as assets so scenes reference them persistently.</summary>
    internal sealed class MaterialLibrary
    {
        private readonly string _folder;
        private readonly Dictionary<string, Material> _cache = new Dictionary<string, Material>();

        public MaterialLibrary(string folder)
        {
            _folder = folder;
        }

        public Material Get(string name, Color color)
        {
            if (_cache.TryGetValue(name, out Material cached)) return cached;

            string path = $"{_folder}/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null)
                {
                    Debug.LogError("[AdaptiveCulling] 'Universal Render Pipeline/Lit' shader not found. Is URP installed?");
                    shader = Shader.Find("Standard");
                }
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }

            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            else material.color = color;
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.2f);
            EditorUtility.SetDirty(material);

            _cache[name] = material;
            return material;
        }
    }
}
