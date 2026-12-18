using UnityEngine;

namespace AdaptiveCulling.Culling.Portals
{
    /// <summary>
    /// A rectangular opening (doorway) connecting two <see cref="PortalCell"/>s. The rectangle lies in
    /// the object's local XY plane, centred on its position. Either cell may be null for an opening to
    /// the outdoors.
    /// </summary>
    public sealed class Portal : MonoBehaviour
    {
        [SerializeField] private PortalCell cellA;
        [SerializeField] private PortalCell cellB;
        [SerializeField] private Vector2 size = new Vector2(2f, 3f);

        public PortalCell CellA => cellA;
        public PortalCell CellB => cellB;
        public Vector2 Size => size;

        internal void Configure(PortalCell a, PortalCell b, Vector2 openingSize)
        {
            if (isActiveAndEnabled) Unregister();
            cellA = a;
            cellB = b;
            size = openingSize;
            if (isActiveAndEnabled) Register();
        }

        /// <summary>Returns the cell on the other side of the portal, or null for the outdoors.</summary>
        public PortalCell GetOther(PortalCell from)
        {
            if (from == cellA) return cellB;
            if (from == cellB) return cellA;
            return null;
        }

        /// <summary>Writes the four world-space corners of the opening into <paramref name="corners"/>.</summary>
        public void GetWorldCorners(Vector3[] corners)
        {
            float hx = size.x * 0.5f;
            float hy = size.y * 0.5f;
            corners[0] = transform.TransformPoint(new Vector3(-hx, -hy, 0f));
            corners[1] = transform.TransformPoint(new Vector3(hx, -hy, 0f));
            corners[2] = transform.TransformPoint(new Vector3(hx, hy, 0f));
            corners[3] = transform.TransformPoint(new Vector3(-hx, hy, 0f));
        }

        private void OnEnable() => Register();
        private void OnDisable() => Unregister();

        private void Register()
        {
            if (cellA != null) cellA.RegisterPortal(this);
            if (cellB != null) cellB.RegisterPortal(this);
        }

        private void Unregister()
        {
            if (cellA != null) cellA.UnregisterPortal(this);
            if (cellB != null) cellB.UnregisterPortal(this);
        }

        private void OnDrawGizmos()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(1f, 0.85f, 0.1f, 0.8f);
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(size.x, size.y, 0.02f));
        }
    }
}
