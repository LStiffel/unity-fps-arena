using System;
using System.Collections.Generic;
using UnityEngine;

namespace MyFPS.Level
{
    /// <summary>Which side of its path a wall's thickness goes to.</summary>
    public enum BlockoutWallAlignment
    {
        /// <summary>Half the thickness on each side: the path is the middle of the wall.</summary>
        Center,
        /// <summary>The path is the outer face: the thickness grows toward the inside of a loop (left of an open path).</summary>
        Inside,
        /// <summary>The path is the inner face: the thickness grows toward the outside of a loop (right of an open path).</summary>
        Outside,
    }

    /// <summary>A line of wall: a list of points, open (a run of wall) or closed (a loop).</summary>
    [Serializable]
    public class BlockoutWallPath
    {
        [Tooltip("Points of the path, in the wall's own axes. Y is ignored: the wall stands on the object's position.")]
        public List<Vector3> Points = new List<Vector3>();

        [Tooltip("Joins the last point back to the first one: a loop of wall (a room, an arena).")]
        public bool Closed;
    }

    /// <summary>
    /// Greybox wall built along one or more paths, so a whole wall layout (an arena, a room, an F-shaped corridor)
    /// is a single object with a single height, thickness and corner radius: change one value and every wall and
    /// corner follows. The object's position is the bottom of the wall; the paths are drawn on that level.
    /// Several paths give branching layouts: an open path whose end touches another path's wall is cut flush
    /// against that wall's face (a T-junction), so the two don't overlap.
    /// Like <see cref="BlockoutBox"/>, it turns around Y only, has no scale, and uses world-space UVs so a grid
    /// texture lines up with the blocks. The collider is a MeshCollider from the generated mesh.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class BlockoutWall : MonoBehaviour
    {
        [Header("Config")]
        [Tooltip("Height of every wall, from the object's position up.")]
        [SerializeField, Min(0.05f)] private float _height = 4f;
        [Tooltip("Thickness of every wall.")]
        [SerializeField, Min(0.05f)] private float _thickness = 0.5f;
        [Tooltip("Which side of the path the thickness goes to. Inside / Outside keep that face in place when the thickness changes.")]
        [SerializeField] private BlockoutWallAlignment _alignment = BlockoutWallAlignment.Center;
        [Tooltip("Radius of the corners, measured on the path. 0 = sharp corners.")]
        [SerializeField, Min(0f)] private float _cornerRadius;
        [Tooltip("Number of flat pieces in a 90° rounded corner (scaled for other angles).")]
        [SerializeField, Range(1, 32)] private int _cornerSegments = 6;
        [SerializeField, Min(0.01f)] private float _metersPerTile = 1f;

        [Header("Paths")]
        [SerializeField] private List<BlockoutWallPath> _paths = new List<BlockoutWallPath>();

        private const float Epsilon = 0.0001f;
        private const float MinPointDistance = 0.001f;

        // Generated, never saved (see BlockoutBox).
        private Mesh _mesh;
        private bool _dirty = true;
        private Vector3 _builtPosition;
        private Quaternion _builtRotation;

        #region Public API

        public float Height
        {
            get => _height;
            set { _height = Mathf.Max(0.05f, value); _dirty = true; }
        }

        public float Thickness
        {
            get => _thickness;
            set { _thickness = Mathf.Max(0.05f, value); _dirty = true; }
        }

        public BlockoutWallAlignment Alignment
        {
            get => _alignment;
            set { _alignment = value; _dirty = true; }
        }

        public float CornerRadius
        {
            get => _cornerRadius;
            set { _cornerRadius = Mathf.Max(0f, value); _dirty = true; }
        }

        public int CornerSegments
        {
            get => _cornerSegments;
            set { _cornerSegments = Mathf.Clamp(value, 1, 32); _dirty = true; }
        }

        public float MetersPerTile => _metersPerTile;

        /// <summary>The wall's paths. Call <see cref="Rebuild"/> after changing them.</summary>
        public List<BlockoutWallPath> Paths => _paths ??= new List<BlockoutWallPath>();

        /// <summary>Length of a path along its points (corners not rounded).</summary>
        public static float PathLength(BlockoutWallPath path)
        {
            float length = 0f;
            int n = path.Points.Count;
            for (int i = 0; i + 1 < n; i++) length += Flat(path.Points[i + 1] - path.Points[i]).magnitude;
            if (path.Closed && n > 2) length += Flat(path.Points[0] - path.Points[n - 1]).magnitude;
            return length;
        }

        /// <summary>
        /// Distance from the path to its inner face, the side corners are rounded toward. A rounded corner needs a
        /// radius at least this big, or its inner side folds over itself.
        /// </summary>
        public float InnerOffset => _alignment == BlockoutWallAlignment.Center ? _thickness * 0.5f : _thickness;

        #endregion

        #region Lifecycle

        private void OnEnable()
        {
            _mesh = new Mesh { name = "BlockoutWall", hideFlags = HideFlags.DontSave };
            GetComponent<MeshFilter>().sharedMesh = _mesh;
            Rebuild();
        }

        private void OnDisable()
        {
            if (_mesh == null) return;
            if (Application.isPlaying) Destroy(_mesh);
            else DestroyImmediate(_mesh);
            _mesh = null;
        }

        private void OnValidate() => _dirty = true;

        private void Update()
        {
            if (Application.isPlaying) return;

            // Same rules as BlockoutBox: Y rotation only (snapped), no scale.
            float yaw = BlockoutBox.YawOf(transform.rotation);
            if (BlockoutBox.RotationSnap > 0f) yaw = Mathf.Repeat(Mathf.Round(yaw / BlockoutBox.RotationSnap) * BlockoutBox.RotationSnap, 360f);
            Quaternion target = Quaternion.Euler(0f, yaw, 0f);
            if (Quaternion.Angle(transform.rotation, target) > 0.001f) transform.rotation = target;
            if (transform.localScale != Vector3.one) transform.localScale = Vector3.one;

            if (_dirty || transform.position != _builtPosition || transform.rotation != _builtRotation) Rebuild();
        }

        /// <summary>Regenerates the mesh and collider from the paths and settings.</summary>
        public void Rebuild()
        {
            if (_mesh == null) return;
            _dirty = false;
            _builtPosition = transform.position;
            _builtRotation = transform.rotation;

            BuildMesh();

            var col = GetComponent<MeshCollider>();
            if (col == null) col = gameObject.AddComponent<MeshCollider>();
            col.convex = false;
            col.sharedMesh = null; // force the collider to re-cook the changed mesh
            if (_mesh.vertexCount > 0) col.sharedMesh = _mesh;
        }

        #endregion

        #region Path Processing

        // A path ready to mesh: cleaned up, corners rounded, with the distance of each face from it and, for each
        // open end that runs into another wall, the line of that wall's face the end is cut along.
        private class BuiltPath
        {
            public List<Vector3> Points;
            public bool Closed;
            public float Left, Right;
            public bool StartCut, EndCut;
            public Vector3 StartCutPoint, StartCutDir, EndCutPoint, EndCutDir;
        }

        private List<BuiltPath> BuildPaths()
        {
            var built = new List<BuiltPath>();
            foreach (BlockoutWallPath path in Paths)
            {
                if (path == null) continue;
                List<Vector3> points = Clean(path.Points, path.Closed);
                bool closed = path.Closed && points.Count >= 3;
                if (points.Count < 2) continue;

                points = RoundCorners(points, closed, _cornerRadius, _cornerSegments);
                points = Clean(points, closed);
                if (points.Count < 2) continue;

                var b = new BuiltPath { Points = points, Closed = closed };
                bool insideIsLeft = !closed || SignedArea(points) > 0f;
                switch (_alignment)
                {
                    case BlockoutWallAlignment.Inside:
                        b.Left = insideIsLeft ? _thickness : 0f;
                        b.Right = insideIsLeft ? 0f : _thickness;
                        break;
                    case BlockoutWallAlignment.Outside:
                        b.Left = insideIsLeft ? 0f : _thickness;
                        b.Right = insideIsLeft ? _thickness : 0f;
                        break;
                    default:
                        b.Left = b.Right = _thickness * 0.5f;
                        break;
                }
                built.Add(b);
            }

            foreach (BuiltPath b in built)
            {
                if (b.Closed) continue;
                b.StartCut = FindCut(built, b, true, out b.StartCutPoint, out b.StartCutDir);
                b.EndCut = FindCut(built, b, false, out b.EndCutPoint, out b.EndCutDir);
            }
            return built;
        }

        // Flattens the points, drops any that repeat the previous one (and, on a loop, a last point equal to the first).
        private static List<Vector3> Clean(List<Vector3> source, bool closed)
        {
            var points = new List<Vector3>(source.Count);
            foreach (Vector3 p in source)
            {
                Vector3 f = Flat(p);
                if (points.Count == 0 || (f - points[points.Count - 1]).magnitude > MinPointDistance) points.Add(f);
            }
            if (closed && points.Count > 2 && (points[0] - points[points.Count - 1]).magnitude <= MinPointDistance)
                points.RemoveAt(points.Count - 1);
            return points;
        }

        /// <summary>
        /// Replaces each corner with an arc of the given radius, tangent to both sides. The radius shrinks on a
        /// corner whose sides are too short for it (the arc never uses more than half a side).
        /// </summary>
        private static List<Vector3> RoundCorners(List<Vector3> points, bool closed, float radius, int segmentsPer90)
        {
            if (radius <= Epsilon) return points;

            int n = points.Count;
            var result = new List<Vector3>(n * 4);
            for (int i = 0; i < n; i++)
            {
                Vector3 b = points[i];
                if (!closed && (i == 0 || i == n - 1)) { result.Add(b); continue; }

                Vector3 a = points[(i - 1 + n) % n], c = points[(i + 1) % n];
                Vector3 toB = b - a, toC = c - b;
                float l0 = toB.magnitude, l1 = toC.magnitude;
                Vector3 d0 = toB / l0, d1 = toC / l1;
                float angle = Vector3.Angle(d0, d1);
                if (angle < 0.5f || angle > 179f) { result.Add(b); continue; }

                float tanHalf = Mathf.Tan(angle * 0.5f * Mathf.Deg2Rad);
                float tangent = Mathf.Min(radius * tanHalf, l0 * 0.5f, l1 * 0.5f);
                float r = tangent / tanHalf;
                Vector3 t0 = b - d0 * tangent, t1 = b + d1 * tangent;
                float turn = d0.x * d1.z - d0.z * d1.x; // > 0: turning left
                Vector3 center = t0 + LeftOf(d0) * (turn > 0f ? r : -r);

                int segments = Mathf.Max(1, Mathf.CeilToInt(segmentsPer90 * angle / 90f - 0.001f));
                Vector3 v0 = t0 - center, v1 = t1 - center;
                for (int k = 0; k <= segments; k++) result.Add(center + Vector3.Slerp(v0, v1, (float)k / segments));
            }
            return result;
        }

        /// <summary>
        /// For an open end of <paramref name="path"/> that stops inside another wall (or a part of its own path
        /// that isn't next to the end), finds the face of that wall the end comes from, so the end can be cut
        /// along it. Ends that meet another path's end aren't cut: join those paths into one instead.
        /// </summary>
        private static bool FindCut(List<BuiltPath> all, BuiltPath path, bool atStart, out Vector3 cutPoint, out Vector3 cutDir)
        {
            cutPoint = cutDir = Vector3.zero;
            List<Vector3> pts = path.Points;
            int m = pts.Count;
            Vector3 end = atStart ? pts[0] : pts[m - 1];
            Vector3 prev = atStart ? pts[1] : pts[m - 2];
            Vector3 dir = (end - prev).normalized;

            float best = 0.2f; // ignore walls the end runs nearly parallel to
            bool found = false;
            foreach (BuiltPath other in all)
            {
                int n = other.Points.Count;
                int segments = other.Closed ? n : n - 1;
                for (int s = 0; s < segments; s++)
                {
                    int i = s, j = (s + 1) % n;
                    if (other == path)
                    {
                        // Skip the end's own segment and the one next to it.
                        int endIndex = atStart ? 0 : m - 1, nextIndex = atStart ? 1 : m - 2;
                        if (i == endIndex || j == endIndex || i == nextIndex || j == nextIndex) continue;
                    }

                    Vector3 a = other.Points[i], b = other.Points[j];
                    Vector3 seg = b - a;
                    float length = seg.magnitude;
                    if (length < Epsilon) continue;
                    Vector3 u = seg / length, normal = LeftOf(u);

                    // The end must be inside that wall's slab, along the segment (ends of an open path excluded).
                    float along = Vector3.Dot(end - a, u);
                    bool openStart = !other.Closed && i == 0, openEnd = !other.Closed && j == n - 1;
                    float margin = 0.01f;
                    if (along < (openStart ? margin : -margin) || along > (openEnd ? length - margin : length + margin)) continue;
                    float side = Vector3.Dot(end - a, normal);
                    if (side < -other.Right - margin || side > other.Left + margin) continue;

                    float facing = Mathf.Abs(Vector3.Dot(dir, normal));
                    if (facing <= best) continue;

                    // Cut on the face the wall comes from.
                    float prevSide = Vector3.Dot(prev - a, normal);
                    float faceOffset = prevSide >= (other.Left - other.Right) * 0.5f ? other.Left : -other.Right;
                    best = facing;
                    cutPoint = a + normal * faceOffset;
                    cutDir = u;
                    found = true;
                }
            }
            return found;
        }

        // Twice the signed area in the XZ plane, > 0 when the points turn counterclockwise seen from above
        // (inside on the left).
        private static float SignedArea(List<Vector3> points)
        {
            float area = 0f;
            for (int i = 0; i < points.Count; i++)
            {
                Vector3 p = points[i], q = points[(i + 1) % points.Count];
                area += p.x * q.z - q.x * p.z;
            }
            return area;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        /// <summary>Horizontal direction to the left of <paramref name="dir"/>, seen from above.</summary>
        private static Vector3 LeftOf(Vector3 dir) => new Vector3(-dir.z, 0f, dir.x);

        // Point where the line p1 + t·d1 crosses the line p2 + s·d2 (in XZ), or p1 if they're parallel.
        private static Vector3 Intersect(Vector3 p1, Vector3 d1, Vector3 p2, Vector3 d2)
        {
            float denom = d1.x * d2.z - d1.z * d2.x;
            if (Mathf.Abs(denom) < 1e-6f) return p1;
            float t = ((p2.x - p1.x) * d2.z - (p2.z - p1.z) * d2.x) / denom;
            return p1 + d1 * t;
        }

        #endregion

        #region Mesh

        private static readonly List<Vector3> Verts = new List<Vector3>();
        private static readonly List<Vector3> Norms = new List<Vector3>();
        private static readonly List<Vector2> Uvs = new List<Vector2>();
        private static readonly List<int> Tris = new List<int>();

        private static Vector3 _bCenter;
        private static Quaternion _bRotation;
        private static float _bMetersPerTile;

        private void BuildMesh()
        {
            Verts.Clear(); Norms.Clear(); Uvs.Clear(); Tris.Clear();
            _bCenter = transform.position;
            _bRotation = transform.rotation;
            _bMetersPerTile = _metersPerTile;

            foreach (BuiltPath path in BuildPaths()) BuildPathMesh(path);

            _mesh.Clear();
            _mesh.SetVertices(Verts);
            _mesh.SetNormals(Norms);
            _mesh.SetUVs(0, Uvs);
            _mesh.SetTriangles(Tris, 0);
            _mesh.RecalculateTangents();
            _mesh.RecalculateBounds();
        }

        private void BuildPathMesh(BuiltPath path)
        {
            List<Vector3> pts = path.Points;
            int m = pts.Count;
            int segments = path.Closed ? m : m - 1;
            var left = new Vector3[m];
            var right = new Vector3[m];

            // Faces at each point, mitered at the corners (the miter is capped so a very sharp corner doesn't spike).
            for (int i = 0; i < m; i++)
            {
                bool hasIn = path.Closed || i > 0, hasOut = path.Closed || i < m - 1;
                Vector3 dirIn = hasIn ? (pts[i] - pts[(i - 1 + m) % m]).normalized : Vector3.zero;
                Vector3 dirOut = hasOut ? (pts[(i + 1) % m] - pts[i]).normalized : Vector3.zero;
                Vector3 nIn = LeftOf(hasIn ? dirIn : dirOut), nOut = LeftOf(hasOut ? dirOut : dirIn);

                Vector3 miter = nIn + nOut;
                miter = miter.sqrMagnitude < 1e-6f ? nIn : miter.normalized;
                float scale = 1f / Mathf.Max(0.25f, Vector3.Dot(miter, nIn));
                left[i] = pts[i] + miter * (path.Left * scale);
                right[i] = pts[i] - miter * (path.Right * scale);
            }

            Vector3 startDir = (pts[1] - pts[0]).normalized;
            Vector3 endDir = (pts[m - 1] - pts[m - 2]).normalized;
            if (path.StartCut)
            {
                left[0] = Intersect(left[0], startDir, path.StartCutPoint, path.StartCutDir);
                right[0] = Intersect(right[0], startDir, path.StartCutPoint, path.StartCutDir);
            }
            if (path.EndCut)
            {
                left[m - 1] = Intersect(left[m - 1], endDir, path.EndCutPoint, path.EndCutDir);
                right[m - 1] = Intersect(right[m - 1], endDir, path.EndCutPoint, path.EndCutDir);
            }

            Vector3 up = new Vector3(0f, _height, 0f);
            for (int s = 0; s < segments; s++)
            {
                int i = s, j = (s + 1) % m;
                Vector3 normal = LeftOf((pts[j] - pts[i]).normalized);
                AddQuad(left[i], left[j], left[j] + up, left[i] + up, normal);                // left face
                AddQuad(right[i], right[j], right[j] + up, right[i] + up, -normal);           // right face
                AddQuad(left[i] + up, left[j] + up, right[j] + up, right[i] + up, Vector3.up); // top
                AddQuad(left[i], left[j], right[j], right[i], Vector3.down);                  // bottom
            }

            if (path.Closed) return;
            // End caps, except where the end is cut against another wall (it would sit on that wall's face).
            if (!path.StartCut) AddQuad(right[0], left[0], left[0] + up, right[0] + up, -startDir);
            if (!path.EndCut) AddQuad(right[m - 1], left[m - 1], left[m - 1] + up, right[m - 1] + up, endDir);
        }

        // Quad a-b-c-d (in order around it, either way) facing `normal`. Same winding as BlockoutBox.AddQuad.
        private static void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
        {
            Vector3 n = Vector3.Cross(c - a, d - b);
            if (n.sqrMagnitude < 1e-10f) return; // degenerate (zero-thickness face)
            if (Vector3.Dot(n, normal) < 0f) (b, d) = (d, b);

            int i = Verts.Count;
            AddVertex(a, normal); AddVertex(b, normal); AddVertex(c, normal); AddVertex(d, normal);
            Tris.Add(i); Tris.Add(i + 1); Tris.Add(i + 2);
            Tris.Add(i); Tris.Add(i + 2); Tris.Add(i + 3);
        }

        // Same world-space UV projection as BlockoutBox, so the grid lines up across blocks and walls.
        private static void AddVertex(Vector3 local, Vector3 localNormal)
        {
            Vector3 world = _bCenter + _bRotation * local;
            Vector3 n = _bRotation * localNormal;
            Vector3 v = Mathf.Abs(n.y) > 0.999f
                ? _bRotation * (n.y > 0f ? Vector3.back : Vector3.forward)
                : Vector3.ProjectOnPlane(Vector3.up, n).normalized;
            Vector3 u = Vector3.Cross(v, n);

            Verts.Add(local);
            Norms.Add(localNormal);
            Uvs.Add(new Vector2(Vector3.Dot(world, u), Vector3.Dot(world, v)) / _bMetersPerTile);
        }

        #endregion
    }
}
