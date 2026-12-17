using System;
using System.Collections.Generic;

namespace BeltOverpass.Core
{
    public sealed class LateralPlan
    {
        public bool Found;
        public string FailureReason;
        /// <summary>Original radius per node; a sideways bypass never changes heights.</summary>
        public float[] Radii;
        /// <summary>Signed sideways displacement per node, in metres.</summary>
        public float[] Offsets;
        /// <summary>Full sideways distance of the displaced run, in metres.</summary>
        public float Distance;
    }

    public sealed class LateralOptions
    {
        public float CellSize = 1.25f;
        public int Cells = 1;
        /// <summary>+1 or -1; the caller tries both sides.</summary>
        public int Side = 1;
        /// <summary>Nodes over which the offset ramps in and out.</summary>
        public int Taper = 2;
        /// <summary>Upper bound of sideways cells per obstacle.</summary>
        public int MaxCells = 6;
        /// <summary>Upper bound of the ramp length of a sideways offset.</summary>
        public int MaxTaper = 8;
    }

    /// <summary>
    /// Sideways bypass: the nodes around an obstacle slide to one side, ramp in and out
    /// over a few nodes so the path stays gentle enough for the native bend checks.
    /// Heights are untouched. No Unity dependency.
    /// </summary>
    public static class LateralPlanner
    {
        public static LateralPlan Plan(IList<PathNode> nodes, IList<int[]> obstacles, LateralOptions options)
        {
            if (nodes == null || nodes.Count < 5) return Failure("路径太短，无法左右避障");
            if (options == null) options = new LateralOptions();
            int n = nodes.Count;
            var radii = new float[n];
            for (int i = 0; i < n; i++) radii[i] = nodes[i].Radius;
            var offsets = new float[n];
            float distance = Math.Max(0f, options.Cells * options.CellSize);

            foreach (int[] obstacle in obstacles)
            {
                int first = obstacle[0];
                int last = obstacle[1];
                int taper = Math.Max(1, options.Taper);
                while (taper > 1 && (first - taper < 1 || last + taper > n - 2)) taper--;
                if (first - taper < 1 || last + taper > n - 2)
                    return Failure($"障碍 {first}..{last} 两侧没有足够的引道");
                for (int i = first - taper; i <= last + taper; i++)
                {
                    if (nodes[i].FixedHeight) return Failure($"障碍 {first}..{last} 的避障范围内有固定接口");
                    float weight;
                    if (i < first) weight = (i - (first - taper) + 1) / (float)taper;
                    else if (i > last) weight = (last + taper - i + 1) / (float)taper;
                    else weight = 1f;
                    float offset = options.Side * distance * weight;
                    if (Math.Abs(offset) > Math.Abs(offsets[i])) offsets[i] = offset;
                }
            }
            return new LateralPlan { Found = true, Radii = radii, Offsets = offsets, Distance = distance };
        }

        private static LateralPlan Failure(string reason) =>
            new LateralPlan { Found = false, FailureReason = reason };
    }
}
