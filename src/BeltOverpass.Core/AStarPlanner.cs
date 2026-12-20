using System;
using System.Collections.Generic;

namespace BeltOverpass.Core
{
    public sealed class AStarOptions
    {
        public int UMin;
        public int UMax;
        public int VMin;
        public int VMax;
        public int MinLevel = -8;
        public int MaxLevel = 24;
        public int StartU;
        public int StartV;
        public int StartLevel;
        public int GoalU;
        public int GoalV;
        public int GoalLevel;
        public float StepU = 1.25f;
        public float StepV = 1.25f;
        public float StepH = 2f / 3f;
        public bool AllowVertical = true;
        public bool AllowRamp = true;
        /// <summary>Cost of one vertical height step relative to one metre of belt.</summary>
        public float VerticalCost = 1f;
        public float TurnPenalty = 0.35f;
        public float HeightPenalty = 0.05f;
        public int MaxExpansions = 180000;
        /// <summary>Minimum allowed height level at a cell; int.MinValue means no terrain limit.</summary>
        public Func<int, int, int> MinLevelAt;
        /// <summary>True when the cell is occupied by a building or another belt.</summary>
        public Func<int, int, int, bool> IsBlocked;
        /// <summary>Optional spherical/terrain-aware lower bound; Euclidean grid distance is used when null.</summary>
        public Func<int, int, int, float> Heuristic;
    }

    public struct AStarStep
    {
        public int U;
        public int V;
        public int Level;
        public int Dir;
        public bool Sloped;
    }

    public sealed class AStarResult
    {
        public bool Found;
        public string FailureReason;
        public List<AStarStep> Steps;
        public int Expanded;
        public float Cost;
    }

    /// <summary>
    /// Global spherical A* from the drag start to the drag end over unbounded
    /// (u along the start-to-end great circle, v sideways, absolute height level) cells.
    /// Flat steps are always allowed; height changes are only allowed while going
    /// straight (native TooBendToLift), and a turn is only allowed after a flat step.
    /// Vertical steps (tech) stay in the same horizontal cell, ramp steps move one cell
    /// while changing one level. Sparse storage lets the search range reach the whole
    /// hemisphere without allocating the full grid. No Unity dependency.
    /// </summary>
    public static class AStarPlanner
    {
        public const int DirNone = 4;
        private static readonly int[] DU = { 1, -1, 0, 0 };
        private static readonly int[] DV = { 0, 0, 1, -1 };

        private struct Record
        {
            public float G;
            public long Parent;
            public bool Closed;
        }

        private static readonly Dictionary<long, Record> Nodes = new Dictionary<long, Record>(4096);
        private static readonly List<long> HeapKeys = new List<long>();
        private static readonly List<float> HeapScores = new List<float>();

        public static AStarResult Plan(AStarOptions o)
        {
            if (o == null || o.UMax <= o.UMin || o.VMax <= o.VMin || o.MaxLevel < o.MinLevel)
                return Fail("A* 网格无效");
            if (o.GoalU < o.UMin || o.GoalU > o.UMax || o.StartU < o.UMin || o.StartU > o.UMax ||
                o.StartV < o.VMin || o.StartV > o.VMax || o.GoalV < o.VMin || o.GoalV > o.VMax)
                return Fail("A* 起终点超出网格");
            if (o.StartLevel < o.MinLevel || o.StartLevel > o.MaxLevel ||
                o.GoalLevel < o.MinLevel || o.GoalLevel > o.MaxLevel)
                return Fail("A* 起终点高度超出范围");

            Nodes.Clear();
            HeapKeys.Clear();
            HeapScores.Clear();

            long startKey = Encode(o.StartU, o.StartV, o.StartLevel, DirNone, false);
            Nodes[startKey] = new Record { G = 0f, Parent = -1L, Closed = false };
            Push(startKey, LowerBound(o, o.StartU, o.StartV, o.StartLevel));

            int expanded = 0;
            long goalKey = -1L;
            while (HeapKeys.Count > 0)
            {
                long key = PopMin(out float score);
                if (!Nodes.TryGetValue(key, out Record rec) || rec.Closed) continue;
                float currentF = rec.G + LowerBound(o, DecodeU(key), DecodeV(key), DecodeLevel(key));
                if (score > currentF + 1e-4f) continue;
                rec.Closed = true;
                Nodes[key] = rec;
                expanded++;
                if (expanded > Math.Max(1000, o.MaxExpansions))
                    return Fail("A* 搜索超出上限");

                Decode(key, out int u, out int v, out int level, out int dir, out bool sloped);
                if (u == o.GoalU && v == o.GoalV && level == o.GoalLevel && !sloped && dir != DirNone)
                {
                    goalKey = key;
                    break;
                }
                float baseG = rec.G;

                // Flat moves.
                for (int nd = 0; nd < 4; nd++)
                {
                    if (sloped && nd != dir) continue;
                    if (dir != DirNone && nd == Opposite(dir)) continue;
                    int nu = u + DU[nd];
                    int nv = v + DV[nd];
                    if (nu < o.UMin || nu > o.UMax || nv < o.VMin || nv > o.VMax) continue;
                    float step = nd < 2 ? o.StepU : o.StepV;
                    float cost = step + (dir != DirNone && nd != dir ? o.TurnPenalty : 0f);
                    Relax(o, key, nd, false, nu, nv, level, baseG + cost);
                }

                // Height-changing moves must continue straight and may not touch the endpoints.
                bool atStart = u == o.StartU && v == o.StartV && level == o.StartLevel;
                bool atGoalCell = u == o.GoalU && v == o.GoalV;
                if (dir != DirNone && !atStart && !atGoalCell)
                {
                    if (o.AllowVertical)
                    {
                        for (int dl = -1; dl <= 1; dl += 2)
                        {
                            int nl = level + dl;
                            if (nl < o.MinLevel || nl > o.MaxLevel) continue;
                            float cost = o.StepH * o.VerticalCost + o.HeightPenalty;
                            Relax(o, key, dir, true, u, v, nl, baseG + cost);
                        }
                    }
                    if (o.AllowRamp)
                    {
                        int nu = u + DU[dir];
                        int nv = v + DV[dir];
                        if (nu >= o.UMin && nu <= o.UMax && nv >= o.VMin && nv <= o.VMax &&
                            !(nu == o.GoalU && nv == o.GoalV))
                        {
                            float horiz = dir < 2 ? o.StepU : o.StepV;
                            float rampCost = (float)Math.Sqrt(horiz * horiz + o.StepH * o.StepH) + o.HeightPenalty;
                            for (int dl = -1; dl <= 1; dl += 2)
                            {
                                int nl = level + dl;
                                if (nl < o.MinLevel || nl > o.MaxLevel) continue;
                                Relax(o, key, dir, true, nu, nv, nl, baseG + rampCost);
                            }
                        }
                    }
                }
            }

            if (goalKey < 0)
                return new AStarResult { Found = false, FailureReason = "A* 没有找到可行路径", Expanded = expanded };

            var steps = new List<AStarStep>();
            long cur = goalKey;
            int guard = 0;
            while (cur >= 0 && guard++ < 400000)
            {
                Decode(cur, out int u, out int v, out int level, out int dir, out bool sloped);
                steps.Add(new AStarStep { U = u, V = v, Level = level, Dir = dir, Sloped = sloped });
                cur = Nodes[cur].Parent;
            }
            steps.Reverse();
            return new AStarResult { Found = true, Steps = steps, Expanded = expanded, Cost = Nodes[goalKey].G };
        }

        private static void Relax(AStarOptions o, long parentKey, int nd, bool sloped,
            int nu, int nv, int nl, float candidateG)
        {
            if (nl < o.MinLevel || nl > o.MaxLevel) return;
            if (nu < o.UMin || nu > o.UMax || nv < o.VMin || nv > o.VMax) return;
            long nkey = Encode(nu, nv, nl, nd, sloped);
            if (Nodes.TryGetValue(nkey, out Record rec))
            {
                if (rec.Closed || candidateG >= rec.G - 1e-6f) return;
            }
            if (o.MinLevelAt != null)
            {
                int minL = o.MinLevelAt(nu, nv);
                if (nl < minL) return;
            }
            if (o.IsBlocked != null && o.IsBlocked(nu, nv, nl)) return;
            Nodes[nkey] = new Record { G = candidateG, Parent = parentKey, Closed = false };
            Push(nkey, candidateG + LowerBound(o, nu, nv, nl));
        }

        private static float LowerBound(AStarOptions o, int u, int v, int level)
        {
            if (o.Heuristic != null) return o.Heuristic(u, v, level);
            float du = (o.GoalU - u) * o.StepU;
            float dv = (o.GoalV - v) * o.StepV;
            float dl = (o.GoalLevel - level) * o.StepH;
            return (float)Math.Sqrt(du * du + dv * dv + dl * dl) * 0.95f;
        }

        // u: 16 bits, v: 16 bits, level: 8 bits, dir/sloped: 5 bits.
        private static long Encode(int u, int v, int level, int dir, bool sloped)
        {
            return ((long)(u + 32768) << 32)
                 | ((long)(v + 32768) << 16)
                 | ((long)(level + 128) << 5)
                 | (long)((dir << 1) | (sloped ? 1 : 0));
        }

        private static void Decode(long key, out int u, out int v, out int level, out int dir, out bool sloped)
        {
            int tail = (int)(key & 31L);
            dir = tail >> 1;
            sloped = (tail & 1) != 0;
            level = (int)((key >> 5) & 255L) - 128;
            v = (int)((key >> 16) & 65535L) - 32768;
            u = (int)((key >> 32) & 65535L) - 32768;
        }

        private static int DecodeU(long key) => (int)((key >> 32) & 65535L) - 32768;
        private static int DecodeV(long key) => (int)((key >> 16) & 65535L) - 32768;
        private static int DecodeLevel(long key) => (int)((key >> 5) & 255L) - 128;

        private static int Opposite(int dir)
        {
            switch (dir)
            {
                case 0: return 1;
                case 1: return 0;
                case 2: return 3;
                case 3: return 2;
                default: return -1;
            }
        }

        private static void Push(long key, float score)
        {
            int i = HeapKeys.Count;
            HeapKeys.Add(key);
            HeapScores.Add(score);
            while (i > 0)
            {
                int p = (i - 1) >> 1;
                if (HeapScores[p] <= score) break;
                HeapKeys[i] = HeapKeys[p];
                HeapScores[i] = HeapScores[p];
                i = p;
            }
            HeapKeys[i] = key;
            HeapScores[i] = score;
        }

        private static long PopMin(out float score)
        {
            long root = HeapKeys[0];
            score = HeapScores[0];
            int last = HeapKeys.Count - 1;
            if (last == 0)
            {
                HeapKeys.Clear();
                HeapScores.Clear();
                return root;
            }
            long key = HeapKeys[last];
            float s = HeapScores[last];
            HeapKeys.RemoveAt(last);
            HeapScores.RemoveAt(last);
            int i = 0;
            int count = HeapKeys.Count;
            while (true)
            {
                int l = i * 2 + 1;
                if (l >= count) break;
                int r = l + 1;
                int m = r < count && HeapScores[r] < HeapScores[l] ? r : l;
                if (HeapScores[m] >= s) break;
                HeapKeys[i] = HeapKeys[m];
                HeapScores[i] = HeapScores[m];
                i = m;
            }
            HeapKeys[i] = key;
            HeapScores[i] = s;
            return root;
        }

        private static AStarResult Fail(string reason) =>
            new AStarResult { Found = false, FailureReason = reason };
    }
}
