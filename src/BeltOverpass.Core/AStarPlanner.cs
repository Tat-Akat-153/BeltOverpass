using System;
using System.Collections.Generic;

namespace BeltOverpass.Core
{
    public sealed class AStarOptions
    {
        public int UCount = 1;
        public int VCount = 1;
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
        public float VerticalCost = 0.9f;
        public float TurnPenalty = 0.35f;
        public float HeightPenalty = 0.05f;
        public int MaxExpansions = 80000;
        /// <summary>Minimum allowed height level at a cell; int.MinValue means no terrain limit.</summary>
        public Func<int, int, int> MinLevelAt;
        /// <summary>True when the cell is occupied by a building or another belt.</summary>
        public Func<int, int, int, bool> IsBlocked;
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
    /// Local corridor A* over (u along the drag, v sideways, absolute height level).
    /// Flat steps are always allowed; height changes are only allowed while going
    /// straight (native TooBendToLift), and a turn is only allowed after a flat step.
    /// Vertical steps (tech) stay in the same horizontal cell, ramp steps move one cell
    /// sideways/forward while changing one level. No Unity dependency.
    /// </summary>
    public static class AStarPlanner
    {
        public const int DirNone = 4;
        private static readonly int[] DU = { 1, -1, 0, 0 };
        private static readonly int[] DV = { 0, 0, 1, -1 };

        // Reused scratch buffers; a generation stamp avoids clearing them every search.
        private static int[] _stamp;
        private static int[] _parent;
        private static float[] _g;
        private static byte[] _closed;
        private static int _capacity;
        private static int _searchId;

        private static readonly List<int> HeapKeys = new List<int>();
        private static readonly List<float> HeapScores = new List<float>();

        public static AStarResult Plan(AStarOptions o)
        {
            if (o == null || o.UCount < 2 || o.VCount < 1 || o.MaxLevel < o.MinLevel)
                return Fail("A* 网格无效");
            if (o.GoalU < 0 || o.GoalU >= o.UCount || o.StartU < 0 || o.StartU >= o.UCount ||
                o.StartV < 0 || o.StartV >= o.VCount || o.GoalV < 0 || o.GoalV >= o.VCount)
                return Fail("A* 起终点超出网格");
            if (o.StartLevel < o.MinLevel || o.StartLevel > o.MaxLevel ||
                o.GoalLevel < o.MinLevel || o.GoalLevel > o.MaxLevel)
                return Fail("A* 起终点高度超出范围");

            int uCount = o.UCount;
            int vCount = o.VCount;
            int lCount = o.MaxLevel - o.MinLevel + 1;
            int statesPerCell = lCount * 10;
            int totalStates = uCount * vCount * statesPerCell;
            EnsureCapacity(totalStates);
            _searchId++;
            if (_searchId <= 0)
            {
                _searchId = 1;
                Array.Clear(_stamp, 0, _stamp.Length);
            }

            HeapKeys.Clear();
            HeapScores.Clear();

            int startKey = Encode(o, o.StartU, o.StartV, o.StartLevel, DirNone, false);
            _stamp[startKey] = _searchId;
            _g[startKey] = 0f;
            _parent[startKey] = -1;
            _closed[startKey] = 0;
            Push(startKey, Heuristic(o, o.StartU, o.StartV, o.StartLevel));

            int expanded = 0;
            int goalKey = -1;
            while (HeapKeys.Count > 0)
            {
                int key = PopMin(out float score);
                if (_closed[key] == 1) continue;
                if (_stamp[key] != _searchId) continue;
                _closed[key] = 1;
                expanded++;
                if (expanded > Math.Max(1000, o.MaxExpansions))
                    return Fail("A* 搜索超出上限");

                Decode(o, key, out int u, out int v, out int level, out int dir, out bool sloped);
                if (u == o.GoalU && v == o.GoalV && level == o.GoalLevel && !sloped && dir != DirNone)
                {
                    goalKey = key;
                    break;
                }

                float baseG = _g[key];

                // Flat moves.
                for (int nd = 0; nd < 4; nd++)
                {
                    if (sloped && nd != dir) continue;
                    if (dir != DirNone && nd == Opposite(dir)) continue;
                    int nu = u + DU[nd];
                    int nv = v + DV[nd];
                    if (nu < 0 || nu >= uCount || nv < 0 || nv >= vCount) continue;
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
                        if (nu >= 0 && nu < uCount && nv >= 0 && nv < vCount &&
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
            int cur = goalKey;
            int guard = 0;
            while (cur >= 0 && guard++ < 200000)
            {
                Decode(o, cur, out int u, out int v, out int level, out int dir, out bool sloped);
                steps.Add(new AStarStep { U = u, V = v, Level = level, Dir = dir, Sloped = sloped });
                cur = _parent[cur];
            }
            steps.Reverse();
            return new AStarResult { Found = true, Steps = steps, Expanded = expanded, Cost = _g[goalKey] };
        }

        private static void Relax(AStarOptions o, int parentKey, int nd, bool sloped,
            int nu, int nv, int nl, float candidateG)
        {
            int nkey = Encode(o, nu, nv, nl, nd, sloped);
            if (_stamp[nkey] == _searchId && (_closed[nkey] == 1 || candidateG >= _g[nkey] - 1e-6f)) return;
            if (o.MinLevelAt != null)
            {
                int minL = o.MinLevelAt(nu, nv);
                if (nl < minL) return;
            }
            if (o.IsBlocked != null && o.IsBlocked(nu, nv, nl)) return;
            _stamp[nkey] = _searchId;
            _closed[nkey] = 0;
            _g[nkey] = candidateG;
            _parent[nkey] = parentKey;
            Push(nkey, candidateG + Heuristic(o, nu, nv, nl));
        }

        private static int Encode(AStarOptions o, int u, int v, int level, int dir, bool sloped)
        {
            int lCount = o.MaxLevel - o.MinLevel + 1;
            int li = level - o.MinLevel;
            int cell = (u * o.VCount + v) * lCount + li;
            return (cell * 5 + dir) * 2 + (sloped ? 1 : 0);
        }

        private static void Decode(AStarOptions o, int key, out int u, out int v, out int level, out int dir, out bool sloped)
        {
            sloped = (key & 1) != 0;
            int x = key >> 1;
            dir = x % 5;
            x /= 5;
            int lCount = o.MaxLevel - o.MinLevel + 1;
            int li = x % lCount;
            x /= lCount;
            v = x % o.VCount;
            u = x / o.VCount;
            level = li + o.MinLevel;
        }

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

        private static float Heuristic(AStarOptions o, int u, int v, int level)
        {
            float du = (o.GoalU - u) * o.StepU;
            float dv = (o.GoalV - v) * o.StepV;
            float dl = (o.GoalLevel - level) * o.StepH;
            return (float)Math.Sqrt(du * du + dv * dv + dl * dl) * 0.95f;
        }

        private static void EnsureCapacity(int total)
        {
            if (_capacity >= total && _stamp != null) return;
            _capacity = Math.Max(total, Math.Max(1024, _capacity * 2));
            _stamp = new int[_capacity];
            _parent = new int[_capacity];
            _g = new float[_capacity];
            _closed = new byte[_capacity];
            _searchId = 0;
        }

        private static void Push(int key, float score)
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

        private static int PopMin(out float score)
        {
            int root = HeapKeys[0];
            score = HeapScores[0];
            int last = HeapKeys.Count - 1;
            if (last == 0)
            {
                HeapKeys.Clear();
                HeapScores.Clear();
                return root;
            }
            int key = HeapKeys[last];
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
