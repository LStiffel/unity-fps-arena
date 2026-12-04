using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace MyFPS.Level.Editor
{
    /// <summary>
    /// Turns separate wall pieces into one <see cref="BlockoutWall"/>: "Merge Selected Blocks Into Wall" reads
    /// straight wall blocks (thin boxes) and arcs, and "Join Touching Paths" joins the paths of a wall whose ends
    /// meet. Both chain pieces whose ends touch into paths: a piece that comes back to where its chain started
    /// closes it into a loop, and at a junction of 3+ pieces the chain goes on through the straightest pair (the
    /// others become separate paths, cut flush against it by the wall).
    /// </summary>
    public static class BlockoutWallMerge
    {
        // A straight run or a curve, as a polyline in world (merge) or wall (join) space, at Y = 0.
        private class Piece
        {
            public List<Vector3> Points;
            public float Thickness;
            public float Bottom, Top;

            // Circular arc under 179°: can be replaced by a sharp corner plus the wall's corner radius.
            public bool IsArc, CanBeCorner;
            public Vector3 Corner;
            public float Radius;
            public float SegmentsPer90;
        }

        #region Merge

        [MenuItem("Tools/Blockout/Merge Selected Blocks Into Wall")]
        public static void MergeSelected()
        {
            BlockoutBox[] blocks = Selection.GetFiltered<BlockoutBox>(SelectionMode.Editable);
            var pieces = new List<Piece>();
            var used = new List<BlockoutBox>();
            var skipped = new List<string>();

            foreach (BlockoutBox block in blocks)
            {
                Piece piece = ReadBlock(block);
                if (piece == null) { skipped.Add(block.name); continue; }
                pieces.Add(piece);
                used.Add(block);
            }

            if (pieces.Count == 0)
            {
                EditorUtility.DisplayDialog("Merge Into Wall",
                    "Select the wall blocks to merge: plain (not hollow) Box blocks, used as straight walls, and Arc blocks.", "OK");
                return;
            }

            // Thickness: the most common one. Height: from the lowest bottom to the highest top.
            float thickness = pieces.GroupBy(p => Mathf.Round(p.Thickness * 100f)).OrderByDescending(g => g.Count()).First().First().Thickness;
            float bottom = pieces.Min(p => p.Bottom), top = pieces.Max(p => p.Top);
            float tolerance = Mathf.Max(0.05f, thickness * 0.5f);

            // First try with each arc replaced by a sharp corner and a shared corner radius, so the corners stay
            // editable. That only works if every corner of the result is one of those arcs and they all have the
            // same radius. Otherwise keep the arcs' exact points (sharp corners, radius 0).
            float radius = 0f, segmentsPer90 = 6f;
            List<(List<Vector3> points, bool closed)> paths = null;
            List<Piece> arcs = pieces.Where(p => p.IsArc).ToList();
            if (arcs.Count > 0 && arcs.All(a => a.CanBeCorner) && arcs.Max(a => a.Radius) - arcs.Min(a => a.Radius) < 0.05f)
            {
                var asCorners = pieces.Select(p => p.IsArc ? new List<Vector3> { p.Points[0], p.Corner, p.Points[p.Points.Count - 1] } : p.Points).ToList();
                var candidate = Chain(asCorners, tolerance);
                if (AllCornersAreArcs(candidate, arcs, tolerance))
                {
                    paths = candidate;
                    radius = arcs.Average(a => a.Radius);
                    segmentsPer90 = arcs.Average(a => a.SegmentsPer90);
                }
            }
            paths ??= Chain(pieces.Select(p => p.Points).ToList(), tolerance);

            // Pivot: middle of the layout, snapped, at the bottom of the walls.
            Vector3 min = Vector3.one * float.MaxValue, max = Vector3.one * float.MinValue;
            foreach (var path in paths)
            foreach (Vector3 p in path.points) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
            Vector3 pivot = BlockoutBoxEditor.SnapVector((min + max) * 0.5f);
            pivot.y = bottom;

            int group = Undo.GetCurrentGroup();
            BlockoutBox first = used[0];
            GameObject go = BlockoutWallEditor.CreateWallObject("Wall", pivot, first.GetComponent<MeshRenderer>().sharedMaterial);
            go.transform.SetParent(first.transform.parent, true);
            go.transform.SetSiblingIndex(first.transform.GetSiblingIndex());
            go.name = GameObjectUtility.GetUniqueNameForSibling(first.transform.parent, "Wall");
            go.layer = first.gameObject.layer;
            GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(first.gameObject));

            var wall = go.GetComponent<BlockoutWall>();
            wall.Height = top - bottom;
            wall.Thickness = thickness;
            wall.Alignment = BlockoutWallAlignment.Center;
            wall.CornerRadius = radius;
            wall.CornerSegments = Mathf.Max(1, Mathf.RoundToInt(segmentsPer90));
            foreach (var path in paths)
                wall.Paths.Add(new BlockoutWallPath { Closed = path.closed, Points = path.points.Select(p => Flat(p - pivot)).ToList() });
            wall.Rebuild();
            Undo.RegisterCreatedObjectUndo(go, "Merge Blocks Into Wall");

            foreach (BlockoutBox block in used) Undo.DestroyObjectImmediate(block.gameObject);
            Undo.SetCurrentGroupName("Merge Blocks Into Wall");
            Undo.CollapseUndoOperations(group);
            Selection.activeGameObject = go;

            string message = $"[Blockout] Merged {used.Count} block(s) into '{go.name}': {paths.Count} path(s) " +
                             $"({paths.Count(p => p.closed)} closed), {wall.Height:0.##} m high, {thickness:0.##} m thick" +
                             (radius > 0f ? $", corner radius {radius:0.##} m." : ", sharp corners.");
            if (pieces.Any(p => Mathf.Abs(p.Thickness - thickness) > 0.01f)) message += " The pieces had different thicknesses: used the most common one.";
            if (pieces.Any(p => Mathf.Abs(p.Top - top) > 0.01f || Mathf.Abs(p.Bottom - bottom) > 0.01f)) message += " The pieces had different heights: the wall goes from the lowest bottom to the highest top.";
            if (skipped.Count > 0) message += $" Skipped (not a thin plain box or an arc): {string.Join(", ", skipped)}.";
            Debug.Log(message, go);
        }

        [MenuItem("Tools/Blockout/Merge Selected Blocks Into Wall", true)]
        private static bool MergeSelectedValidate() => Selection.GetFiltered<BlockoutBox>(SelectionMode.Editable).Length > 0;

        // A plain box is a straight wall along its longer horizontal side; an arc is its centerline.
        private static Piece ReadBlock(BlockoutBox block)
        {
            Transform tr = block.transform;
            Vector3 size = block.Size;

            // A box at least twice as long as it is thick (so not a floor or a platform).
            if (block.Shape == BlockoutShape.Box && !block.Hollow && block.Openings.Count == 0
                && Mathf.Max(size.x, size.z) >= 2f * Mathf.Min(size.x, size.z))
            {
                bool alongX = size.x >= size.z;
                Vector3 axis = tr.rotation * (alongX ? Vector3.right : Vector3.forward);
                float half = (alongX ? size.x : size.z) * 0.5f;
                return new Piece
                {
                    Points = new List<Vector3> { Flat(tr.position - axis * half), Flat(tr.position + axis * half) },
                    Thickness = alongX ? size.z : size.x,
                    Bottom = tr.position.y - size.y * 0.5f,
                    Top = tr.position.y + size.y * 0.5f,
                };
            }

            if (block.Shape == BlockoutShape.Arc)
            {
                var points = new List<Vector3>();
                block.GetArcCenterline(points, out Vector3 ringCenter, out bool circular);
                var piece = new Piece
                {
                    Points = points.Select(Flat).ToList(),
                    Thickness = block.Thickness,
                    Bottom = tr.position.y - size.y * 0.5f,
                    Top = tr.position.y + size.y * 0.5f,
                    IsArc = true,
                };

                Vector3 center = Flat(ringCenter);
                Vector3 start = piece.Points[0], end = piece.Points[piece.Points.Count - 1];
                piece.Radius = (start - center).magnitude;
                piece.SegmentsPer90 = (piece.Points.Count - 1) * 90f / block.ArcAngle;
                if (circular && block.ArcAngle < 179f && piece.Radius > 0.001f)
                {
                    // The corner is where the tangents at both ends of the arc cross.
                    Vector3 tStart = Vector3.Cross(Vector3.up, start - center), tEnd = Vector3.Cross(Vector3.up, end - center);
                    if (Intersect(start, tStart, end, tEnd, out Vector3 corner))
                    {
                        piece.Corner = corner;
                        piece.CanBeCorner = true;
                    }
                }
                return piece;
            }

            return null;
        }

        private static bool AllCornersAreArcs(List<(List<Vector3> points, bool closed)> paths, List<Piece> arcs, float tolerance)
        {
            foreach (var (points, closed) in paths)
            {
                int n = points.Count;
                for (int i = 0; i < n; i++)
                {
                    if (!closed && (i == 0 || i == n - 1)) continue;
                    Vector3 p = points[i];
                    if (!arcs.Any(a => (a.Corner - p).magnitude < tolerance)) return false;
                }
            }
            return true;
        }

        #endregion

        #region Join

        /// <summary>Joins the open paths of a wall whose ends touch into longer paths (or loops).</summary>
        public static void JoinTouchingPaths(BlockoutWall wall)
        {
            var open = wall.Paths.Where(p => !p.Closed && p.Points.Count >= 2).ToList();
            if (open.Count == 0) return;

            float tolerance = Mathf.Max(0.05f, wall.Thickness * 0.5f);
            var chained = Chain(open.Select(p => p.Points.Select(Flat).ToList()).ToList(), tolerance);

            Undo.RecordObject(wall, "Join Wall Paths");
            wall.Paths.RemoveAll(p => open.Contains(p));
            foreach (var (points, closed) in chained) wall.Paths.Add(new BlockoutWallPath { Points = points, Closed = closed });
            wall.Rebuild();
        }

        /// <summary>Number of pairs of open path ends of the wall that touch (paths that could be joined).</summary>
        public static int CountTouchingEnds(BlockoutWall wall)
        {
            float tolerance = Mathf.Max(0.05f, wall.Thickness * 0.5f);
            var ends = new List<(int path, Vector3 point)>();
            for (int i = 0; i < wall.Paths.Count; i++)
            {
                BlockoutWallPath p = wall.Paths[i];
                if (p.Closed || p.Points.Count < 2) continue;
                ends.Add((i, Flat(p.Points[0])));
                ends.Add((i, Flat(p.Points[p.Points.Count - 1])));
            }

            int count = 0;
            for (int a = 0; a < ends.Count; a++)
            for (int b = a + 1; b < ends.Count; b++)
                if ((ends[a].point - ends[b].point).magnitude < tolerance && (ends[a].path != ends[b].path || wall.Paths[ends[a].path].Points.Count > 2))
                    count++;
            return count;
        }

        #endregion

        #region Chaining

        private class Node
        {
            public Vector3 Point;
            public readonly List<int> Pieces = new List<int>();
        }

        /// <summary>
        /// Chains polylines whose ends are within <paramref name="tolerance"/> of each other into paths, then
        /// removes repeated points and points in the middle of a straight line.
        /// </summary>
        private static List<(List<Vector3> points, bool closed)> Chain(List<List<Vector3>> pieces, float tolerance)
        {
            var nodes = new List<Node>();
            var ends = new int[pieces.Count, 2];

            int NodeAt(Vector3 p, int piece)
            {
                for (int i = 0; i < nodes.Count; i++)
                {
                    if ((nodes[i].Point - p).magnitude >= tolerance) continue;
                    nodes[i].Pieces.Add(piece);
                    return i;
                }
                var node = new Node { Point = p };
                node.Pieces.Add(piece);
                nodes.Add(node);
                return nodes.Count - 1;
            }

            for (int i = 0; i < pieces.Count; i++)
            {
                ends[i, 0] = NodeAt(pieces[i][0], i);
                ends[i, 1] = NodeAt(pieces[i][pieces[i].Count - 1], i);
            }

            var used = new bool[pieces.Count];
            var result = new List<(List<Vector3>, bool)>();

            // Oriented copy of a piece leaving `node`.
            List<Vector3> Leaving(int piece, int node)
            {
                var pts = new List<Vector3>(pieces[piece]);
                if (ends[piece, 0] != node) pts.Reverse();
                return pts;
            }

            int OtherEnd(int piece, int node) => ends[piece, 0] == node ? ends[piece, 1] : ends[piece, 0];

            // Extends the chain from its last point (at `node`) for as long as there's a piece to go on with.
            // Returns true if it came back to `startNode`.
            bool Extend(List<Vector3> chain, int node, int startNode)
            {
                while (true)
                {
                    if (node == startNode) return true;

                    Vector3 arrive = (chain[chain.Count - 1] - chain[chain.Count - 2]).normalized;
                    int next = -1;
                    float best = 0.7f; // at a junction, only go on nearly straight
                    var candidates = nodes[node].Pieces.Where(p => !used[p]).Distinct().ToList();
                    if (nodes[node].Pieces.Count == 2 && candidates.Count == 1) next = candidates[0];
                    else
                    {
                        foreach (int c in candidates)
                        {
                            List<Vector3> pts = Leaving(c, node);
                            float straight = Vector3.Dot(arrive, (pts[1] - pts[0]).normalized);
                            if (straight > best) { best = straight; next = c; }
                        }
                    }
                    if (next < 0) return false;

                    used[next] = true;
                    List<Vector3> leaving = Leaving(next, node);
                    chain.AddRange(leaving.Skip(1));
                    node = OtherEnd(next, node);
                }
            }

            void Add(List<Vector3> chain, bool closed)
            {
                if (closed && chain.Count > 1) chain.RemoveAt(chain.Count - 1);
                Simplify(chain, closed);
                if (closed && chain.Count < 3) closed = false;
                if (chain.Count >= 2) result.Add((chain, closed));
            }

            // Open chains first, from their free ends, so they start where the wall really starts.
            for (int n = 0; n < nodes.Count; n++)
            {
                if (nodes[n].Pieces.Count != 1 || used[nodes[n].Pieces[0]]) continue;
                int piece = nodes[n].Pieces[0];
                used[piece] = true;
                List<Vector3> chain = Leaving(piece, n);
                Extend(chain, OtherEnd(piece, n), -1);
                Add(chain, false);
            }

            // Then loops and pieces between junctions: go forward, and backward if it didn't close.
            for (int piece = 0; piece < pieces.Count; piece++)
            {
                if (used[piece]) continue;
                used[piece] = true;
                List<Vector3> chain = new List<Vector3>(pieces[piece]);
                int start = ends[piece, 0];
                bool closed = Extend(chain, ends[piece, 1], start);
                if (!closed)
                {
                    chain.Reverse();
                    Extend(chain, start, -1);
                }
                Add(chain, closed);
            }

            return result;
        }

        // Drops repeated points and points in the middle of a straight line.
        private static void Simplify(List<Vector3> points, bool closed)
        {
            bool changed = true;
            while (changed && points.Count > 2)
            {
                changed = false;
                int n = points.Count;
                for (int i = 0; i < n; i++)
                {
                    if (!closed && (i == 0 || i == n - 1)) continue;
                    Vector3 a = points[(i - 1 + n) % n], b = points[i], c = points[(i + 1) % n];
                    bool repeated = (b - a).magnitude < 0.001f;
                    bool straight = !repeated && (c - b).magnitude > 0.001f && Vector3.Angle(b - a, c - b) < 0.1f;
                    if (!repeated && !straight) continue;
                    points.RemoveAt(i);
                    changed = true;
                    break;
                }
            }
        }

        #endregion

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        private static bool Intersect(Vector3 p1, Vector3 d1, Vector3 p2, Vector3 d2, out Vector3 point)
        {
            float denom = d1.x * d2.z - d1.z * d2.x;
            point = p1;
            if (Mathf.Abs(denom) < 1e-6f) return false;
            float t = ((p2.x - p1.x) * d2.z - (p2.z - p1.z) * d2.x) / denom;
            point = p1 + d1 * t;
            return true;
        }
    }
}
