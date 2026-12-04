using System;
using System.Collections.Generic;
using UnityEngine;

namespace MyFPS.Level
{
    /// <summary>Shape generated inside a <see cref="BlockoutBox"/>'s center ± size/2 volume.</summary>
    public enum BlockoutShape { Box, Ramp, Stairs, Cylinder, Arc }

    /// <summary>Side of a ramp / stairs that is high, in the block's own axes.</summary>
    public enum BlockoutHighSide { PositiveZ, NegativeZ, PositiveX, NegativeX }

    /// <summary>Face of a block, in the block's own axes. ±Y are the roof / floor.</summary>
    public enum BlockoutFace { PositiveX, NegativeX, PositiveY, NegativeY, PositiveZ, NegativeZ }

    /// <summary>
    /// Rectangular hole (door, window, hatch) in one face of a box. On a hollow box it goes through that wall,
    /// floor or roof only; on a solid box it goes all the way through, out of the opposite face.
    /// Coordinates are in the block's own axes, relative to the block's center, along the face's two axes
    /// (see <see cref="BlockoutBox.FaceAxes"/>), so the opening stays put in the world when a face is dragged.
    /// </summary>
    [Serializable]
    public class BlockoutOpening
    {
        [Tooltip("Face the opening is cut into.")]
        public BlockoutFace Face = BlockoutFace.NegativeZ;

        [Tooltip("Center of the opening, from the block's center: (Z, Y) on ±X walls, (X, Y) on ±Z walls, (X, Z) on the floor / roof.")]
        public Vector2 Center;

        [Tooltip("Width and height on a wall, X and Z size on the floor / roof.")]
        public Vector2 Size = new Vector2(1.5f, 2.5f);
    }

    /// <summary>
    /// Greybox block for level blockout. The transform position is the block center and <see cref="Size"/> is its
    /// extent in the block's own axes, so the faces are always center ± size/2: no hidden pivot offset.
    /// The block can turn around Y (snapped to <see cref="RotationSnap"/>), never around X / Z: slopes come from
    /// the <see cref="Shape"/> (ramp, stairs), not from tilting. Every shape fits inside the same volume, so the
    /// face handles (see BlockoutBoxTool) work the same for all of them.
    /// A box can be hollow (walls, optional floor / roof) and have rectangular openings.
    /// The mesh is rebuilt whenever the data or the transform changes. UVs are world-space
    /// (1 tile per <see cref="_metersPerTile"/>), so a grid texture lines up across blocks.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class BlockoutBox : MonoBehaviour
    {
        [Header("Config")]
        [SerializeField] private BlockoutShape _shape = BlockoutShape.Box;
        [SerializeField] private Vector3 _size = new Vector3(4f, 4f, 1f);
        [SerializeField, Min(0.01f)] private float _metersPerTile = 1f;

        [Header("Shape")]
        [Tooltip("Ramp / Stairs: the side that is high, in the block's own axes.")]
        [SerializeField] private BlockoutHighSide _highSide = BlockoutHighSide.PositiveZ;
        [Tooltip("Stairs: maximum step height. The real height is Size.y / step count, so it never goes above this.")]
        [SerializeField, Min(0.05f)] private float _stepHeight = 0.25f;
        [Tooltip("Cylinder / Arc: number of sides of a full circle.")]
        [SerializeField, Range(3, 64)] private int _sides = 16;
        [Tooltip("Arc: how much of a full ring the wall covers. It starts on the block's +Z side and turns toward +X. The arc is stretched to fill the block's size.")]
        [SerializeField, Range(10f, 360f)] private float _arcAngle = 90f;
        [Tooltip("Arc: wall thickness. Hollow box: thickness of the walls, floor and roof.")]
        [SerializeField, Min(0.05f)] private float _thickness = 0.5f;

        [Header("Hollow / Openings (Box)")]
        [Tooltip("Box: keep only the walls (plus the floor / roof if ticked), Thickness thick.")]
        [SerializeField] private bool _hollow;
        [SerializeField] private bool _hasFloor;
        [SerializeField] private bool _hasRoof = true;
        [SerializeField] private List<BlockoutOpening> _openings = new List<BlockoutOpening>();

        private const float MinSize = 0.01f;
        private const float Epsilon = 0.0001f;

        /// <summary>
        /// Y rotation step in degrees (0 = free). Set by the editor from its EditorPrefs so every block shares it.
        /// </summary>
        public static float RotationSnap = 15f;

        // Generated, never saved: each instance (including Ctrl+D duplicates) builds its own copy in OnEnable,
        // so editing one block can't change another that happens to share the mesh.
        private Mesh _mesh;
        private bool _dirty = true;
        private Vector3 _builtPosition;
        private Quaternion _builtRotation;

        #region Public API

        /// <summary>Size of the block in its own axes.</summary>
        public Vector3 Size
        {
            get => _size;
            set { _size = Vector3.Max(value, Vector3.one * MinSize); _dirty = true; }
        }

        public BlockoutShape Shape
        {
            get => _shape;
            set { _shape = value; _dirty = true; }
        }

        public BlockoutHighSide HighSide
        {
            get => _highSide;
            set { _highSide = value; _dirty = true; }
        }

        public float StepHeight
        {
            get => _stepHeight;
            set { _stepHeight = Mathf.Max(0.05f, value); _dirty = true; }
        }

        public int Sides
        {
            get => _sides;
            set { _sides = Mathf.Clamp(value, 3, 64); _dirty = true; }
        }

        public float ArcAngle
        {
            get => _arcAngle;
            set { _arcAngle = Mathf.Clamp(value, 10f, 360f); _dirty = true; }
        }

        public float Thickness
        {
            get => _thickness;
            set { _thickness = Mathf.Max(0.05f, value); _dirty = true; }
        }

        public bool Hollow
        {
            get => _hollow;
            set { _hollow = value; _dirty = true; }
        }

        public bool HasFloor
        {
            get => _hasFloor;
            set { _hasFloor = value; _dirty = true; }
        }

        public bool HasRoof
        {
            get => _hasRoof;
            set { _hasRoof = value; _dirty = true; }
        }

        /// <summary>Openings of a box. Call <see cref="Rebuild"/> after changing them.</summary>
        public List<BlockoutOpening> Openings => _openings ??= new List<BlockoutOpening>();

        public float MetersPerTile => _metersPerTile;

        /// <summary>Rotation around Y in degrees, in [0, 360).</summary>
        public float Yaw
        {
            get => YawOf(transform.rotation);
            set { transform.rotation = Quaternion.Euler(0f, Normalize(value), 0f); _dirty = true; }
        }

        /// <summary>True when the block is turned by a multiple of 90°, so its faces line up with the world grid.</summary>
        public bool IsGridAligned
        {
            get
            {
                float r = Mathf.Repeat(Yaw, 90f);
                return r < 0.01f || r > 89.99f;
            }
        }

        /// <summary>Horizontal length of a ramp / stairs, along its high side.</summary>
        public float Run => _highSide == BlockoutHighSide.PositiveX || _highSide == BlockoutHighSide.NegativeX ? _size.x : _size.z;

        /// <summary>Slope of a ramp in degrees.</summary>
        public float RampAngle => Mathf.Atan2(_size.y, Run) * Mathf.Rad2Deg;

        /// <summary>Number of steps of a staircase: the fewest that keep each step at or under <see cref="StepHeight"/>.</summary>
        public int StepCount => Mathf.Max(1, Mathf.CeilToInt(_size.y / _stepHeight - 0.0001f));

        /// <summary>Free space inside a hollow box: the outer size minus the walls, floor and roof.</summary>
        public Vector3 InsideSize
        {
            get
            {
                float t = _thickness;
                float y = _size.y - (_hasFloor ? t : 0f) - (_hasRoof ? t : 0f);
                return Vector3.Max(Vector3.zero, new Vector3(_size.x - 2f * t, y, _size.z - 2f * t));
            }
        }

        /// <summary>Local height of the ground a door opens onto: the top of the floor, or the bottom of the block.</summary>
        public float FloorLevel => -_size.y * 0.5f + (_hollow && _hasFloor ? _thickness : 0f);

        /// <summary>True when the opening is on a wall and reaches the floor, so it is walked through.</summary>
        public bool IsDoor(BlockoutOpening opening)
        {
            FaceAxes(opening.Face, out int normal, out _, out _);
            return normal != 1 && opening.Center.y - opening.Size.y * 0.5f <= FloorLevel + 0.01f;
        }

        /// <summary>
        /// The axes of a face, in the block's own axes (0 = X, 1 = Y, 2 = Z): the face normal, then the two axes
        /// the opening coordinates use. Walls use (horizontal, Y), the floor / roof use (X, Z).
        /// </summary>
        public static void FaceAxes(BlockoutFace face, out int normal, out int u, out int v)
        {
            switch (face)
            {
                case BlockoutFace.PositiveX:
                case BlockoutFace.NegativeX: normal = 0; u = 2; v = 1; return;
                case BlockoutFace.PositiveY:
                case BlockoutFace.NegativeY: normal = 1; u = 0; v = 2; return;
                default: normal = 2; u = 0; v = 1; return;
            }
        }

        public static bool IsPositive(BlockoutFace face) =>
            face == BlockoutFace.PositiveX || face == BlockoutFace.PositiveY || face == BlockoutFace.PositiveZ;

        /// <summary>World-space minimum corner of the block's axis-aligned bounds.</summary>
        public Vector3 Min => transform.position - WorldHalfExtents;

        /// <summary>World-space maximum corner of the block's axis-aligned bounds.</summary>
        public Vector3 Max => transform.position + WorldHalfExtents;

        private Vector3 WorldHalfExtents
        {
            get
            {
                Matrix4x4 m = Matrix4x4.Rotate(transform.rotation);
                Vector3 h = _size * 0.5f, r = Vector3.zero;
                for (int row = 0; row < 3; row++)
                    r[row] = Mathf.Abs(m[row, 0]) * h.x + Mathf.Abs(m[row, 1]) * h.y + Mathf.Abs(m[row, 2]) * h.z;
                return r;
            }
        }

        /// <summary>
        /// Moves and resizes the block so its world bounds span exactly from <paramref name="min"/> to
        /// <paramref name="max"/>, keeping its rotation. Only exact for grid-aligned blocks (see <see cref="IsGridAligned"/>).
        /// Openings stay where they are in the world.
        /// </summary>
        public void SetBounds(Vector3 min, Vector3 max)
        {
            Vector3 lo = Vector3.Min(min, max);
            Vector3 hi = Vector3.Max(min, max);
            Vector3 local = Quaternion.Inverse(transform.rotation) * (hi - lo);
            Vector3 oldPosition = transform.position;
            transform.position = (lo + hi) * 0.5f;
            ShiftOpenings(Quaternion.Inverse(transform.rotation) * (transform.position - oldPosition));
            Size = new Vector3(Mathf.Abs(local.x), Mathf.Abs(local.y), Mathf.Abs(local.z));
            Rebuild();
        }

        /// <summary>
        /// Moves and resizes the block to span from <paramref name="localMin"/> to <paramref name="localMax"/>,
        /// given in the block's own axes relative to its current center. Works at any rotation.
        /// Openings stay where they are in the world.
        /// </summary>
        public void SetLocalBounds(Vector3 localMin, Vector3 localMax)
        {
            Vector3 lo = Vector3.Min(localMin, localMax);
            Vector3 hi = Vector3.Max(localMin, localMax);
            Vector3 centerShift = (lo + hi) * 0.5f;
            transform.position += transform.rotation * centerShift;
            ShiftOpenings(centerShift);
            Size = hi - lo;
            Rebuild();
        }

        /// <summary>Copies the shape settings (not the size, the transform, hollow or openings) from another block.</summary>
        public void CopyShapeFrom(BlockoutBox other)
        {
            _shape = other._shape;
            _highSide = other._highSide;
            _stepHeight = other._stepHeight;
            _sides = other._sides;
            _arcAngle = other._arcAngle;
            _thickness = other._thickness;
            _metersPerTile = other._metersPerTile;
            _dirty = true;
        }

        /// <summary>Outer radii of an arc along its X and Z axes (equal when the arc is circular).</summary>
        public void GetArcRadii(out float radiusX, out float radiusZ) => ArcLayout(out _, out radiusX, out radiusZ, out _);

        /// <summary>
        /// Arc: the points along the middle of the wall (halfway through its thickness), in world space at the
        /// block's bottom, from the arc's start (+Z side) to its end. Also gives the ring center (world, at the
        /// bottom) and whether the arc is circular (same radius along X and Z). Used to merge arcs into a wall.
        /// </summary>
        public void GetArcCenterline(List<Vector3> worldPoints, out Vector3 ringCenter, out bool circular)
        {
            ArcLayout(out int n, out float rx, out float rz, out Vector2 offset);
            float cx = Mathf.Max(rx * 0.5f, rx - _thickness * 0.5f);
            float cz = Mathf.Max(rz * 0.5f, rz - _thickness * 0.5f);
            float bottom = -_size.y * 0.5f;

            worldPoints.Clear();
            for (int k = 0; k <= n; k++)
                worldPoints.Add(transform.TransformPoint(new Vector3(cx * ArcSin[k] + offset.x, bottom, cz * ArcCos[k] + offset.y)));
            ringCenter = transform.TransformPoint(new Vector3(offset.x, bottom, offset.y));
            circular = Mathf.Abs(rx - rz) < 0.01f;
        }

        /// <summary>Changes Size.z so the arc is circular (same radius along X and Z), keeping Size.x.</summary>
        public void MakeArcCircular()
        {
            ArcLayout(out _, out float rx, out _, out _);
            ArcRange(rx, _thickness, ArcCos, out float min, out float max);
            Size = new Vector3(_size.x, _size.y, max - min);
            Rebuild();
        }

        /// <summary>Rotation around Y of <paramref name="q"/>, ignoring any tilt, in [0, 360).</summary>
        public static float YawOf(Quaternion q)
        {
            Vector3 f = q * Vector3.forward;
            f.y = 0f;
            if (f.sqrMagnitude < 1e-6f)
            {
                // Pitched straight up / down: the up vector still points along the heading.
                f = q * (Vector3.Dot(q * Vector3.forward, Vector3.up) > 0f ? Vector3.down : Vector3.up);
                f.y = 0f;
                if (f.sqrMagnitude < 1e-6f) return 0f;
            }
            return Normalize(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg);
        }

        private static float Normalize(float degrees)
        {
            float r = Mathf.Repeat(degrees, 360f);
            return r > 359.999f ? 0f : r;
        }

        // The block's center moved by localShift (in its own axes): move the openings back so they stay put.
        private void ShiftOpenings(Vector3 localShift)
        {
            if (_openings == null) return;
            foreach (BlockoutOpening o in _openings)
            {
                FaceAxes(o.Face, out _, out int u, out int v);
                o.Center -= new Vector2(localShift[u], localShift[v]);
            }
        }

        #endregion

        #region Lifecycle

        private void OnEnable()
        {
            _mesh = new Mesh { name = "BlockoutBox", hideFlags = HideFlags.DontSave };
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

        // Collider/mesh changes aren't allowed inside OnValidate, so just flag and rebuild in Update.
        private void OnValidate()
        {
            _size = Vector3.Max(_size, Vector3.one * MinSize);
            if (_openings != null)
                foreach (BlockoutOpening o in _openings)
                    if (o != null) o.Size = Vector2.Max(o.Size, Vector2.one * MinSize);
            _dirty = true;
        }

        private void Update()
        {
            if (Application.isPlaying) return;

            // Only Y rotation is allowed (snapped), and no scale: the size field is the only way to resize.
            float yaw = YawOf(transform.rotation);
            if (RotationSnap > 0f) yaw = Normalize(Mathf.Round(yaw / RotationSnap) * RotationSnap);
            Quaternion target = Quaternion.Euler(0f, yaw, 0f);
            if (Quaternion.Angle(transform.rotation, target) > 0.001f) transform.rotation = target;
            if (transform.localScale != Vector3.one) transform.localScale = Vector3.one;

            // UVs depend on the world position and rotation, so moving or turning the block needs a rebuild too.
            if (_dirty || transform.position != _builtPosition || transform.rotation != _builtRotation) Rebuild();
        }

        /// <summary>Regenerates the mesh and collider from the current transform, size and shape.</summary>
        public void Rebuild()
        {
            if (_mesh == null) return;
            _dirty = false;
            _builtPosition = transform.position;
            _builtRotation = transform.rotation;

            BuildMesh();
            UpdateCollider();
        }

        #endregion

        #region Collider

        // Box: BoxColliders (one for a plain box, same as before shapes existed, so old blocks are untouched; one
        // per solid piece for a hollow box or a box with openings, so line of sight and the NavMesh stay simple).
        // Other shapes: a MeshCollider from the generated mesh, convex when the shape is (ramp, cylinder).
        private void UpdateCollider()
        {
            var meshCol = GetComponent<MeshCollider>();

            if (_shape == BlockoutShape.Box)
            {
                if (meshCol != null) DestroyComponent(meshCol);
                SetBoxColliders();
                return;
            }

            foreach (BoxCollider box in GetComponents<BoxCollider>()) DestroyComponent(box);
            if (meshCol == null) meshCol = gameObject.AddComponent<MeshCollider>();
            meshCol.convex = _shape == BlockoutShape.Ramp || _shape == BlockoutShape.Cylinder;
            meshCol.sharedMesh = null; // force the collider to re-cook the changed mesh
            meshCol.sharedMesh = _mesh;
        }

        // Reuses the existing BoxColliders (keeping their settings) and adds / removes some to match ColliderBoxes.
        private void SetBoxColliders()
        {
            BoxCollider[] existing = GetComponents<BoxCollider>();
            for (int i = 0; i < ColliderBoxes.Count; i++)
            {
                BoxCollider c = i < existing.Length ? existing[i] : gameObject.AddComponent<BoxCollider>();
                c.center = ColliderBoxes[i].center;
                c.size = ColliderBoxes[i].size;
            }
            for (int i = ColliderBoxes.Count; i < existing.Length; i++) DestroyComponent(existing[i]);
        }

        private static void DestroyComponent(Component c)
        {
            if (Application.isPlaying) Destroy(c);
            else DestroyImmediate(c);
        }

        #endregion

        #region Mesh

        // Shared build buffers (meshes are built one at a time on the main thread).
        private static readonly List<Vector3> Verts = new List<Vector3>();
        private static readonly List<Vector3> Norms = new List<Vector3>();
        private static readonly List<Vector2> Uvs = new List<Vector2>();
        private static readonly List<int> Tris = new List<int>();

        // Local boxes for the BoxColliders of a Box shape, filled by BuildBox / BuildCells.
        private static readonly List<Bounds> ColliderBoxes = new List<Bounds>();

        // Settings of the mesh being built, used by AddQuad / AddTri.
        private static Vector3 _bCenter;
        private static Quaternion _bRotation;
        private static float _bMetersPerTile;
        private static BlockoutHighSide _bSide;

        // Each box face: normal, then the two in-plane axes. Picked so U x V == normal on every face.
        private static readonly Vector3[] FaceNormals = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
        private static readonly Vector3[] FaceU = { Vector3.back, Vector3.forward, Vector3.right, Vector3.right, Vector3.right, Vector3.left };
        private static readonly Vector3[] FaceV = { Vector3.up, Vector3.up, Vector3.back, Vector3.forward, Vector3.up, Vector3.up };

        private bool HasCutouts => _shape == BlockoutShape.Box && (_hollow || (_openings != null && _openings.Count > 0));

        private void BuildMesh()
        {
            Verts.Clear(); Norms.Clear(); Uvs.Clear(); Tris.Clear();
            ColliderBoxes.Clear();
            _bCenter = transform.position;
            _bRotation = transform.rotation;
            _bMetersPerTile = _metersPerTile;
            _bSide = BlockoutHighSide.PositiveZ;

            switch (_shape)
            {
                case BlockoutShape.Ramp: BuildRamp(); break;
                case BlockoutShape.Stairs: BuildStairs(); break;
                case BlockoutShape.Cylinder: BuildCylinder(); break;
                case BlockoutShape.Arc: BuildArc(); break;
                default:
                    if (HasCutouts) BuildCells();
                    else BuildBox();
                    break;
            }

            _mesh.Clear();
            _mesh.SetVertices(Verts);
            _mesh.SetNormals(Norms);
            _mesh.SetUVs(0, Uvs);
            _mesh.SetTriangles(Tris, 0);
            _mesh.RecalculateTangents();
            _mesh.RecalculateBounds();
        }

        private void BuildBox()
        {
            Vector3 half = _size * 0.5f;
            for (int f = 0; f < 6; f++)
            {
                Vector3 faceCenter = Vector3.Scale(FaceNormals[f], half);
                Vector3 du = Vector3.Scale(FaceU[f], half);
                Vector3 dv = Vector3.Scale(FaceV[f], half);
                AddQuad(faceCenter - du - dv, faceCenter + du - dv, faceCenter + du + dv, faceCenter - du + dv);
            }
            ColliderBoxes.Add(new Bounds(Vector3.zero, _size));
        }

        // Ramps and stairs are built in a "canonical" frame where the high side is +Z, then turned into place
        // inside the block by MapCanonical. Returns the canonical half extents (half width, half height, half run).
        private Vector3 BeginCanonical()
        {
            _bSide = _highSide;
            bool alongX = _highSide == BlockoutHighSide.PositiveX || _highSide == BlockoutHighSide.NegativeX;
            return alongX
                ? new Vector3(_size.z, _size.y, _size.x) * 0.5f
                : _size * 0.5f;
        }

        private static Vector3 MapCanonical(Vector3 p)
        {
            switch (_bSide)
            {
                case BlockoutHighSide.NegativeZ: return new Vector3(-p.x, p.y, -p.z);
                case BlockoutHighSide.PositiveX: return new Vector3(p.z, p.y, -p.x);
                case BlockoutHighSide.NegativeX: return new Vector3(-p.z, p.y, p.x);
                default: return p;
            }
        }

        private void BuildRamp()
        {
            Vector3 e = BeginCanonical();
            float a = e.x, h = e.y, r = e.z;

            AddQuad(new Vector3(-a, -h, -r), new Vector3(a, -h, -r), new Vector3(a, -h, r), new Vector3(-a, -h, r)); // bottom
            AddQuad(new Vector3(a, -h, -r), new Vector3(-a, -h, -r), new Vector3(-a, h, r), new Vector3(a, h, r));   // slope
            AddQuad(new Vector3(-a, -h, r), new Vector3(a, -h, r), new Vector3(a, h, r), new Vector3(-a, h, r));     // high end
            AddTri(new Vector3(a, -h, -r), new Vector3(a, h, r), new Vector3(a, -h, r));                              // side +X
            AddTri(new Vector3(-a, -h, -r), new Vector3(-a, -h, r), new Vector3(-a, h, r));                           // side -X
        }

        private void BuildStairs()
        {
            Vector3 e = BeginCanonical();
            float a = e.x, h = e.y, r = e.z;
            int n = StepCount;
            float rise = 2f * h / n, tread = 2f * r / n;

            // One solid column per step, from the floor to the step's top.
            for (int i = 0; i < n; i++)
            {
                float z0 = -r + i * tread, z1 = z0 + tread;
                float top = -h + (i + 1) * rise, prevTop = -h + i * rise;

                AddQuad(new Vector3(-a, top, z1), new Vector3(a, top, z1), new Vector3(a, top, z0), new Vector3(-a, top, z0));         // tread
                AddQuad(new Vector3(a, prevTop, z0), new Vector3(-a, prevTop, z0), new Vector3(-a, top, z0), new Vector3(a, top, z0)); // riser
                AddQuad(new Vector3(a, -h, z1), new Vector3(a, -h, z0), new Vector3(a, top, z0), new Vector3(a, top, z1));             // side +X
                AddQuad(new Vector3(-a, -h, z0), new Vector3(-a, -h, z1), new Vector3(-a, top, z1), new Vector3(-a, top, z0));         // side -X
            }

            AddQuad(new Vector3(-a, -h, -r), new Vector3(a, -h, -r), new Vector3(a, -h, r), new Vector3(-a, -h, r)); // bottom
            AddQuad(new Vector3(-a, -h, r), new Vector3(a, -h, r), new Vector3(a, h, r), new Vector3(-a, h, r));     // high end
        }

        private void BuildCylinder()
        {
            float rx = _size.x * 0.5f, rz = _size.z * 0.5f, h = _size.y * 0.5f;
            Vector3 top = new Vector3(0f, h, 0f), bottom = new Vector3(0f, -h, 0f);

            for (int k = 0; k < _sides; k++)
            {
                float t0 = 2f * Mathf.PI * k / _sides, t1 = 2f * Mathf.PI * (k + 1) / _sides;
                var p0 = new Vector3(rx * Mathf.Sin(t0), 0f, rz * Mathf.Cos(t0));
                var p1 = new Vector3(rx * Mathf.Sin(t1), 0f, rz * Mathf.Cos(t1));

                AddQuad(p0 + bottom, p1 + bottom, p1 + top, p0 + top);
                AddTri(top, p0 + top, p1 + top);
                AddTri(bottom, p1 + bottom, p0 + bottom);
            }
        }

        #endregion

        #region Arc

        // Sin / cos of each arc corner angle, filled by ArcLayout.
        private static readonly List<float> ArcSin = new List<float>();
        private static readonly List<float> ArcCos = new List<float>();

        private int ArcSegments => Mathf.Max(1, Mathf.RoundToInt(_sides * _arcAngle / 360f));

        /// <summary>
        /// Lays out the arc so its mesh fills the block's size exactly: the arc runs from +Z toward +X, the outer
        /// radii along X and Z are fitted to Size.x and Size.z (so it's elliptical unless the size matches a
        /// circle), and the ring center is offset so the arc is centered in the block.
        /// </summary>
        private void ArcLayout(out int segments, out float radiusX, out float radiusZ, out Vector2 offset)
        {
            segments = ArcSegments;
            ArcSin.Clear(); ArcCos.Clear();
            for (int k = 0; k <= segments; k++)
            {
                float theta = _arcAngle * Mathf.Deg2Rad * k / segments;
                ArcSin.Add(Mathf.Sin(theta));
                ArcCos.Add(Mathf.Cos(theta));
            }

            radiusX = FitArcRadius(_size.x, ArcSin);
            radiusZ = FitArcRadius(_size.z, ArcCos);
            ArcRange(radiusX, _thickness, ArcSin, out float minX, out float maxX);
            ArcRange(radiusZ, _thickness, ArcCos, out float minZ, out float maxZ);
            offset = new Vector2(-(minX + maxX) * 0.5f, -(minZ + maxZ) * 0.5f);
        }

        // Range covered along one axis by the arc's outer and inner corners, for an outer radius r on that axis.
        private static void ArcRange(float r, float thickness, List<float> dirs, out float min, out float max)
        {
            float inner = Mathf.Max(0f, r - thickness);
            min = float.MaxValue;
            max = float.MinValue;
            foreach (float d in dirs)
            {
                min = Mathf.Min(min, Mathf.Min(r * d, inner * d));
                max = Mathf.Max(max, Mathf.Max(r * d, inner * d));
            }
        }

        // The extent grows with the radius, so a bisection finds the radius whose extent is the target size.
        private float FitArcRadius(float target, List<float> dirs)
        {
            float Extent(float r)
            {
                ArcRange(r, _thickness, dirs, out float min, out float max);
                return max - min;
            }

            float lo = 0f, hi = 1f;
            while (Extent(hi) < target && hi < 1e5f) hi *= 2f;
            for (int i = 0; i < 40; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (Extent(mid) < target) lo = mid;
                else hi = mid;
            }
            return hi;
        }

        private void BuildArc()
        {
            ArcLayout(out int n, out float rx, out float rz, out Vector2 offset);
            float ix = Mathf.Max(0f, rx - _thickness), iz = Mathf.Max(0f, rz - _thickness);
            bool hasInner = ix > Epsilon || iz > Epsilon;
            var up = new Vector3(0f, _size.y * 0.5f, 0f);

            Vector3 Point(int k, float radiusX, float radiusZ) =>
                new Vector3(radiusX * ArcSin[k] + offset.x, 0f, radiusZ * ArcCos[k] + offset.y);

            for (int k = 0; k < n; k++)
            {
                Vector3 o0 = Point(k, rx, rz), o1 = Point(k + 1, rx, rz);
                Vector3 i0 = Point(k, ix, iz), i1 = Point(k + 1, ix, iz);

                AddQuad(o0 - up, o1 - up, o1 + up, o0 + up); // outer wall
                if (hasInner)
                {
                    AddQuad(i1 - up, i0 - up, i0 + up, i1 + up); // inner wall
                    AddQuad(i0 + up, o0 + up, o1 + up, i1 + up); // top
                    AddQuad(i1 - up, o1 - up, o0 - up, i0 - up); // bottom
                }
                else
                {
                    // Thicker than the radius: a pie slice, the inner corners are all at the ring center.
                    AddTri(i0 + up, o0 + up, o1 + up);
                    AddTri(i0 - up, o1 - up, o0 - up);
                }
            }

            if (_arcAngle < 359.99f)
            {
                Vector3 o0 = Point(0, rx, rz), i0 = Point(0, ix, iz);
                Vector3 oN = Point(n, rx, rz), iN = Point(n, ix, iz);
                AddQuad(i0 - up, o0 - up, o0 + up, i0 + up); // start cap
                AddQuad(oN - up, iN - up, iN + up, oN + up); // end cap
            }
        }

        #endregion

        #region Hollow Box And Openings

        // A box with cutouts is split on a 3D grid at every edge of the room and of the openings. Each cell is
        // solid unless it's inside the room or an opening. No boolean cutting: solid cells are merged into as few
        // boxes as possible for the colliders, and their outer faces into as few quads as possible for the mesh.
        private static readonly List<float>[] Cuts = { new List<float>(), new List<float>(), new List<float>() };
        private static readonly List<Bounds> Holes = new List<Bounds>();

        private void BuildCells()
        {
            Vector3 h = _size * 0.5f;
            float t = _thickness;

            Holes.Clear();
            for (int axis = 0; axis < 3; axis++)
            {
                Cuts[axis].Clear();
                Cuts[axis].Add(-h[axis]);
                Cuts[axis].Add(h[axis]);
            }

            if (_hollow)
            {
                var roomMin = new Vector3(-h.x + t, _hasFloor ? -h.y + t : -h.y, -h.z + t);
                var roomMax = new Vector3(h.x - t, _hasRoof ? h.y - t : h.y, h.z - t);
                AddHole(roomMin, roomMax, h);
            }

            foreach (BlockoutOpening o in _openings)
            {
                if (o == null) continue;
                FaceAxes(o.Face, out int n, out int u, out int v);
                Vector3 min = Vector3.zero, max = Vector3.zero;
                min[u] = o.Center.x - o.Size.x * 0.5f; max[u] = o.Center.x + o.Size.x * 0.5f;
                min[v] = o.Center.y - o.Size.y * 0.5f; max[v] = o.Center.y + o.Size.y * 0.5f;

                // Hollow: only through its own wall / floor / roof. Solid: all the way through the block.
                if (!_hollow) { min[n] = -h[n]; max[n] = h[n]; }
                else if (IsPositive(o.Face)) { min[n] = h[n] - t; max[n] = h[n]; }
                else { min[n] = -h[n]; max[n] = -h[n] + t; }
                AddHole(min, max, h);
            }

            for (int axis = 0; axis < 3; axis++) SortAndMergeCuts(Cuts[axis]);

            int nx = Cuts[0].Count - 1, ny = Cuts[1].Count - 1, nz = Cuts[2].Count - 1;
            var solid = new bool[nx, ny, nz];
            for (int x = 0; x < nx; x++)
            for (int y = 0; y < ny; y++)
            for (int z = 0; z < nz; z++)
            {
                var cellCenter = new Vector3(
                    (Cuts[0][x] + Cuts[0][x + 1]) * 0.5f,
                    (Cuts[1][y] + Cuts[1][y + 1]) * 0.5f,
                    (Cuts[2][z] + Cuts[2][z + 1]) * 0.5f);
                solid[x, y, z] = !InsideHole(cellCenter);
            }

            BuildCellColliders(solid);
            BuildCellFaces(solid);
        }

        private static void AddHole(Vector3 min, Vector3 max, Vector3 half)
        {
            min = Vector3.Max(min, -half);
            max = Vector3.Min(max, half);
            for (int axis = 0; axis < 3; axis++)
                if (max[axis] - min[axis] < Epsilon) return;

            var hole = new Bounds();
            hole.SetMinMax(min, max);
            Holes.Add(hole);
            for (int axis = 0; axis < 3; axis++)
            {
                Cuts[axis].Add(min[axis]);
                Cuts[axis].Add(max[axis]);
            }
        }

        private static void SortAndMergeCuts(List<float> cuts)
        {
            cuts.Sort();
            for (int i = cuts.Count - 1; i > 0; i--)
                if (cuts[i] - cuts[i - 1] < Epsilon) cuts.RemoveAt(i == cuts.Count - 1 ? i - 1 : i);
        }

        private static bool InsideHole(Vector3 p)
        {
            foreach (Bounds hole in Holes)
            {
                Vector3 min = hole.min, max = hole.max;
                if (p.x > min.x && p.x < max.x && p.y > min.y && p.y < max.y && p.z > min.z && p.z < max.z) return true;
            }
            return false;
        }

        // Greedy merge: grow each unused solid cell along X, then Z, then Y, as far as every cell is solid and unused.
        private static void BuildCellColliders(bool[,,] solid)
        {
            int nx = solid.GetLength(0), ny = solid.GetLength(1), nz = solid.GetLength(2);
            var used = new bool[nx, ny, nz];

            bool Free(int x, int y, int z) => solid[x, y, z] && !used[x, y, z];

            bool BlockFree(int x0, int x1, int y0, int y1, int z0, int z1)
            {
                for (int x = x0; x <= x1; x++)
                for (int y = y0; y <= y1; y++)
                for (int z = z0; z <= z1; z++)
                    if (!Free(x, y, z)) return false;
                return true;
            }

            for (int y = 0; y < ny; y++)
            for (int z = 0; z < nz; z++)
            for (int x = 0; x < nx; x++)
            {
                if (!Free(x, y, z)) continue;
                int x1 = x, z1 = z, y1 = y;
                while (x1 + 1 < nx && Free(x1 + 1, y, z)) x1++;
                while (z1 + 1 < nz && BlockFree(x, x1, y, y, z1 + 1, z1 + 1)) z1++;
                while (y1 + 1 < ny && BlockFree(x, x1, y1 + 1, y1 + 1, z, z1)) y1++;

                for (int ux = x; ux <= x1; ux++)
                for (int uy = y; uy <= y1; uy++)
                for (int uz = z; uz <= z1; uz++)
                    used[ux, uy, uz] = true;

                var box = new Bounds();
                box.SetMinMax(new Vector3(Cuts[0][x], Cuts[1][y], Cuts[2][z]),
                    new Vector3(Cuts[0][x1 + 1], Cuts[1][y1 + 1], Cuts[2][z1 + 1]));
                ColliderBoxes.Add(box);
            }
        }

        // Greedy meshing: for each direction and each slice of cells, the faces of solid cells whose neighbour on
        // that side is empty are merged into rectangles, one quad each.
        private static void BuildCellFaces(bool[,,] solid)
        {
            int[] counts = { solid.GetLength(0), solid.GetLength(1), solid.GetLength(2) };
            var cell = new int[3];

            bool Solid(int[] c) =>
                c[0] >= 0 && c[0] < counts[0] && c[1] >= 0 && c[1] < counts[1] && c[2] >= 0 && c[2] < counts[2]
                && solid[c[0], c[1], c[2]];

            for (int d = 0; d < 3; d++)
            {
                int a = (d + 1) % 3, b = (d + 2) % 3;
                var mask = new bool[counts[a], counts[b]];

                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 normal = Vector3.zero;
                    normal[d] = side;

                    for (int slice = 0; slice < counts[d]; slice++)
                    {
                        for (int ia = 0; ia < counts[a]; ia++)
                        for (int ib = 0; ib < counts[b]; ib++)
                        {
                            cell[d] = slice; cell[a] = ia; cell[b] = ib;
                            bool here = Solid(cell);
                            cell[d] = slice + side;
                            mask[ia, ib] = here && !Solid(cell);
                        }

                        float plane = Cuts[d][side > 0 ? slice + 1 : slice];
                        for (int ib = 0; ib < counts[b]; ib++)
                        for (int ia = 0; ia < counts[a]; ia++)
                        {
                            if (!mask[ia, ib]) continue;
                            int ia1 = ia, ib1 = ib;
                            while (ia1 + 1 < counts[a] && mask[ia1 + 1, ib]) ia1++;
                            while (ib1 + 1 < counts[b] && RowSet(mask, ia, ia1, ib1 + 1)) ib1++;
                            for (int x = ia; x <= ia1; x++)
                            for (int y = ib; y <= ib1; y++)
                                mask[x, y] = false;

                            AddAxisQuad(d, a, b, plane, Cuts[a][ia], Cuts[a][ia1 + 1], Cuts[b][ib], Cuts[b][ib1 + 1], normal);
                        }
                    }
                }
            }
        }

        private static bool RowSet(bool[,] mask, int a0, int a1, int b)
        {
            for (int a = a0; a <= a1; a++)
                if (!mask[a, b]) return false;
            return true;
        }

        private static void AddAxisQuad(int d, int a, int b, float plane, float a0, float a1, float b0, float b1, Vector3 normal)
        {
            Vector3 Corner(float pa, float pb)
            {
                Vector3 p = Vector3.zero;
                p[d] = plane; p[a] = pa; p[b] = pb;
                return p;
            }

            Vector3 p00 = Corner(a0, b0), p10 = Corner(a1, b0), p11 = Corner(a1, b1), p01 = Corner(a0, b1);
            if (Vector3.Dot(Vector3.Cross(p10 - p00, p01 - p00), normal) > 0f) AddQuad(p00, p10, p11, p01);
            else AddQuad(p00, p01, p11, p10);
        }

        #endregion

        #region Mesh Primitives

        // Quad a-b-c-d with Cross(b - a, d - a) pointing out of the shape; triangle a-b-c with Cross(b - a, c - a)
        // pointing out. Points are in the canonical frame (see MapCanonical). Normals are flat (one per face).
        // The quad normal comes from its diagonals (same direction for any flat quad), so it still works when
        // two corners are the same point.
        private static void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            a = MapCanonical(a); b = MapCanonical(b); c = MapCanonical(c); d = MapCanonical(d);
            Vector3 n = Vector3.Cross(c - a, d - b).normalized;
            int i = Verts.Count;
            AddVertex(a, n); AddVertex(b, n); AddVertex(c, n); AddVertex(d, n);
            Tris.Add(i); Tris.Add(i + 1); Tris.Add(i + 2);
            Tris.Add(i); Tris.Add(i + 2); Tris.Add(i + 3);
        }

        private static void AddTri(Vector3 a, Vector3 b, Vector3 c)
        {
            a = MapCanonical(a); b = MapCanonical(b); c = MapCanonical(c);
            Vector3 n = Vector3.Cross(b - a, c - a).normalized;
            int i = Verts.Count;
            AddVertex(a, n); AddVertex(b, n); AddVertex(c, n);
            Tris.Add(i); Tris.Add(i + 1); Tris.Add(i + 2);
        }

        // World-space UVs projected on the face's own plane: V runs uphill along the face (so a slope isn't
        // stretched), U is horizontal. On flat faces V follows the block's back / forward axis. For an unturned
        // box this gives exactly the same UVs as the original axis-aligned version.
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
