using System.Collections.Generic;
using UnityEngine;

namespace AdaptiveCulling.Culling.Portals
{
    /// <summary>
    /// Runtime cell-and-portal visibility (Teller &amp; Séquin, 1991), using the screen-space
    /// rectangle narrowing of Luebke &amp; Georges (1995): starting from the camera's cell, the
    /// system recursively traverses portals whose projected rectangle overlaps the current view
    /// rectangle, narrowing the rectangle at every step. Contents of cells that are not reached are
    /// hidden with <see cref="Renderer.forceRenderingOff"/>.
    /// </summary>
    /// <remarks>
    /// Visibility is recomputed in <c>LateUpdate</c> so it reflects the camera position after
    /// movement scripts have run. When the camera is outside every cell, all cells are shown.
    /// </remarks>
    [DefaultExecutionOrder(1000)]
    [DisallowMultipleComponent]
    public sealed class PortalCullingSystem : MonoBehaviour
    {
        private static readonly Rect FullViewport = new Rect(0f, 0f, 1f, 1f);

        [SerializeField] private Camera targetCamera;

        [Tooltip("Maximum number of portals traversed along any one path.")]
        [SerializeField, Range(1, 32)] private int maxPortalDepth = 8;

        private readonly HashSet<PortalCell> _visible = new HashSet<PortalCell>();
        private readonly List<PortalCell> _path = new List<PortalCell>(32);
        private readonly Vector3[] _corners = new Vector3[4];
        private PortalCell[] _cells;

        /// <summary>True while portal culling is applied (set by the culling method controller).</summary>
        public bool CullingActive { get; private set; }

        /// <summary>All cells in the scene. Found on first use, so other components can query this from their own Awake.</summary>
        public IReadOnlyList<PortalCell> Cells
        {
            get
            {
                EnsureCells();
                return _cells;
            }
        }
        public PortalCell CurrentCell { get; private set; }
        public int VisibleCellCount { get; private set; }

        internal void Configure(Camera cameraToUse)
        {
            targetCamera = cameraToUse;
        }

        private void Awake()
        {
            if (targetCamera == null) targetCamera = Camera.main;
            EnsureCells();
        }

        private void EnsureCells()
        {
            if (_cells != null) return;
            _cells = FindObjectsByType<PortalCell>(FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID);
        }

        private void Start()
        {
            EnsureCells();
            bool anyAutoCollect = false;
            foreach (PortalCell cell in _cells) anyAutoCollect |= cell.AutoCollectContents;
            if (!anyAutoCollect) return;

            Renderer[] all = FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (PortalCell cell in _cells)
            {
                if (cell.AutoCollectContents) cell.CollectContents(all);
            }
        }

        private void OnDisable()
        {
            ShowAll();
            CurrentCell = null;
        }

        /// <summary>Enables or disables portal culling. Disabling restores every cell's contents.</summary>
        public void SetCullingActive(bool active)
        {
            CullingActive = active;
            if (!active)
            {
                ShowAll();
                CurrentCell = null;
            }
        }

        /// <summary>Returns the cell containing <paramref name="worldPoint"/>, or null when outdoors.</summary>
        public PortalCell FindCell(Vector3 worldPoint)
        {
            EnsureCells();
            for (int i = 0; i < _cells.Length; i++)
            {
                if (_cells[i] != null && _cells[i].ContainsCamera(worldPoint)) return _cells[i];
            }
            return null;
        }

        private void LateUpdate()
        {
            if (!CullingActive || targetCamera == null) return;
            UpdateVisibility();
        }

        private void UpdateVisibility()
        {
            EnsureCells();
            CurrentCell = FindCell(targetCamera.transform.position);
            if (CurrentCell == null)
            {
                ShowAll();
                return;
            }

            _visible.Clear();
            _path.Clear();
            Traverse(CurrentCell, FullViewport, 0);

            VisibleCellCount = _visible.Count;
            for (int i = 0; i < _cells.Length; i++)
            {
                PortalCell cell = _cells[i];
                bool visible = _visible.Contains(cell);
                if (cell.ContentsVisible != visible) cell.SetContentsVisible(visible);
            }
        }

        private void Traverse(PortalCell cell, Rect clip, int depth)
        {
            _visible.Add(cell);
            if (depth >= maxPortalDepth) return;

            _path.Add(cell);
            IReadOnlyList<Portal> portals = cell.Portals;
            for (int i = 0; i < portals.Count; i++)
            {
                Portal portal = portals[i];
                PortalCell next = portal.GetOther(cell);
                if (next == null || _path.Contains(next)) continue;

                if (TryProjectPortal(portal, clip, out Rect narrowed))
                {
                    Traverse(next, narrowed, depth + 1);
                }
            }
            _path.RemoveAt(_path.Count - 1);
        }

        /// <summary>
        /// Projects the portal to viewport space and intersects it with <paramref name="clip"/>.
        /// If the portal straddles the near plane the current rectangle is kept (conservative).
        /// </summary>
        private bool TryProjectPortal(Portal portal, Rect clip, out Rect result)
        {
            portal.GetWorldCorners(_corners);

            float near = targetCamera.nearClipPlane;
            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;
            int inFront = 0;

            for (int i = 0; i < 4; i++)
            {
                Vector3 v = targetCamera.WorldToViewportPoint(_corners[i]);
                if (v.z <= near) continue;
                inFront++;
                if (v.x < minX) minX = v.x;
                if (v.y < minY) minY = v.y;
                if (v.x > maxX) maxX = v.x;
                if (v.y > maxY) maxY = v.y;
            }

            if (inFront == 0)
            {
                result = default;
                return false; // entirely behind the camera
            }

            if (inFront < 4)
            {
                result = clip; // straddles the near plane: keep the current rectangle
                return true;
            }

            float xMin = Mathf.Max(minX, clip.xMin);
            float yMin = Mathf.Max(minY, clip.yMin);
            float xMax = Mathf.Min(maxX, clip.xMax);
            float yMax = Mathf.Min(maxY, clip.yMax);
            if (xMin >= xMax || yMin >= yMax)
            {
                result = default;
                return false;
            }

            result = Rect.MinMaxRect(xMin, yMin, xMax, yMax);
            return true;
        }

        private void ShowAll()
        {
            EnsureCells();
            for (int i = 0; i < _cells.Length; i++)
            {
                PortalCell cell = _cells[i];
                if (cell != null && !cell.ContentsVisible) cell.SetContentsVisible(true);
            }
            VisibleCellCount = _cells.Length;
        }
    }
}
