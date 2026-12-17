using System;
using System.Collections.Generic;

namespace BeltOverpass.Core
{
    /// <summary>One vertical bypass: a flat top over the obstacle with stair-stepped approaches.</summary>
    public sealed class SquareSpan
    {
        /// <summary>First node of the obstacle this span clears.</summary>
        public int ObstacleFirst;
        /// <summary>Last node of the obstacle this span clears.</summary>
        public int ObstacleLast;
        /// <summary>Ground node at the foot of the ascent column.</summary>
        public int AscentFoot;
        /// <summary>Ground node at the foot of the descent column, or the node count when the free end stays elevated.</summary>
        public int DescentFoot;
        /// <summary>True when the drag ends before a descent column can be placed.</summary>
        public bool FreeEnd;
        /// <summary>First node whose height or position this span changes.</summary>
        public int RangeFirst;
        /// <summary>Last node whose height or position this span changes.</summary>
        public int RangeLast;
        /// <summary>Constant absolute radius of the top plateau.</summary>
        public float TopRadius;
        /// <summary>Height of the top plateau above the higher foot, in metres.</summary>
        public float Climb;
        /// <summary>Absolute radius per node; untouched nodes keep their baseline radius.</summary>
        public float[] Radii;
        /// <summary>Node whose horizontal position this node adopts, or -1 to keep its own.</summary>
        public int[] Anchors;
    }

    public sealed class SquarePlan
    {
        public bool Found;
        public string FailureReason;
        public float[] Radii;
        /// <summary>Node whose horizontal position this node adopts, or -1 to keep its own.</summary>
        public int[] Anchors;
        public List<SquareSpan> Spans = new List<SquareSpan>();
        /// <summary>Height of the tallest column above its foot, in metres.</summary>
        public float Climb;
    }

    public sealed class SquareOptions
    {
        public float HeightStep = 2f / 3f;
        public int MaxRaiseSteps = 24;
        public float AbsoluteMaxRadius = float.MaxValue;
        /// <summary>How many nodes a blocked column may move away from the obstacle.</summary>
        public int MaxColumnShift = 4;
        /// <summary>Learned per-node minimum absolute radius from native collision checks.</summary>
        public float[] MinRadius;
        /// <summary>Extra outward shift of the ascent column, indexed by the obstacle's first node.</summary>
        public int[] AscentShift;
        /// <summary>Extra outward shift of the descent column, indexed by the obstacle's first node.</summary>
        public int[] DescentShift;
    }

    /// <summary>
    /// Square bypass: one flat top at a constant absolute radius above the obstacle, reached
    /// by vertical columns. The whole affected stretch is first treated as one block at the
    /// top height; when approach nodes are available the block is carved into one-level
    /// stairs (vertical step, flat tread, vertical step...), which moves tall columns away
    /// from machines and the belts around them. No Unity dependency.
    /// </summary>
    public static class SquarePlanner
    {
        /// <summary>Runs of nodes that must be raised, merged when the gap cannot host two columns.</summary>
        public static List<int[]> Obstacles(IList<PathNode> nodes, float[] minRadius)
        {
            var result = new List<int[]>();
            int n = nodes.Count;
            for (int i = 0; i < n; i++)
            {
                if (!NeedsRaise(nodes, i, minRadius)) continue;
                int first = i;
                while (i + 1 < n && NeedsRaise(nodes, i + 1, minRadius)) i++;
                if (result.Count > 0 && first - result[result.Count - 1][1] < 4)
                {
                    result[result.Count - 1][1] = i;
                    continue;
                }
                result.Add(new[] { first, i });
            }
            return result;
        }

        public static SquarePlan Plan(IList<PathNode> nodes, SquareOptions options)
        {
            if (nodes == null || nodes.Count < 5) return Failure("路径太短，无法布置垂直台阶");
            if (options == null) options = new SquareOptions();
            int n = nodes.Count;
            var radii = new float[n];
            var anchors = new int[n];
            for (int i = 0; i < n; i++)
            {
                radii[i] = nodes[i].Radius;
                anchors[i] = -1;
            }

            var plan = new SquarePlan { Found = true, Radii = radii, Anchors = anchors };
            var obstacles = Obstacles(nodes, options.MinRadius);
            int previousRangeLast = -1;
            for (int k = 0; k < obstacles.Count; k++)
            {
                int first = obstacles[k][0];
                int last = obstacles[k][1];
                SquareSpan span;
                string reason;
                if (!TryVerticalSpan(nodes, first, last, options, out span, out reason))
                    return Failure(reason);
                // Neighbouring spans must keep one ground node between their columns.
                if (span.RangeFirst <= previousRangeLast ||
                    (k + 1 < obstacles.Count && span.RangeLast >= obstacles[k + 1][0] - 1))
                    return Failure($"障碍 {first}..{last} 与相邻障碍的升降位置重叠");
                previousRangeLast = span.RangeLast;

                for (int i = span.RangeFirst; i <= span.RangeLast; i++)
                {
                    radii[i] = span.Radii[i];
                    anchors[i] = span.Anchors[i];
                }
                if (span.Climb > plan.Climb) plan.Climb = span.Climb;
                plan.Spans.Add(span);
            }
            return plan;
        }

        /// <summary>
        /// Vertical bypass for one obstacle run. The whole stretch from the ascent foot to the
        /// descent foot is first raised to one block height; approach nodes are then carved into
        /// single-level stairs, and the obstacle nodes keep the flat top. When the drag ends
        /// right after the obstacle, the plateau extends to the free cursor node instead of
        /// demanding a descent column that cannot fit. Overlap with other spans is checked by
        /// the caller.
        /// </summary>
        public static bool TryVerticalSpan(IList<PathNode> nodes, int first, int last,
            SquareOptions options, out SquareSpan span, out string reason)
        {
            span = null;
            reason = null;
            if (nodes == null || nodes.Count < 5)
            {
                reason = "路径太短，无法布置垂直台阶";
                return false;
            }
            if (options == null) options = new SquareOptions();
            int n = nodes.Count;
            if (first < 1 || last > n - 1 || first > last)
            {
                reason = "障碍范围无效";
                return false;
            }

            int ascentFoot = Foot(nodes, first - 1, -1, Shift(options.AscentShift, first), options.MinRadius, false);
            if (ascentFoot < 0)
                ascentFoot = Foot(nodes, first - 1, -1, Shift(options.AscentShift, first), options.MinRadius, true);
            if (ascentFoot < 0)
            {
                reason = $"障碍 {first}..{last} 之前没有可竖起的位置";
                return false;
            }
            int descentFoot = Foot(nodes, last + 1, 1, Shift(options.DescentShift, first), options.MinRadius, false);
            if (descentFoot < 0)
                descentFoot = Foot(nodes, last + 1, 1, Shift(options.DescentShift, first), options.MinRadius, true);
            // The raised run needs one node for the top of each column.
            if (descentFoot >= 0)
            {
                for (int guard = 0; descentFoot - ascentFoot < 3 && guard <= options.MaxColumnShift; guard++)
                {
                    int next = Foot(nodes, descentFoot + 1, 1, 0, options.MinRadius, false);
                    if (next < 0) next = Foot(nodes, descentFoot + 1, 1, 0, options.MinRadius, true);
                    if (next < 0) break;
                    descentFoot = next;
                }
            }
            bool freeEnd = false;
            if (descentFoot < 0)
            {
                bool endFree = !nodes[n - 1].FixedHeight;
                if (endFree && last >= n - 3)
                {
                    freeEnd = true;
                    descentFoot = n;
                }
                else
                {
                    reason = $"障碍 {first}..{last} 之后没有可落下的位置";
                    return false;
                }
            }

            int liftEnd = freeEnd ? n - 1 : descentFoot - 1;
            // A free end needs one column top plus at least one flat node so the last node
            // stays level with its predecessor; step the foot outward until that fits.
            while (freeEnd && liftEnd - ascentFoot < 2)
            {
                int wider = Foot(nodes, ascentFoot - 1, -1, 0, options.MinRadius, false);
                if (wider < 0) wider = Foot(nodes, ascentFoot - 1, -1, 0, options.MinRadius, true);
                if (wider < 0)
                {
                    reason = $"障碍 {first}..{last} 之后没有可落下的位置";
                    return false;
                }
                ascentFoot = wider;
            }
            int liftStart = ascentFoot + 1;
            if (liftEnd - liftStart + 1 < 2)
            {
                reason = $"障碍 {first}..{last} 太窄，垂直台阶至少需要两个抬高节点";
                return false;
            }

            float step = options.HeightStep;
            float top = float.NegativeInfinity;
            float cap = options.AbsoluteMaxRadius;
            for (int i = liftStart; i <= liftEnd; i++)
            {
                float need = nodes[i].Radius + step;
                if (options.MinRadius != null && i < options.MinRadius.Length && options.MinRadius[i] > need)
                    need = options.MinRadius[i];
                if (need > top) top = need;
                float limit = nodes[i].Radius + options.MaxRaiseSteps * step;
                if (limit < cap) cap = limit;
            }

            float leftBase = nodes[ascentFoot].Radius;
            float rightBase = freeEnd ? leftBase : nodes[descentFoot].Radius;
            float footR = Math.Max(leftBase, rightBase);
            // Keep the block top on the same absolute step grid as both feet so every stair
            // is a whole number of levels and the raised run stays level across terrain.
            int kLeft = Math.Max(1, (int)Math.Ceiling((top - leftBase) / step - 0.0002));
            int kRight = freeEnd ? kLeft : Math.Max(1, (int)Math.Ceiling((top - rightBase) / step - 0.0002));
            float topR = Math.Max(top, Math.Max(leftBase + kLeft * step, rightBase + kRight * step));
            if (topR > cap + 0.0001f)
            {
                reason = $"障碍 {first}..{last} 的净空超过最大上升高度或建造高度上限";
                return false;
            }

            var radii = new float[n];
            var anchors = new int[n];
            for (int i = 0; i < n; i++)
            {
                radii[i] = nodes[i].Radius;
                anchors[i] = -1;
            }
            // The big block: every lifted node starts at the top height.
            for (int i = liftStart; i <= liftEnd; i++) radii[i] = topR;

            CarveAscent(nodes, ascentFoot, first, kLeft, topR, step, radii, anchors);
            if (freeEnd)
            {
                // The last node stays unanchored and level with its predecessor.
                anchors[n - 1] = -1;
                radii[n - 1] = radii[n - 2];
            }
            else
            {
                CarveDescent(nodes, descentFoot, last, kRight, topR, step, radii, anchors);
            }

            span = new SquareSpan
            {
                ObstacleFirst = first,
                ObstacleLast = last,
                AscentFoot = ascentFoot,
                DescentFoot = descentFoot,
                FreeEnd = freeEnd,
                RangeFirst = ascentFoot,
                RangeLast = freeEnd ? n - 1 : descentFoot,
                TopRadius = topR,
                Climb = topR - footR,
                Radii = radii,
                Anchors = anchors
            };
            return true;
        }

        /// <summary>
        /// Carve the left side of the block into stairs: pairs of (vertical step anchored to
        /// the previous tread, flat tread) while approach nodes allow, then one step up to the
        /// top plateau. With no approach room this is the original single ascent column.
        /// </summary>
        private static void CarveAscent(IList<PathNode> nodes, int foot, int first, int levels,
            float topR, float step, float[] radii, int[] anchors)
        {
            int room = first - foot - 1;
            if (room <= 0)
            {
                anchors[foot + 1] = foot;
                radii[foot + 1] = topR;
                return;
            }
            float baseRadius = nodes[foot].Radius;
            int stairs = Math.Min(levels - 1, (room - 1) / 2);
            for (int j = 1; j <= stairs; j++)
            {
                int stepIdx = foot + 2 * j - 1;
                int treadIdx = foot + 2 * j;
                float levelR = LevelRadius(baseRadius, j, step, topR, nodes[stepIdx], nodes[treadIdx]);
                radii[stepIdx] = levelR;
                anchors[stepIdx] = foot + 2 * j - 2;
                radii[treadIdx] = levelR;
                anchors[treadIdx] = -1;
            }
            int topStepIdx = foot + 2 * stairs + 1;
            radii[topStepIdx] = topR;
            anchors[topStepIdx] = topStepIdx - 1;
        }

        /// <summary>Symmetric descent carve from the right foot.</summary>
        private static void CarveDescent(IList<PathNode> nodes, int foot, int last, int levels,
            float topR, float step, float[] radii, int[] anchors)
        {
            int room = foot - last - 1;
            if (room <= 0)
            {
                anchors[foot - 1] = foot;
                radii[foot - 1] = topR;
                return;
            }
            float baseRadius = nodes[foot].Radius;
            int stairs = Math.Min(levels - 1, (room - 1) / 2);
            for (int j = 1; j <= stairs; j++)
            {
                int stepIdx = foot - (2 * j - 1);
                int treadIdx = foot - 2 * j;
                float levelR = LevelRadius(baseRadius, j, step, topR, nodes[stepIdx], nodes[treadIdx]);
                radii[stepIdx] = levelR;
                anchors[stepIdx] = foot - (2 * j - 2);
                radii[treadIdx] = levelR;
                anchors[treadIdx] = -1;
            }
            int topStepIdx = foot - (2 * stairs + 1);
            radii[topStepIdx] = topR;
            anchors[topStepIdx] = topStepIdx + 1;
        }

        private static float LevelRadius(float baseRadius, int level, float step, float topR,
            PathNode a, PathNode b)
        {
            float levelR = baseRadius + level * step;
            float need = Math.Max(a.Radius, b.Radius) + step;
            if (levelR < need) levelR = need;
            return Math.Min(levelR, topR);
        }

        private static bool NeedsRaise(IList<PathNode> nodes, int index, float[] minRadius)
        {
            if (nodes[index].Collision) return true;
            return minRadius != null && index < minRadius.Length && minRadius[index] > nodes[index].Radius + 0.01f;
        }

        private static int Shift(int[] shifts, int index) =>
            shifts != null && index >= 0 && index < shifts.Length ? shifts[index] : 0;

        /// <summary>
        /// Nearest node that can carry a column: a free, straight, unraised ground node
        /// whose neighbour towards the obstacle can be lifted. Scans away from the obstacle.
        /// </summary>
        private static int Foot(IList<PathNode> nodes, int start, int step, int extraShift, float[] minRadius,
            bool allowLiftedJunction)
        {
            int n = nodes.Count;
            int index = -1;
            for (int i = start; i >= 1 && i <= n - 2; i += step)
            {
                if (CanCarry(nodes, i, step, minRadius, allowLiftedJunction))
                {
                    index = i;
                    break;
                }
            }
            if (index < 0 || extraShift <= 0) return index;
            for (int i = index + step * extraShift; i >= 1 && i <= n - 2; i += step)
                if (CanCarry(nodes, i, step, minRadius, allowLiftedJunction)) return i;
            return -1;
        }

        private static bool CanCarry(IList<PathNode> nodes, int foot, int step, float[] minRadius,
            bool allowLiftedJunction)
        {
            int top = foot - step;
            if (top < 1 || top > nodes.Count - 2) return false;
            var ground = nodes[foot];
            if (ground.FixedHeight || ground.Junction || NeedsRaise(nodes, foot, minRadius)) return false;
            var lifted = nodes[top];
            if (lifted.FixedHeight) return false;
            // A bend as the column top is only a last resort: the column replaces the
            // corner, so the search first keeps going forward past the bend for a clean
            // straight node and only falls back to the bend itself when none exists.
            return allowLiftedJunction || !lifted.Junction;
        }

        private static SquarePlan Failure(string reason) =>
            new SquarePlan { Found = false, FailureReason = reason };
    }
}
