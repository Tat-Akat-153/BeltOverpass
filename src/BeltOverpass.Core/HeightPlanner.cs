using System;
using System.Collections.Generic;

namespace BeltOverpass.Core
{
    /// <summary>
    /// One explicit hotkey invocation. The session stays armed while the user extends
    /// the current drag, then ends when a path is committed, restored or closed.
    /// This type has no Unity dependency so the interaction lifecycle can be tested.
    /// </summary>
    public sealed class DragOverpassSession
    {
        public bool Armed { get; private set; }
        public string Fingerprint { get; private set; }

        public void Arm(string fingerprint)
        {
            Armed = true;
            Fingerprint = fingerprint;
        }

        /// <summary>Returns true when an already observed path changed.</summary>
        public bool Observe(string fingerprint)
        {
            if (Fingerprint == fingerprint) return false;
            bool hadPrevious = Fingerprint != null;
            Fingerprint = fingerprint;
            return hadPrevious;
        }

        public void Disarm()
        {
            Armed = false;
        }
    }

    /// <summary>One native belt preview node, expressed in planet-relative radial units.</summary>
    public struct PathNode
    {
        public float Radius;
        public float HorizontalDistanceToNext;
        public float GroundMinimumRadius;
        public bool Collision;
        public bool FixedHeight;
        public bool Junction;
    }

    public sealed class PlanOptions
    {
        /// <summary>Half of the game's 4/3 height grid.</summary>
        public float HeightStep = 2f / 3f;
        public float MaxSlope = 0.72f;
        public int MaxRaiseSteps = 18;
        public int MaxLowerSteps = 9;
        public float AbsoluteMaxRadius = float.MaxValue;
        public int MaxNodes = 4096;
        public bool PreferLowerOnTie = true;
        /// <summary>1 = try raising, -1 = try lowering, 0 = free.</summary>
        public int Direction;
        /// <summary>Required clearance displacement at collision nodes, in half steps.</summary>
        public int TargetSteps = 1;
        /// <summary>
        /// Controller mode: every original collision starts at one half-step and only
        /// the node that still collides learns a larger clearance. TargetSteps is not
        /// applied globally in this mode, which preserves stepped multi-obstacle paths.
        /// </summary>
        public bool UsePerNodeClearance;
        /// <summary>
        /// Allow an arbitrary height change between adjacent nodes instead of a
        /// slope-limited ramp. Only usable when the game's vertical belt construction
        /// tech is unlocked; the native condition check still decides every candidate.
        /// </summary>
        public bool VerticalJumps;
        public bool[] AdditionalFixedNodes;
        /// <summary>Per-node minimum raise learned from native collision checks.</summary>
        public int[] RequiredRaiseSteps;
        /// <summary>Per-node minimum lowering magnitude learned from native collision checks.</summary>
        public int[] RequiredLowerSteps;
    }

    public sealed class HeightPlan
    {
        public bool Found;
        public float[] Offsets;
        public float[] Radii;
        public int[] Levels;
        /// <summary>
        /// Vertical mode only: index of the lower node whose horizontal position this
        /// node adopts so the step becomes a straight vertical belt run, or -1 to keep
        /// its own position. Chains are already flattened to the lowest node.
        /// </summary>
        public int[] VerticalAnchors;
        public int ChangedNodes;
        public int AscentSteps;
        public int DescentSteps;
        public float Cost;
        public float EstimatedBeltLength;
        public string FailureReason;
    }

    /// <summary>
    /// Minimum-movement dynamic programming profile over the original horizontal path.
    /// Level 0 always means the node's original radius, so existing slopes are preserved.
    /// This type intentionally has no Unity dependency and is unit tested directly.
    /// </summary>
    public static class HeightPlanner
    {
        private const float Epsilon = 0.0002f;

        public static HeightPlan Plan(IList<PathNode> nodes, PlanOptions options)
        {
            if (nodes == null || nodes.Count < 2) return Failure("路径太短");
            if (options == null) options = new PlanOptions();
            int n = nodes.Count;
            if (n > options.MaxNodes) return Failure("路径节点过多");

            var minLevel = new int[n];
            var maxLevel = new int[n];
            for (int i = 0; i < n; i++)
            {
                var node = nodes[i];
                int ground = (int)Math.Ceiling((node.GroundMinimumRadius - node.Radius - Epsilon) / options.HeightStep);
                int sky = (int)Math.Floor((Math.Min(node.Radius + options.MaxRaiseSteps * options.HeightStep, options.AbsoluteMaxRadius) - node.Radius + Epsilon) / options.HeightStep);
                int floor = -options.MaxLowerSteps;
                int lo = Math.Max(floor, ground);
                int hi = Math.Min(options.MaxRaiseSteps, sky);

                bool fixedHeight = node.FixedHeight ||
                    (options.AdditionalFixedNodes != null && i < options.AdditionalFixedNodes.Length && options.AdditionalFixedNodes[i]);
                if (fixedHeight) lo = hi = 0;

                if (!fixedHeight)
                {
                    // Learned constraints are directional: hitting an overhead obstacle
                    // while raised must not force that same node to keep rising.
                    int learnedRaise = 0;
                    int learnedLower = 0;
                    if (options.RequiredRaiseSteps != null && i < options.RequiredRaiseSteps.Length)
                        learnedRaise = Math.Max(0, options.RequiredRaiseSteps[i]);
                    if (options.RequiredLowerSteps != null && i < options.RequiredLowerSteps.Length)
                        learnedLower = Math.Max(0, options.RequiredLowerSteps[i]);

                    int initialClearance = options.UsePerNodeClearance ? 1 : options.TargetSteps;
                    if (options.Direction > 0)
                    {
                        if (learnedRaise > 0)
                            lo = Math.Max(lo, learnedRaise);
                        else if (node.Collision)
                            lo = Math.Max(lo, initialClearance);
                    }
                    else if (options.Direction < 0)
                    {
                        if (learnedLower > 0)
                            hi = Math.Min(hi, -learnedLower);
                        else if (node.Collision)
                            hi = Math.Min(hi, -initialClearance);
                    }
                }

                if (lo > hi) return Failure($"节点 {i} 没有足够的升降空间（允许 {lo}..{hi}，地面差 {node.GroundMinimumRadius - node.Radius:0.####}）");
                minLevel[i] = lo;
                maxLevel[i] = hi;
            }

            var states = new int[n][];
            for (int i = 0; i < n; i++)
            {
                states[i] = new int[maxLevel[i] - minLevel[i] + 1];
                for (int level = minLevel[i], k = 0; level <= maxLevel[i]; level++) states[i][k++] = level;
            }

            var dp = new double[n][];
            var parent = new int[n][];
            for (int i = 0; i < n; i++)
            {
                dp[i] = new double[states[i].Length];
                parent[i] = new int[states[i].Length];
                for (int j = 0; j < dp[i].Length; j++)
                {
                    dp[i][j] = double.PositiveInfinity;
                    parent[i][j] = -1;
                }
            }

            var collisionDistance = NearestCollisionDistances(nodes);
            for (int j = 0; j < states[0].Length; j++)
                dp[0][j] = NodeCost(states[0][j], collisionDistance[0]);

            for (int i = 1; i < n; i++)
            {
                float distance = Math.Max(0.12f, nodes[i - 1].HorizontalDistanceToNext);
                bool flatEdge = nodes[i].Junction || nodes[i - 1].Junction;
                float allowedChange = flatEdge ? 0f : options.MaxSlope * distance / options.HeightStep;
                int maxDelta = flatEdge
                    ? 0
                    : options.VerticalJumps
                        ? int.MaxValue
                        : Math.Max(0, (int)Math.Floor(allowedChange + Epsilon));

                for (int j = 0; j < states[i].Length; j++)
                {
                    int level = states[i][j];
                    int bestPrevious = -1;
                    double best = double.PositiveInfinity;
                    for (int k = 0; k < states[i - 1].Length; k++)
                    {
                        int previous = states[i - 1][k];
                        int delta = Math.Abs(level - previous);
                        if (delta > maxDelta || double.IsInfinity(dp[i - 1][k])) continue;

                        double candidate = dp[i - 1][k] + delta * 0.025;
                        if (candidate < best - 1e-9 ||
                            (Math.Abs(candidate - best) < 1e-9 && bestPrevious >= 0 &&
                             TieBetter(previous, states[i - 1][bestPrevious], options.PreferLowerOnTie)))
                        {
                            best = candidate;
                            bestPrevious = k;
                        }
                    }
                    if (bestPrevious < 0) continue;
                    dp[i][j] = best + NodeCost(level, collisionDistance[i]);
                    parent[i][j] = bestPrevious;
                }
            }

            int finalState = -1;
            double finalCost = double.PositiveInfinity;
            for (int j = 0; j < states[n - 1].Length; j++)
            {
                if (dp[n - 1][j] < finalCost - 1e-9 ||
                    (Math.Abs(dp[n - 1][j] - finalCost) < 1e-9 && finalState >= 0 &&
                     TieBetter(states[n - 1][j], states[n - 1][finalState], options.PreferLowerOnTie)))
                {
                    finalCost = dp[n - 1][j];
                    finalState = j;
                }
            }
            if (finalState < 0)
                return Failure("坡道空间不足：接口/弯道与障碍之间没有足够距离");

            var levels = new int[n];
            int current = finalState;
            for (int i = n - 1; i >= 0; i--)
            {
                if (current < 0) return Failure("路径回溯失败");
                levels[i] = states[i][current];
                current = parent[i][current];
            }
            return CreateResult(nodes, levels, options, finalCost);
        }

        private static int[] NearestCollisionDistances(IList<PathNode> nodes)
        {
            int n = nodes.Count;
            var distance = new int[n];
            int nearest = n + 1;
            for (int i = 0; i < n; i++)
            {
                if (nodes[i].Collision) nearest = 0;
                else if (nearest <= n) nearest++;
                distance[i] = nearest;
            }
            nearest = n + 1;
            for (int i = n - 1; i >= 0; i--)
            {
                if (nodes[i].Collision) nearest = 0;
                else if (nearest <= n) nearest++;
                if (nearest < distance[i]) distance[i] = nearest;
            }
            return distance;
        }

        private static double NodeCost(int level, int collisionDistance)
        {
            int abs = Math.Abs(level);
            if (abs == 0) return 0;
            // Keep the elevated plateau short: movement far from any observed collision
            // is more expensive than movement on the adjacent approach nodes.
            double range = collisionDistance <= 1 ? 0.02 : collisionDistance <= 3 ? 0.16 : 0.55;
            return abs * abs * 0.22 + abs * (0.08 + range);
        }

        private static HeightPlan CreateResult(IList<PathNode> nodes, int[] levels, PlanOptions options, double cost)
        {
            int n = nodes.Count;
            var plan = new HeightPlan
            {
                Found = true,
                Levels = levels,
                Offsets = new float[n],
                Radii = new float[n],
                Cost = (float)cost
            };
            for (int i = 0; i < n; i++)
            {
                plan.Offsets[i] = levels[i] * options.HeightStep;
                plan.Radii[i] = nodes[i].Radius + plan.Offsets[i];
                if (levels[i] != 0) plan.ChangedNodes++;
                if (i > 0)
                {
                    int d = levels[i] - levels[i - 1];
                    if (d > 0) plan.AscentSteps += d;
                    else plan.DescentSteps -= d;
                    var a = nodes[i - 1];
                    var b = nodes[i];
                    float tangent = Math.Max(0.05f, a.HorizontalDistanceToNext);
                    float radial = (levels[i] - levels[i - 1]) * options.HeightStep;
                    plan.EstimatedBeltLength += (float)Math.Sqrt(tangent * tangent + radial * radial);
                }
            }
            if (options.VerticalJumps) plan.VerticalAnchors = ComputeVerticalAnchors(levels);
            return plan;
        }

        /// <summary>
        /// The higher node of every height step moves above the lower one, so the belt
        /// climbs straight up or down instead of leaning across one horizontal segment.
        /// A peak keeps its ascent anchor: it rises vertically and returns over the
        /// stretched segment that the moved node leaves behind.
        /// </summary>
        private static int[] ComputeVerticalAnchors(int[] levels)
        {
            int n = levels.Length;
            var anchors = new int[n];
            for (int i = 0; i < n; i++) anchors[i] = -1;
            for (int i = 1; i < n; i++)
            {
                if (levels[i] > levels[i - 1])
                    anchors[i] = i - 1;
                else if (levels[i] < levels[i - 1] && anchors[i - 1] < 0)
                    anchors[i - 1] = i;
            }
            // Every anchor points at a lower level, so following the chain terminates.
            for (int i = 0; i < n; i++)
            {
                int anchor = anchors[i];
                while (anchor >= 0 && anchors[anchor] >= 0) anchor = anchors[anchor];
                anchors[i] = anchor;
            }
            return anchors;
        }

        private static bool TieBetter(int candidate, int incumbent, bool preferLower)
        {
            return preferLower ? candidate < incumbent : candidate > incumbent;
        }

        private static HeightPlan Failure(string reason)
        {
            return new HeightPlan { Found = false, FailureReason = reason };
        }
    }
}
