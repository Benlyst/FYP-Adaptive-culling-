using System.Collections.Generic;
using UnityEngine;

namespace AdaptiveCulling.Culling.Portals
{
    /// <summary>
    /// A convex indoor cell (typically a room) for cell-and-portal culling (Teller &amp; Séquin, 1991).
    /// The cell is an oriented box in the object's local space. Renderers listed in
    /// <see cref="Contents"/> are hidden when the cell is not visible through any portal chain.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PortalCell : MonoBehaviour
    {
        [Tooltip("Size of the room in local space. Used to collect contents.")]
        [SerializeField] private Vector3 size = new Vector3(10f, 4f, 10f);

        [Tooltip("Extra margin added when testing whether the camera is inside the cell, so that standing in a doorway still counts as inside.")]
        [SerializeField, Min(0f)] private float cameraPadding = 0.35f;

        [Tooltip("Renderers culled with this cell. Structural geometry shared between cells (walls) must not be listed.")]
        [SerializeField] private List<Renderer> contents = new List<Renderer>();

        [Tooltip("When enabled, renderers whose bounds lie fully inside the cell are collected at startup.")]
        [SerializeField] private bool autoCollectContents = true;

        private readonly List<Portal> _portals = new List<Portal>();

        public IReadOnlyList<Renderer> Contents => contents;
        public IReadOnlyList<Portal> Portals => _portals;
        public bool ContentsVisible { get; private set; } = true;
        public bool AutoCollectContents => autoCollectContents;
        public Vector3 Size => size;

        internal void Configure(Vector3 cellSize, List<Renderer> cellContents, bool autoCollect)
        {
            size = cellSize;
            contents = cellContents ?? new List<Renderer>();
            autoCollectContents = autoCollect;
        }

        internal void RegisterPortal(Portal portal)
        {
            if (!_portals.Contains(portal)) _portals.Add(portal);
        }

        internal void UnregisterPortal(Portal portal)
        {
            _portals.Remove(portal);
        }

        /// <summary>True when <paramref name="worldPoint"/> is inside the cell, including the camera padding.</summary>
        public bool ContainsCamera(Vector3 worldPoint)
        {
            return ContainsLocal(transform.InverseTransformPoint(worldPoint), cameraPadding);
        }

        /// <summary>True when the world-space bounds lie entirely inside the cell (no padding).</summary>
        public bool FullyContains(Bounds worldBounds)
        {
            Vector3 min = worldBounds.min;
            Vector3 max = worldBounds.max;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? min.x : max.x,
                                         (i & 2) == 0 ? min.y : max.y,
                                         (i & 4) == 0 ? min.z : max.z);
                if (!ContainsLocal(transform.InverseTransformPoint(corner), 0f)) return false;
            }
            return true;
        }

        /// <summary>Adds every renderer fully inside the cell to <see cref="Contents"/>.</summary>
        public void CollectContents(IReadOnlyList<Renderer> candidates)
        {
            contents.Clear();
            for (int i = 0; i < candidates.Count; i++)
            {
                Renderer r = candidates[i];
                if (r != null && FullyContains(r.bounds)) contents.Add(r);
            }
        }

        public void SetContentsVisible(bool visible)
        {
            ContentsVisible = visible;
            for (int i = 0; i < contents.Count; i++)
            {
                Renderer r = contents[i];
                RendererVisibility.SetHidden(r, HideReason.Portal, !visible);
            }
        }

        private bool ContainsLocal(Vector3 local, float padding)
        {
            Vector3 half = size * 0.5f;
            return Mathf.Abs(local.x) <= half.x + padding &&
                   Mathf.Abs(local.y) <= half.y + padding &&
                   Mathf.Abs(local.z) <= half.z + padding;
        }

        private void OnDrawGizmos()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(0.2f, 0.8f, 1f, ContentsVisible ? 0.35f : 0.1f);
            Gizmos.DrawWireCube(Vector3.zero, size);
        }
    }
}
