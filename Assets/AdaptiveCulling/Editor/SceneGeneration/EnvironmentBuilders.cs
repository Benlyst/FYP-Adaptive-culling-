using System.Collections.Generic;
using AdaptiveCulling.Culling.Portals;
using AdaptiveCulling.Monitoring;
using AdaptiveCulling.SceneTools;
using UnityEngine;

namespace AdaptiveCulling.EditorTools.SceneGeneration
{
    /// <summary>
    /// Procedural building blocks for the five test scenes in Thesis Section 3.6.1.
    /// All positions are in world space (groups are created at the origin).
    /// </summary>
    internal static class EnvironmentBuilders
    {
        private const float WallHeight = 4f;
        private const float WallThickness = 0.3f;
        private const float DoorWidth = 2f;
        private const float DoorHeight = 3f;
        private const float EyeHeight = 1.7f;

        // ───────────────────────────── Ground ─────────────────────────────

        public static void Ground(SceneBuilder b, Transform parent, Vector3 center, Vector2 size)
        {
            Material ground = b.Materials.Get("Ground", new Color(0.36f, 0.42f, 0.30f));
            b.Box("Ground", parent, center + Vector3.down * 0.1f, new Vector3(size.x, 0.2f, size.y), ground, ObjectRole.Surface);
        }

        // ───────────────────────────── Dense city (3.6.1.1) ─────────────────────────────

        /// <summary>Street line coordinate k (0..n) for a city of n×n blocks centred on <paramref name="originAxis"/>.</summary>
        public static float StreetLine(float originAxis, int n, float pitch, int k) => originAxis + (k - n * 0.5f) * pitch;

        public static void City(SceneBuilder b, Transform parent, Vector3 origin, int blocks, float pitch, float streetWidth,
                                Vector2 heightRange, int propsPerBlock)
        {
            Transform buildings = b.Group("Buildings", parent);
            Transform props = b.Group("Street Props", parent);
            Material[] facades =
            {
                b.Materials.Get("Building_Concrete", new Color(0.62f, 0.61f, 0.58f)),
                b.Materials.Get("Building_Brick", new Color(0.55f, 0.36f, 0.30f)),
                b.Materials.Get("Building_Glass", new Color(0.35f, 0.45f, 0.55f)),
                b.Materials.Get("Building_Sand", new Color(0.76f, 0.70f, 0.56f)),
            };
            Material road = b.Materials.Get("Road", new Color(0.18f, 0.18f, 0.19f));

            float extent = blocks * pitch;
            b.Box("Road Surface", parent, origin + Vector3.up * 0.01f, new Vector3(extent, 0.02f, extent), road, ObjectRole.Surface);

            float maxFootprint = pitch - streetWidth;
            for (int i = 0; i < blocks; i++)
            {
                for (int j = 0; j < blocks; j++)
                {
                    Vector3 center = origin + new Vector3((i - (blocks - 1) * 0.5f) * pitch, 0f, (j - (blocks - 1) * 0.5f) * pitch);
                    float width = b.Range(0.6f, 1f) * maxFootprint;
                    float depth = b.Range(0.6f, 1f) * maxFootprint;
                    float height = b.Range(heightRange.x, heightRange.y);
                    b.Box($"Building_{i:00}_{j:00}", buildings, center + Vector3.up * (height * 0.5f),
                        new Vector3(width, height, depth), b.Pick(facades), ObjectRole.Occluder);

                    float offset = maxFootprint * 0.5f + 1.2f;
                    for (int p = 0; p < propsPerBlock; p++)
                    {
                        float along = b.Range(-maxFootprint * 0.5f, maxFootprint * 0.5f);
                        Vector3 local;
                        switch (b.RangeInt(0, 4))
                        {
                            case 0: local = new Vector3(along, 0f, offset); break;
                            case 1: local = new Vector3(along, 0f, -offset); break;
                            case 2: local = new Vector3(offset, 0f, along); break;
                            default: local = new Vector3(-offset, 0f, along); break;
                        }
                        StreetProp(b, props, center + local, $"Prop_{i:00}_{j:00}_{p}");
                    }
                }
            }
        }

        private static void StreetProp(SceneBuilder b, Transform parent, Vector3 groundPosition, string name)
        {
            Material metal = b.Materials.Get("Prop_Metal", new Color(0.30f, 0.32f, 0.35f));
            Material green = b.Materials.Get("Prop_Green", new Color(0.20f, 0.45f, 0.25f));
            Material wood = b.Materials.Get("Prop_Wood", new Color(0.45f, 0.32f, 0.20f));

            switch (b.RangeInt(0, 4))
            {
                case 0: // bin
                    b.Box(name, parent, groundPosition + Vector3.up * 0.5f, new Vector3(0.6f, 1f, 0.6f), green, ObjectRole.Prop);
                    break;
                case 1: // lamp post
                    b.Primitive(PrimitiveType.Cylinder, name, parent, groundPosition + Vector3.up * 2.5f, new Vector3(0.15f, 2.5f, 0.15f), metal, ObjectRole.Prop);
                    break;
                case 2: // bench
                    b.Box(name, parent, groundPosition + Vector3.up * 0.25f, new Vector3(1.6f, 0.5f, 0.5f), wood, ObjectRole.Prop,
                        Quaternion.Euler(0f, b.Range(0f, 180f), 0f));
                    break;
                default: // bollard
                    b.Primitive(PrimitiveType.Sphere, name, parent, groundPosition + Vector3.up * 0.4f, Vector3.one * 0.6f, metal, ObjectRole.Prop);
                    break;
            }
        }

        // ───────────────────────────── Open field (3.6.1.2) ─────────────────────────────

        public static void Field(SceneBuilder b, Transform parent, Rect area, int propCount, int largeOccluders, float pathClearance,
                                 Rect? exclusion = null)
        {
            Transform props = b.Group("Field Props", parent);
            Transform rocks = b.Group("Large Rocks", parent);
            Material rock = b.Materials.Get("Rock", new Color(0.50f, 0.48f, 0.45f));
            Material bush = b.Materials.Get("Bush", new Color(0.25f, 0.45f, 0.18f));
            Material bark = b.Materials.Get("Bark", new Color(0.35f, 0.25f, 0.15f));
            Material leaves = b.Materials.Get("Leaves", new Color(0.18f, 0.38f, 0.15f));

            int placed = 0;
            for (int guard = 0; placed < largeOccluders && guard < largeOccluders * 50; guard++)
            {
                var position = new Vector3(b.Range(area.xMin, area.xMax), 0f, b.Range(area.yMin, area.yMax));
                if (b.IsNearPath(position, 40f) || IsExcluded(position, exclusion)) continue;
                var size = new Vector3(b.Range(20f, 45f), b.Range(8f, 20f), b.Range(20f, 45f));
                b.Box($"Mesa_{placed:00}", rocks, position + Vector3.up * (size.y * 0.5f), size, rock, ObjectRole.Occluder,
                    Quaternion.Euler(0f, b.Range(0f, 90f), 0f));
                placed++;
            }

            placed = 0;
            for (int guard = 0; placed < propCount && guard < propCount * 20; guard++)
            {
                var position = new Vector3(b.Range(area.xMin, area.xMax), 0f, b.Range(area.yMin, area.yMax));
                if (b.IsNearPath(position, pathClearance) || IsExcluded(position, exclusion)) continue;

                string name = $"FieldProp_{placed:0000}";
                switch (b.RangeInt(0, 3))
                {
                    case 0:
                    {
                        float s = b.Range(0.4f, 2f);
                        b.Primitive(PrimitiveType.Sphere, name, props, position + Vector3.up * (s * 0.3f),
                            new Vector3(s, s * 0.7f, s * b.Range(0.7f, 1.3f)), rock, ObjectRole.Prop);
                        break;
                    }
                    case 1:
                    {
                        float s = b.Range(1f, 2.5f);
                        b.Primitive(PrimitiveType.Sphere, name, props, position + Vector3.up * (s * 0.4f), Vector3.one * s, bush, ObjectRole.Prop);
                        break;
                    }
                    default:
                    {
                        float h = b.Range(3f, 6f);
                        b.Primitive(PrimitiveType.Cylinder, name + "_Trunk", props, position + Vector3.up * (h * 0.5f),
                            new Vector3(0.35f, h * 0.5f, 0.35f), bark, ObjectRole.Prop);
                        float crown = b.Range(2.5f, 4f);
                        b.Primitive(PrimitiveType.Sphere, name + "_Crown", props, position + Vector3.up * (h + crown * 0.3f),
                            Vector3.one * crown, leaves, ObjectRole.Prop);
                        break;
                    }
                }
                placed++;
            }
        }

        private static bool IsExcluded(Vector3 position, Rect? exclusion)
        {
            return exclusion.HasValue && exclusion.Value.Contains(new Vector2(position.x, position.z));
        }

        // ───────────────────────────── Highway (3.6.1.3) ─────────────────────────────

        public static void Highway(SceneBuilder b, Transform parent, Vector3 center, float length, int lanesPerDirection,
                                   int vehiclesPerLane, int roadsideBuildings, float pathClearance)
        {
            const float laneWidth = 3.5f;
            const float medianWidth = 2f;

            Transform root = b.Group("Highway", parent);
            Transform traffic = b.Group("Traffic", root);
            Transform roadside = b.Group("Roadside", root);

            Material asphalt = b.Materials.Get("Asphalt", new Color(0.16f, 0.16f, 0.17f));
            Material barrier = b.Materials.Get("Barrier", new Color(0.70f, 0.70f, 0.68f));
            Material metal = b.Materials.Get("Prop_Metal", new Color(0.30f, 0.32f, 0.35f));
            Material[] carPaints =
            {
                b.Materials.Get("Car_Red", new Color(0.70f, 0.12f, 0.10f)),
                b.Materials.Get("Car_Blue", new Color(0.12f, 0.25f, 0.65f)),
                b.Materials.Get("Car_White", new Color(0.90f, 0.90f, 0.88f)),
                b.Materials.Get("Car_Black", new Color(0.08f, 0.08f, 0.09f)),
                b.Materials.Get("Car_Yellow", new Color(0.85f, 0.70f, 0.10f)),
            };
            Material truckPaint = b.Materials.Get("Truck", new Color(0.80f, 0.78f, 0.72f));
            Material glass = b.Materials.Get("Car_Glass", new Color(0.10f, 0.14f, 0.18f));
            Material[] facades =
            {
                b.Materials.Get("Building_Concrete", new Color(0.62f, 0.61f, 0.58f)),
                b.Materials.Get("Building_Brick", new Color(0.55f, 0.36f, 0.30f)),
            };

            float roadWidth = lanesPerDirection * laneWidth * 2f + medianWidth;
            b.Box("Road", root, center + Vector3.up * 0.01f, new Vector3(roadWidth, 0.02f, length), asphalt, ObjectRole.Surface);
            b.Box("Median Barrier", root, center + Vector3.up * 0.45f, new Vector3(0.5f, 0.9f, length), barrier, ObjectRole.Occluder);

            for (int direction = -1; direction <= 1; direction += 2)
            {
                Vector3 forward = direction > 0 ? Vector3.forward : Vector3.back;
                for (int lane = 0; lane < lanesPerDirection; lane++)
                {
                    float x = center.x + direction * (medianWidth * 0.5f + laneWidth * (lane + 0.5f));
                    Vector3 laneStart = new Vector3(x, 0f, center.z) - forward * (length * 0.5f);
                    float laneSpeed = 14f + lane * 5f + b.Range(-1f, 1f);
                    float spacing = length / vehiclesPerLane;

                    for (int v = 0; v < vehiclesPerLane; v++)
                    {
                        float offset = (v + b.Range(0f, 0.5f)) * spacing;
                        bool truck = b.Chance(0.3f);
                        var vehicle = new GameObject(truck ? $"Truck_{direction}_{lane}_{v:00}" : $"Car_{direction}_{lane}_{v:00}");
                        vehicle.transform.SetParent(traffic, false);
                        vehicle.transform.SetPositionAndRotation(laneStart + forward * offset, Quaternion.LookRotation(forward));

                        if (truck)
                        {
                            b.Box("Trailer", vehicle.transform, new Vector3(0f, 2.2f, -1f), new Vector3(2.5f, 3.6f, 10f), truckPaint, ObjectRole.Dynamic);
                            b.Box("Cab", vehicle.transform, new Vector3(0f, 1.6f, 5.2f), new Vector3(2.4f, 2.6f, 2.2f), b.Pick(carPaints), ObjectRole.Dynamic);
                        }
                        else
                        {
                            Material paint = b.Pick(carPaints);
                            b.Box("Body", vehicle.transform, new Vector3(0f, 0.65f, 0f), new Vector3(1.9f, 0.9f, 4.6f), paint, ObjectRole.Dynamic);
                            b.Box("Cabin", vehicle.transform, new Vector3(0f, 1.4f, -0.2f), new Vector3(1.6f, 0.65f, 2.4f), glass, ObjectRole.Dynamic);
                        }

                        vehicle.AddComponent<DynamicObject>();
                        vehicle.AddComponent<LinearMover>().Configure(forward, laneSpeed, length, offset);
                        var body = vehicle.AddComponent<Rigidbody>();
                        body.isKinematic = true;
                        body.useGravity = false;
                    }
                }
            }

            // Roadside buildings and lamp posts.
            float edge = roadWidth * 0.5f;
            int placed = 0;
            for (int guard = 0; placed < roadsideBuildings && guard < roadsideBuildings * 50; guard++)
            {
                int side = b.Chance(0.5f) ? 1 : -1;
                var size = new Vector3(b.Range(12f, 30f), b.Range(10f, 45f), b.Range(12f, 30f));
                var position = new Vector3(center.x + side * (edge + 12f + size.x * 0.5f + b.Range(0f, 30f)), 0f,
                                           center.z + b.Range(-length * 0.5f, length * 0.5f));
                if (b.IsNearPath(position, pathClearance + Mathf.Max(size.x, size.z) * 0.5f)) continue;
                b.Box($"Roadside_Building_{placed:00}", roadside, position + Vector3.up * (size.y * 0.5f), size, b.Pick(facades), ObjectRole.Occluder);
                placed++;
            }

            for (float z = -length * 0.5f; z <= length * 0.5f; z += 25f)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    var position = new Vector3(center.x + side * (edge + 1.5f), 0f, center.z + z);
                    if (b.IsNearPath(position, 2f)) continue;
                    b.Primitive(PrimitiveType.Cylinder, $"Lamp_{side}_{z:0}", roadside, position + Vector3.up * 4f,
                        new Vector3(0.2f, 4f, 0.2f), metal, ObjectRole.Prop);
                }
            }
        }

        // ───────────────────────────── Indoor complex (3.6.1.4) ─────────────────────────────

        /// <summary>
        /// Builds an nx × nz grid of rooms with a doorway in every interior wall, an entrance in the
        /// south wall of room (0,0) and an exit in the north wall of room (nx−1, nz−1). Each room is a
        /// <see cref="PortalCell"/>; each doorway is a <see cref="Portal"/>. Appends a camera route that
        /// enters, walks a staircase of rooms and leaves.
        /// </summary>
        public static void IndoorComplex(SceneBuilder b, Transform parent, Vector3 southWestCorner, int nx, int nz, float roomSize,
                                         int furniturePerRoom, List<Vector3> route)
        {
            Transform root = b.Group("Indoor Complex", parent);
            Transform structure = b.Group("Structure", root);
            Transform cellsRoot = b.Group("Cells", root);
            Transform portalsRoot = b.Group("Portals", root);

            Material wall = b.Materials.Get("Wall", new Color(0.82f, 0.80f, 0.76f));
            Material roof = b.Materials.Get("Roof", new Color(0.40f, 0.30f, 0.28f));
            Material floor = b.Materials.Get("Floor", new Color(0.55f, 0.45f, 0.35f));
            Material[] furniture =
            {
                b.Materials.Get("Furniture_Oak", new Color(0.55f, 0.40f, 0.25f)),
                b.Materials.Get("Furniture_Fabric", new Color(0.30f, 0.35f, 0.50f)),
                b.Materials.Get("Furniture_White", new Color(0.85f, 0.85f, 0.82f)),
                b.Materials.Get("Furniture_Metal", new Color(0.35f, 0.36f, 0.38f)),
            };

            Vector3 c0 = southWestCorner;
            var cells = new PortalCell[nx, nz];

            // Rooms: floor + furniture, registered as cell contents.
            for (int i = 0; i < nx; i++)
            {
                for (int j = 0; j < nz; j++)
                {
                    Vector3 roomCenter = RoomCenter(c0, roomSize, i, j);
                    var contents = new List<Renderer>();
                    Transform roomGroup = b.Group($"Room_{i}_{j}", root);

                    contents.Add(b.Box("Floor", roomGroup, roomCenter + Vector3.up * 0.05f,
                        new Vector3(roomSize - WallThickness, 0.1f, roomSize - WallThickness), floor, ObjectRole.Surface).GetComponent<Renderer>());

                    float half = roomSize * 0.5f - 1f;
                    int placed = 0;
                    for (int guard = 0; placed < furniturePerRoom && guard < furniturePerRoom * 20; guard++)
                    {
                        float dx = b.Range(-half, half);
                        float dz = b.Range(-half, half);
                        if (Mathf.Abs(dx) < 1.6f || Mathf.Abs(dz) < 1.6f) continue; // keep the walking cross clear
                        var size = new Vector3(b.Range(0.4f, 1.6f), b.Range(0.4f, 2.0f), b.Range(0.4f, 1.6f));
                        GameObject item = b.Box($"Furniture_{placed:000}", roomGroup, roomCenter + new Vector3(dx, size.y * 0.5f, dz), size,
                            b.Pick(furniture), ObjectRole.Prop, Quaternion.Euler(0f, b.Range(0f, 90f), 0f));
                        contents.Add(item.GetComponent<Renderer>());
                        placed++;
                    }

                    var cellObject = new GameObject($"Cell_{i}_{j}");
                    cellObject.transform.SetParent(cellsRoot, false);
                    cellObject.transform.position = roomCenter + Vector3.up * (WallHeight * 0.5f);
                    PortalCell cell = cellObject.AddComponent<PortalCell>();
                    cell.Configure(new Vector3(roomSize, WallHeight, roomSize), contents, false);
                    cells[i, j] = cell;
                    b.Cells.Add(cell);
                }
            }

            // Walls along Z (constant x).
            for (int k = 0; k <= nx; k++)
            {
                for (int j = 0; j < nz; j++)
                {
                    Vector3 start = c0 + new Vector3(k * roomSize, 0f, j * roomSize);
                    bool interior = k > 0 && k < nx;
                    Wall(b, structure, start, start + Vector3.forward * roomSize, interior, wall, $"Wall_X{k}_{j}");
                    if (interior)
                    {
                        CreatePortal(b, portalsRoot, $"Portal_X{k}_{j}", start + new Vector3(0f, DoorHeight * 0.5f, roomSize * 0.5f),
                            Quaternion.LookRotation(Vector3.right), cells[k - 1, j], cells[k, j]);
                    }
                }
            }

            // Walls along X (constant z), with the entrance and exit.
            for (int j = 0; j <= nz; j++)
            {
                for (int i = 0; i < nx; i++)
                {
                    Vector3 start = c0 + new Vector3(i * roomSize, 0f, j * roomSize);
                    bool interior = j > 0 && j < nz;
                    bool entrance = j == 0 && i == 0;
                    bool exit = j == nz && i == nx - 1;
                    Wall(b, structure, start, start + Vector3.right * roomSize, interior || entrance || exit, wall, $"Wall_Z{j}_{i}");

                    Vector3 doorCenter = start + new Vector3(roomSize * 0.5f, DoorHeight * 0.5f, 0f);
                    if (interior)
                        CreatePortal(b, portalsRoot, $"Portal_Z{j}_{i}", doorCenter, Quaternion.identity, cells[i, j - 1], cells[i, j]);
                    else if (entrance)
                        CreatePortal(b, portalsRoot, "Portal_Entrance", doorCenter, Quaternion.identity, cells[0, 0], null);
                    else if (exit)
                        CreatePortal(b, portalsRoot, "Portal_Exit", doorCenter, Quaternion.identity, cells[nx - 1, nz - 1], null);
                }
            }

            b.Box("Roof", structure, c0 + new Vector3(nx * roomSize * 0.5f, WallHeight + 0.15f, nz * roomSize * 0.5f),
                new Vector3(nx * roomSize + WallThickness, 0.3f, nz * roomSize + WallThickness), roof, ObjectRole.Occluder);

            // Camera route: outside → entrance → staircase of rooms → exit → outside.
            Vector3 eye = Vector3.up * EyeHeight;
            Vector3 entranceDoor = c0 + new Vector3(roomSize * 0.5f, 0f, 0f);
            Vector3 exitDoor = c0 + new Vector3((nx - 0.5f) * roomSize, 0f, nz * roomSize);

            route.Add(entranceDoor + Vector3.back * 25f + eye);
            route.Add(entranceDoor + Vector3.back * 6f + eye);
            route.Add(entranceDoor + eye);

            int ci = 0, cj = 0, step = 0;
            route.Add(RoomCenter(c0, roomSize, ci, cj) + eye);
            while (ci < nx - 1 || cj < nz - 1)
            {
                bool moveEast = ci < nx - 1 && (step % 2 == 0 || cj == nz - 1);
                if (moveEast)
                {
                    route.Add(c0 + new Vector3((ci + 1) * roomSize, 0f, (cj + 0.5f) * roomSize) + eye);
                    ci++;
                }
                else
                {
                    route.Add(c0 + new Vector3((ci + 0.5f) * roomSize, 0f, (cj + 1) * roomSize) + eye);
                    cj++;
                }
                route.Add(RoomCenter(c0, roomSize, ci, cj) + eye);
                step++;
            }

            route.Add(exitDoor + eye);
            route.Add(exitDoor + Vector3.forward * 6f + eye);
            route.Add(exitDoor + Vector3.forward * 25f + eye);
        }

        private static Vector3 RoomCenter(Vector3 c0, float roomSize, int i, int j)
        {
            return c0 + new Vector3((i + 0.5f) * roomSize, 0f, (j + 0.5f) * roomSize);
        }

        private static void Wall(SceneBuilder b, Transform parent, Vector3 start, Vector3 end, bool door, Material material, string name)
        {
            Vector3 direction = end - start;
            float length = direction.magnitude;
            direction /= length;
            bool alongX = Mathf.Abs(direction.x) > 0.5f;

            Vector3 Size(float l, float h) => alongX ? new Vector3(l, h, WallThickness) : new Vector3(WallThickness, h, l);

            if (!door)
            {
                b.Box(name, parent, (start + end) * 0.5f + Vector3.up * (WallHeight * 0.5f), Size(length, WallHeight), material, ObjectRole.Occluder);
                return;
            }

            float side = (length - DoorWidth) * 0.5f;
            b.Box(name + "_A", parent, start + direction * (side * 0.5f) + Vector3.up * (WallHeight * 0.5f), Size(side, WallHeight), material, ObjectRole.Occluder);
            b.Box(name + "_B", parent, end - direction * (side * 0.5f) + Vector3.up * (WallHeight * 0.5f), Size(side, WallHeight), material, ObjectRole.Occluder);
            float lintel = WallHeight - DoorHeight;
            b.Box(name + "_Lintel", parent, (start + end) * 0.5f + Vector3.up * (DoorHeight + lintel * 0.5f), Size(DoorWidth, lintel), material, ObjectRole.Occluder);
        }

        private static void CreatePortal(SceneBuilder b, Transform parent, string name, Vector3 position, Quaternion rotation,
                                         PortalCell a, PortalCell c)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(position, rotation);
            go.AddComponent<Portal>().Configure(a, c, new Vector2(DoorWidth, DoorHeight));
        }

        // ───────────────────────────── Scattered outdoor dressing ─────────────────────────────

        public static void Houses(SceneBuilder b, Transform parent, Rect area, int count, Rect exclusion, float pathClearance)
        {
            Transform root = b.Group("Houses", parent);
            Material[] walls =
            {
                b.Materials.Get("House_Cream", new Color(0.85f, 0.80f, 0.68f)),
                b.Materials.Get("House_Grey", new Color(0.60f, 0.60f, 0.62f)),
            };

            int placed = 0;
            for (int guard = 0; placed < count && guard < count * 50; guard++)
            {
                var position = new Vector3(b.Range(area.xMin, area.xMax), 0f, b.Range(area.yMin, area.yMax));
                if (exclusion.Contains(new Vector2(position.x, position.z))) continue;
                if (b.IsNearPath(position, pathClearance)) continue;
                var size = new Vector3(b.Range(8f, 16f), b.Range(5f, 10f), b.Range(8f, 16f));
                b.Box($"House_{placed:00}", root, position + Vector3.up * (size.y * 0.5f), size, b.Pick(walls), ObjectRole.Occluder);
                placed++;
            }
        }
    }
}
