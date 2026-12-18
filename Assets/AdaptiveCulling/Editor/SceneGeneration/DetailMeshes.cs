using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace AdaptiveCulling.EditorTools.SceneGeneration
{
    /// <summary>
    /// Geometric complexity of generated objects. Unity's primitives are extremely cheap (a cube is
    /// 12 triangles), so with the GPU Resident Drawer batching them the GPU barely works and culling
    /// has little to save. Higher levels replace each primitive with a tessellated mesh of the same
    /// shape and size so per-object cost resembles typical game assets.
    /// </summary>
    public enum MeshDetail
    {
        /// <summary>Unity primitives: cube 12, sphere 768, cylinder 80 triangles.</summary>
        Primitive = 0,
        /// <summary>About 0.8–1.5k triangles per object.</summary>
        Medium = 1,
        /// <summary>About 3–7k triangles per object.</summary>
        High = 2,
    }

    /// <summary>Builds and caches tessellated replacements for Unity's cube, sphere and cylinder primitives.</summary>
    internal sealed class DetailMeshes
    {
        private readonly string _folder;
        private readonly MeshDetail _detail;
        private readonly Dictionary<PrimitiveType, Mesh> _cache = new Dictionary<PrimitiveType, Mesh>();

        public DetailMeshes(string folder, MeshDetail detail)
        {
            _folder = folder;
            _detail = detail;
        }

        /// <summary>Returns the replacement mesh, or null to keep Unity's primitive.</summary>
        public Mesh Get(PrimitiveType type)
        {
            if (_detail == MeshDetail.Primitive) return null;
            if (_cache.TryGetValue(type, out Mesh cached)) return cached;

            bool high = _detail == MeshDetail.High;
            Mesh mesh;
            switch (type)
            {
                case PrimitiveType.Cube: mesh = BuildCube(high ? 20 : 8); break;
                case PrimitiveType.Sphere: mesh = BuildSphere(high ? 72 : 32, high ? 48 : 24); break;
                case PrimitiveType.Cylinder: mesh = BuildCylinder(high ? 64 : 32, high ? 24 : 10); break;
                default: return null;
            }

            mesh.name = $"{type}_{_detail}";
            string path = $"{_folder}/{mesh.name}.asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                Object.DestroyImmediate(mesh);
                mesh = existing;
            }
            else
            {
                AssetDatabase.CreateAsset(mesh, path);
            }

            _cache[type] = mesh;
            return mesh;
        }

        // ── Builders (unit-sized, centred, matching Unity's primitives) ──

        /// <summary>1×1×1 cube, each face subdivided into segments × segments quads.</summary>
        private static Mesh BuildCube(int segments)
        {
            var b = new MeshData();
            Vector3[] normals = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
            foreach (Vector3 n in normals)
            {
                Vector3 u = Mathf.Abs(n.y) > 0.5f ? Vector3.right : Vector3.up;
                Vector3 v = Vector3.Cross(n, u);
                int start = b.vertices.Count;
                for (int j = 0; j <= segments; j++)
                {
                    for (int i = 0; i <= segments; i++)
                    {
                        float x = i / (float)segments - 0.5f;
                        float y = j / (float)segments - 0.5f;
                        b.Add(n * 0.5f + u * x + v * y, n);
                    }
                }
                b.Grid(start, segments, segments);
            }
            return b.ToMesh();
        }

        /// <summary>Sphere of radius 0.5 with the given longitude and latitude segments.</summary>
        private static Mesh BuildSphere(int longitude, int latitude)
        {
            var b = new MeshData();
            for (int j = 0; j <= latitude; j++)
            {
                float theta = Mathf.PI * j / latitude;
                for (int i = 0; i <= longitude; i++)
                {
                    float phi = 2f * Mathf.PI * i / longitude;
                    var dir = new Vector3(Mathf.Sin(theta) * Mathf.Cos(phi), Mathf.Cos(theta), Mathf.Sin(theta) * Mathf.Sin(phi));
                    b.Add(dir * 0.5f, dir);
                }
            }
            b.Grid(0, longitude, latitude);
            return b.ToMesh();
        }

        /// <summary>Cylinder of radius 0.5 and height 2 (like Unity's), with capped ends.</summary>
        private static Mesh BuildCylinder(int segments, int rings)
        {
            var b = new MeshData();
            for (int j = 0; j <= rings; j++)
            {
                float y = -1f + 2f * j / rings;
                for (int i = 0; i <= segments; i++)
                {
                    float a = 2f * Mathf.PI * i / segments;
                    var n = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    b.Add(new Vector3(n.x * 0.5f, y, n.z * 0.5f), n);
                }
            }
            b.Grid(0, segments, rings);

            for (int side = -1; side <= 1; side += 2)
            {
                var n = new Vector3(0f, side, 0f);
                int centre = b.Add(new Vector3(0f, side, 0f), n);
                int ring = b.vertices.Count;
                for (int i = 0; i <= segments; i++)
                {
                    float a = 2f * Mathf.PI * i / segments;
                    b.Add(new Vector3(Mathf.Cos(a) * 0.5f, side, Mathf.Sin(a) * 0.5f), n);
                }
                for (int i = 0; i < segments; i++) b.Triangle(centre, ring + i, ring + i + 1);
            }
            return b.ToMesh();
        }

        /// <summary>Accumulates vertices and triangles, orienting every triangle to face along its vertex normal.</summary>
        private sealed class MeshData
        {
            public readonly List<Vector3> vertices = new List<Vector3>();
            private readonly List<Vector3> _normals = new List<Vector3>();
            private readonly List<int> _triangles = new List<int>();

            public int Add(Vector3 position, Vector3 normal)
            {
                vertices.Add(position);
                _normals.Add(normal);
                return vertices.Count - 1;
            }

            /// <summary>Triangulates a (columns+1) × (rows+1) vertex grid starting at <paramref name="start"/>.</summary>
            public void Grid(int start, int columns, int rows)
            {
                int stride = columns + 1;
                for (int j = 0; j < rows; j++)
                {
                    for (int i = 0; i < columns; i++)
                    {
                        int a = start + j * stride + i;
                        int b = a + 1;
                        int c = a + stride;
                        int d = c + 1;
                        Triangle(a, c, b);
                        Triangle(b, c, d);
                    }
                }
            }

            public void Triangle(int a, int b, int c)
            {
                Vector3 pa = vertices[a], pb = vertices[b], pc = vertices[c];
                Vector3 faceNormal = Vector3.Cross(pb - pa, pc - pa);
                if (faceNormal.sqrMagnitude < 1e-12f) return; // degenerate (sphere poles)

                // Unity treats a triangle as front-facing when Cross(b - a, c - a) points towards the viewer.
                Vector3 expected = _normals[a] + _normals[b] + _normals[c];
                if (Vector3.Dot(faceNormal, expected) < 0f)
                {
                    _triangles.Add(a);
                    _triangles.Add(c);
                    _triangles.Add(b);
                }
                else
                {
                    _triangles.Add(a);
                    _triangles.Add(b);
                    _triangles.Add(c);
                }
            }

            public Mesh ToMesh()
            {
                var mesh = new Mesh
                {
                    indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                };
                mesh.SetVertices(vertices);
                mesh.SetNormals(_normals);
                mesh.SetTriangles(_triangles, 0);
                mesh.RecalculateBounds();
                mesh.UploadMeshData(false);
                return mesh;
            }
        }
    }
}
