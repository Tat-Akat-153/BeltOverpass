using System;
using System.Collections.Generic;

namespace BeltOverpass.Core
{
    public enum BypassMode
    {
        None = 0,
        Vertical = 1,
        Lateral = 2
    }

    public sealed class CombinedOptions
    {
        public SquareOptions Vertical = new SquareOptions();
        public LateralOptions Lateral = new LateralOptions();
        /// <summary>Per obstacle (indexed by its first node): 0 auto, 1 vertical, 2 lateral.</summary>
        public int[] ForcedMode;
        /// <summary>Per obstacle requested lateral cells; 0 means one cell.</summary>
        public int[] LateralCells;
        /// <summary>Per obstacle side (+1/-1); 0 means the default side.</summary>
        public int[] LateralSide;
        /// <summary>Per obstacle taper on the approach side; 0 automatic, -1 none (start at the obstacle), &gt;0 explicit.</summary>
        public int[] LateralTaper;
        /// <summary>Per obstacle taper on the far side; 0 follows the approach taper.</summary>
        public int[] LateralTaperOut;
    }

    /// <summary>One obstacle and the bypass mode chosen for it.</summary>
    public sealed class CombinedSpan
    {
        public int ObstacleFirst;
        public int ObstacleLast;
        public BypassMode Mode;
        /// <summary>First node this span changes, including columns or lateral ramps.</summary>
        public int RangeFirst;
        /// <summary>Last node this span changes, including columns or lateral ramps.</summary>
        public int RangeLast;
        /// <summary>Vertical climb or sideways offset in metres; the two are compared.</summary>
        public float Cost;
        // Vertical spans.
        public int AscentFoot = -1;
        public int DescentFoot = -1;
        public float TopRadius;
        public float Climb;
        public float[] Radii;
        public int[] Anchors;
        // Lateral spans.
        public int Cells;
        public int Side;
        /// <summary>Ramp-in length on the approach side.</summary>
        public int Taper;
        /// <summary>Ramp-out length; 0 keeps the full offset to a free cursor end.</summary>
        public int TaperOut;
        public float LateralDistance;
    }

    public sealed class CombinedPlan
    {
        public bool Found;
        public string FailureReason;
        public float[] Radii;
        public int[] Anchors;
        public float[] LateralOffsets;
        public List<CombinedSpan> Spans = new List<CombinedSpan>();
        public float TotalCost;
        public int VerticalCount;
        public int LateralCount;
    }

    /// <summary>
    /// Per-obstacle bypass planner: for every obstacle run both a vertical climb and a
    /// sideways offset are computed, the shorter one is kept, and all chosen spans are
    /// merged into one profile. Long belts can therefore climb over one machine and go
    /// around the next. No Unity dependency.
    /// </summary>
    public static class CombinedPlanner
    {
        public static CombinedPlan Plan(IList<PathNode> nodes, CombinedOptions options)
        {
            if (nodes == null || nodes.Count < 5) return Failure("路径太短，无法布置避障");
            if (options == null) options = new CombinedOptions();
            if (options.Vertical == null) options.Vertical = new SquareOptions();
            if (options.Lateral == null) options.Lateral = new LateralOptions();
            int n = nodes.Count;
            var radii = new float[n];
            var anchors = new int[n];
            var lateral = new float[n];
            for (int i = 0; i < n; i++)
            {
                radii[i] = nodes[i].Radius;
                anchors[i] = -1;
            }

            var obstacles = SquarePlanner.Obstacles(nodes, options.Vertical.MinRadius);
            if (obstacles.Count == 0) return Failure("没有需要绕行的碰撞");

            var spans = new List<CombinedSpan>();
            int previousRangeLast = -1;

            foreach (int[] obstacle in obstacles)
            {
                int first = obstacle[0];
                int last = obstacle[1];
                int forced = At(options.ForcedMode, first);

                SquareSpan vspan;
                string vreason;
                bool vOk = SquarePlanner.TryVerticalSpan(nodes, first, last, options.Vertical, out vspan, out vreason);
                CombinedSpan voption = null;
                if (vOk) voption = BuildVertical(vspan);

                CombinedSpan lspan;
                string lreason;
                bool lOk = TryLateral(nodes, first, last, options, out lspan, out lreason);

                BypassMode mode;
                if (forced == 1)
                {
                    if (!vOk) return Failure("垂直避障不可用：" + vreason);
                    mode = BypassMode.Vertical;
                }
                else if (forced == 2)
                {
                    if (!lOk) return Failure("左右避障不可用：" + lreason);
                    mode = BypassMode.Lateral;
                }
                else if (vOk && lOk)
                {
                    // Shorter wins; on a tie the default stays vertical.
                    mode = lspan.Cost < voption.Cost - 0.0001f ? BypassMode.Lateral : BypassMode.Vertical;
                }
                else if (vOk)
                {
                    mode = BypassMode.Vertical;
                }
                else if (lOk)
                {
                    mode = BypassMode.Lateral;
                }
                else
                {
                    return Failure("障碍 " + first + ".." + last + " 上下与左右都不可用：" + vreason + "；" + lreason);
                }

                CombinedSpan chosen = mode == BypassMode.Vertical ? voption : lspan;
                if (chosen.RangeFirst <= previousRangeLast)
                {
                    // The preferred span collides with the previous one; try the other mode.
                    CombinedSpan other = mode == BypassMode.Vertical ? lspan : voption;
                    if (forced == 0 && other != null && other.RangeFirst > previousRangeLast)
                        chosen = other;
                }
                if (chosen.RangeFirst <= previousRangeLast && chosen.Mode == BypassMode.Lateral)
                {
                    // Shorten the ramp-in until it fits behind the previous span.
                    while (chosen.RangeFirst <= previousRangeLast && chosen.Taper > 0)
                        chosen = WithTaper(chosen, chosen.Taper - 1, chosen.TaperOut);
                }
                if (chosen.RangeFirst <= previousRangeLast && spans.Count > 0)
                {
                    // Shorten the previous lateral span's ramp-out until it frees room.
                    CombinedSpan prev = spans[spans.Count - 1];
                    while (prev.Mode == BypassMode.Lateral && prev.TaperOut > 1 &&
                           prev.RangeLast >= chosen.RangeFirst)
                    {
                        prev = WithTaper(prev, prev.Taper, prev.TaperOut - 1);
                        spans[spans.Count - 1] = prev;
                        previousRangeLast = prev.RangeLast;
                    }
                }
                if (chosen.RangeFirst <= previousRangeLast)
                    return Failure($"障碍 {first}..{last} 与相邻避障范围重叠");

                spans.Add(chosen);
                previousRangeLast = chosen.RangeLast;
            }

            float total = 0f;
            var plan = new CombinedPlan
            {
                Found = true,
                Radii = radii,
                Anchors = anchors,
                LateralOffsets = lateral,
                Spans = spans
            };
            foreach (var span in spans)
            {
                total += span.Cost;
                if (span.Mode == BypassMode.Vertical)
                {
                    plan.VerticalCount++;
                    for (int i = span.RangeFirst; i <= span.RangeLast; i++)
                    {
                        if (span.Radii != null) radii[i] = span.Radii[i];
                        if (span.Anchors != null) anchors[i] = span.Anchors[i];
                    }
                }
                else
                {
                    plan.LateralCount++;
                    for (int i = span.RangeFirst; i <= span.RangeLast; i++)
                        lateral[i] = span.Side * span.LateralDistance * LateralWeight(span, i);
                }
            }
            plan.TotalCost = total;
            return plan;
        }

        private static CombinedSpan BuildVertical(SquareSpan vspan)
        {
            return new CombinedSpan
            {
                ObstacleFirst = vspan.ObstacleFirst,
                ObstacleLast = vspan.ObstacleLast,
                Mode = BypassMode.Vertical,
                RangeFirst = vspan.RangeFirst,
                RangeLast = vspan.RangeLast,
                AscentFoot = vspan.AscentFoot,
                DescentFoot = vspan.DescentFoot,
                TopRadius = vspan.TopRadius,
                Climb = vspan.Climb,
                Cost = vspan.Climb,
                Radii = vspan.Radii,
                Anchors = vspan.Anchors
            };
        }

        private static bool TryLateral(IList<PathNode> nodes, int first, int last,
            CombinedOptions options, out CombinedSpan span, out string reason)
        {
            span = null;
            reason = null;
            var lateral = options.Lateral;
            int n = nodes.Count;
            int cells = At(options.LateralCells, first);
            if (cells <= 0) cells = Math.Max(1, lateral.Cells);
            if (cells > Math.Max(1, lateral.MaxCells))
            {
                reason = $"障碍 {first}..{last} 的左右偏移超过上限";
                return false;
            }
            int side = At(options.LateralSide, first);
            if (side == 0) side = lateral.Side >= 0 ? 1 : -1;
            side = side >= 0 ? 1 : -1;

            int maxTaper = Math.Max(1, lateral.MaxTaper);
            int requestedIn = At(options.LateralTaper, first);
            int autoTaper = Math.Max(1, (int)Math.Ceiling(cells / 0.65f));
            int taperIn;
            if (requestedIn < 0)
            {
                // Explicitly start the offset at the obstacle, past a nearby bend.
                taperIn = 0;
            }
            else
            {
                if (requestedIn == 0) requestedIn = autoTaper;
                requestedIn = Math.Max(1, Math.Min(requestedIn, maxTaper));
                taperIn = requestedIn;
                // A bend or the start can be too close to the obstacle for a ramp-in; moving
                // the start of the offset forward (taper 0) lets the bypass begin right at the
                // obstacle without shifting the fixed start or the bend.
                while (taperIn > 0 && first - taperIn < 1) taperIn--;
            }
            if (first - taperIn < 1)
            {
                reason = $"障碍 {first}..{last} 两侧没有足够的引道";
                return false;
            }
            int requestedOut = At(options.LateralTaperOut, first);
            if (requestedOut <= 0)
                requestedOut = requestedIn > 0 ? Math.Min(requestedIn, maxTaper) : Math.Min(autoTaper, maxTaper);
            requestedOut = Math.Max(1, Math.Min(requestedOut, maxTaper));

            int taperOut;
            int rangeLast;
            bool endFree = !nodes[n - 1].FixedHeight;
            if (last + requestedOut <= n - 2)
            {
                taperOut = requestedOut;
                rangeLast = last + taperOut;
            }
            else if (endFree)
            {
                // A free cursor end needs no ramp-out: keep the full offset to the last node.
                taperOut = 0;
                rangeLast = n - 1;
            }
            else
            {
                taperOut = requestedOut;
                while (taperOut > 1 && last + taperOut > n - 2) taperOut--;
                if (last + taperOut > n - 2)
                {
                    reason = $"障碍 {first}..{last} 两侧没有足够的引道";
                    return false;
                }
                rangeLast = last + taperOut;
            }

            int rangeFirst = first - taperIn;
            for (int i = rangeFirst; i <= rangeLast; i++)
            {
                if (!nodes[i].FixedHeight) continue;
                reason = $"障碍 {first}..{last} 的避障范围内有固定接口";
                return false;
            }

            float distance = cells * lateral.CellSize;
            span = new CombinedSpan
            {
                ObstacleFirst = first,
                ObstacleLast = last,
                Mode = BypassMode.Lateral,
                RangeFirst = rangeFirst,
                RangeLast = rangeLast,
                Cost = distance,
                Cells = cells,
                Side = side,
                Taper = taperIn,
                TaperOut = taperOut,
                LateralDistance = distance
            };
            return true;
        }

        private static float LateralWeight(CombinedSpan span, int i)
        {
            if (i < span.ObstacleFirst)
                return (i - span.RangeFirst + 1) / (float)Math.Max(1, span.Taper);
            if (i > span.ObstacleLast)
                return span.TaperOut <= 0
                    ? 1f
                    : (span.ObstacleLast + span.TaperOut - i + 1) / (float)span.TaperOut;
            return 1f;
        }

        private static CombinedSpan WithTaper(CombinedSpan span, int taperIn, int taperOut)
        {
            return new CombinedSpan
            {
                ObstacleFirst = span.ObstacleFirst,
                ObstacleLast = span.ObstacleLast,
                Mode = BypassMode.Lateral,
                RangeFirst = span.ObstacleFirst - taperIn,
                RangeLast = taperOut <= 0 ? span.RangeLast : span.ObstacleLast + taperOut,
                Cost = span.Cost,
                Cells = span.Cells,
                Side = span.Side,
                Taper = taperIn,
                TaperOut = taperOut,
                LateralDistance = span.LateralDistance
            };
        }

        private static int At(int[] values, int index) =>
            values != null && index >= 0 && index < values.Length ? values[index] : 0;

        private static CombinedPlan Failure(string reason) =>
            new CombinedPlan { Found = false, FailureReason = reason };
    }
}
