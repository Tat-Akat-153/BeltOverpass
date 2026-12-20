using System;
using System.Collections.Generic;
using BeltOverpass.Core;
using UnityEngine;

namespace BeltOverpass
{
    /// <summary>
    /// Bridges the Unity game world to the global spherical A*: builds a start-to-end
    /// spherical coordinate frame, answers terrain and collider queries for grid cells,
    /// lazily activates nearby collider chunks, and converts the found state sequence
    /// into native preview positions.
    /// </summary>
    internal static class AStarRoute
    {
        private const float GridSpacing = 1.25f;
        private const float HeightStep = 2f / 3f;
        private const int ActivationBucketCells = 8;
        private static readonly Collider[] OverlapBuffer = new Collider[64];

        public static Vector3[] FindRoute(BuildTool_Path tool, out string failure)
        {
            failure = null;
            if (tool == null || tool.planet == null || tool.planet.data == null)
            {
                failure = "缺少星球数据";
                return null;
            }
            if (tool.pathPoints == null || tool.pathPointCount < 2)
            {
                failure = "缺少原生路径点";
                return null;
            }
            Vector3 start = tool.pathPoints[0];
            Vector3 end = tool.pathPoints[tool.pathPointCount - 1];
            if (start.sqrMagnitude < 1e-6f || end.sqrMagnitude < 1e-6f)
            {
                failure = "路径点无效";
                return null;
            }

            float planetRadius = tool.planet.realRadius + 0.2f;
            Vector3 up = start.normalized;
            Vector3 dirEnd = end.normalized;
            float angle = Mathf.Acos(Mathf.Clamp(Vector3.Dot(up, dirEnd), -1f, 1f));
            if (angle < 0.002f)
            {
                failure = "路径太短";
                return null;
            }
            if (angle > Mathf.PI - 0.08f)
            {
                failure = "起终点几乎位于星球两端";
                return null;
            }
            float arc = planetRadius * angle;
            int uEnd = Mathf.Max(1, Mathf.RoundToInt(arc / GridSpacing));
            float stepAngle = angle / uEnd;
            float stepU = arc / uEnd;
            float stepV = GridSpacing;
            float stepPhi = stepV / planetRadius;

            Vector3 forward = dirEnd - Vector3.Dot(dirEnd, up) * up;
            if (forward.sqrMagnitude < 1e-8f)
            {
                failure = "端点方向无效";
                return null;
            }
            forward.Normalize();
            Vector3 right = Vector3.Cross(up, forward).normalized;

            float startRadius = start.magnitude;
            int endLevel = Mathf.RoundToInt((end.magnitude - startRadius) / HeightStep);
            if (Mathf.Abs(end.magnitude - (startRadius + endLevel * HeightStep)) > 0.11f)
            {
                failure = "端点高度未对齐";
                return null;
            }
            int maxRaise = Mathf.RoundToInt(Plugin.MaxRaiseHeight.Value * 2f);
            int maxLower = Mathf.RoundToInt(Plugin.MaxLowerHeight.Value * 2f);
            int maxLevel = Mathf.FloorToInt((GamePathAdapter.HeightLimitRadius(tool) - startRadius) / HeightStep);
            if (maxLevel > maxRaise) maxLevel = maxRaise;
            int minLevel = Mathf.Max(-maxLower, -12);
            if (endLevel < minLevel || endLevel > maxLevel)
            {
                failure = "端点高度超出范围";
                return null;
            }

            // Global spherical bounds: from half a hemisphere behind the start to half a
            // hemisphere beyond the end, and up to (nearly) 90 degrees sideways. Sparse A*
            // only expands near the shortest route, so the full range stays cheap.
            float thetaMin = -Mathf.PI * 0.5f;
            float thetaMax = Mathf.Min(Mathf.PI - 0.08f, angle + Mathf.PI * 0.5f);
            // About 57 degrees sideways each way; keeps the along-path cell spacing above
            // 0.6 m even at the edge of the chart (no TooClose pile-up).
            float phiMax = 1f;
            int uMin = Mathf.FloorToInt(thetaMin / stepAngle);
            int uMax = Mathf.CeilToInt(thetaMax / stepAngle);
            int vMin = Mathf.FloorToInt(-phiMax / stepPhi);
            int vMax = Mathf.CeilToInt(phiMax / stepPhi);

            var logic = tool.planet.physics?.nearColliderLogic;
            try
            {
                if (logic != null)
                {
                    int count = Mathf.Min(tool.pathPointCount, tool.pathPoints.Length);
                    for (int i = 0; i < count; i += 6) logic.ActiveCollidersInArea(tool.pathPoints[i], 40f);
                    logic.ActiveCollidersInArea(start, 40f);
                    logic.ActiveCollidersInArea(end, 40f);
                }
            }
            catch { }

            Vector3 DirAt(int u, int v)
            {
                float theta = u * stepAngle;
                float phi = v * stepPhi;
                Vector3 baseDir = up * Mathf.Cos(theta) + forward * Mathf.Sin(theta);
                return (baseDir * Mathf.Cos(phi) + right * Mathf.Sin(phi)).normalized;
            }

            var groundLevels = new Dictionary<long, int>();
            int MinLevelAt(int u, int v)
            {
                long key = CellKey(u, v);
                if (groundLevels.TryGetValue(key, out int cached)) return cached;
                Vector3 dir = DirAt(u, v);
                float ground = tool.planet.realRadius + 0.2f;
                try
                {
                    float modified = tool.planet.data.QueryModifiedHeight(dir * startRadius);
                    if (modified > ground) ground = modified;
                }
                catch { }
                int ml = Mathf.CeilToInt((ground - startRadius) / HeightStep - 0.0002f);
                if (ml < minLevel) ml = minLevel;
                groundLevels[key] = ml;
                return ml;
            }

            var blockedCells = new Dictionary<long, bool>();
            var activatedBuckets = new HashSet<long>();
            bool IsBlocked(int u, int v, int level)
            {
                if (u == 0 && v == 0) return false;
                if (u == uEnd && v == 0) return false;
                long cell = CellKey(u, v);
                long key = (cell << 8) | (long)(level + 128);
                if (blockedCells.TryGetValue(key, out bool cached)) return cached;
                Vector3 dir = DirAt(u, v);
                float radius = startRadius + level * HeightStep;
                Vector3 probe = dir * (radius + 0.22f);
                if (logic != null)
                {
                    long bucket = BucketKey(FloorDiv(u, ActivationBucketCells), FloorDiv(v, ActivationBucketCells));
                    if (activatedBuckets.Add(bucket))
                    {
                        try { logic.ActiveCollidersInArea(dir * (startRadius + 1f), 13f); }
                        catch { }
                    }
                }
                int hits;
                try { hits = Physics.OverlapSphereNonAlloc(probe, 0.28f, OverlapBuffer, 393216, QueryTriggerInteraction.Collide); }
                catch { hits = 0; }
                bool blocked = hits > 0;
                blockedCells[key] = blocked;
                return blocked;
            }

            float Heuristic(int u, int v, int level)
            {
                Vector3 dir = DirAt(u, v);
                float cos = Mathf.Clamp(Vector3.Dot(dir, dirEnd), -1f, 1f);
                float dist = planetRadius * Mathf.Acos(cos);
                float dh = (level - endLevel) * HeightStep;
                return Mathf.Sqrt(dist * dist + dh * dh) * 0.95f;
            }

            bool verticalTech = GamePathAdapter.VerticalConstructionUnlocked(tool);
            var options = new AStarOptions
            {
                UMin = uMin,
                UMax = uMax,
                VMin = vMin,
                VMax = vMax,
                MinLevel = minLevel,
                MaxLevel = maxLevel,
                StartU = 0,
                StartV = 0,
                StartLevel = 0,
                GoalU = uEnd,
                GoalV = 0,
                GoalLevel = endLevel,
                StepU = stepU,
                StepV = stepV,
                StepH = HeightStep,
                AllowVertical = verticalTech,
                AllowRamp = true,
                VerticalCost = 1f,
                MaxExpansions = 60000,
                MinLevelAt = MinLevelAt,
                IsBlocked = IsBlocked,
                Heuristic = Heuristic
            };

            AStarResult result;
            try { result = AStarPlanner.Plan(options); }
            catch (Exception ex)
            {
                failure = "A* 异常：" + ex.Message;
                return null;
            }
            if (!result.Found || result.Steps == null || result.Steps.Count < 2)
            {
                failure = result.FailureReason ?? "A* 无解";
                return null;
            }

            var steps = result.Steps;
            int n = steps.Count;
            var dirs = new Vector3[n];
            var radii = new float[n];
            for (int i = 0; i < n; i++)
            {
                dirs[i] = DirAt(steps[i].U, steps[i].V);
                radii[i] = startRadius + steps[i].Level * HeightStep;
            }
            // Vertical columns: each higher node leans a little further along the travel
            // direction (forward while ascending, backward while descending), matching the
            // native vertical belt geometry so every corner still reads as straight.
            int cursor = 0;
            while (cursor < n)
            {
                if (cursor + 1 < n && steps[cursor + 1].U == steps[cursor].U &&
                    steps[cursor + 1].V == steps[cursor].V && steps[cursor + 1].Level != steps[cursor].Level)
                {
                    int runStart = cursor;
                    int runEnd = cursor + 1;
                    while (runEnd + 1 < n && steps[runEnd + 1].U == steps[runEnd].U &&
                           steps[runEnd + 1].V == steps[runEnd].V && steps[runEnd + 1].Level != steps[runEnd].Level)
                        runEnd++;
                    int baseLevel = steps[runStart].Level;
                    for (int j = runStart; j <= runEnd; j++)
                        if (steps[j].Level < baseLevel) baseLevel = steps[j].Level;
                    bool ascending = steps[runEnd].Level > steps[runStart].Level;
                    int dirCode = AStarPlanner.DirNone;
                    for (int j = runStart + 1; j <= runEnd; j++)
                    {
                        if (steps[j].Dir == AStarPlanner.DirNone) continue;
                        dirCode = steps[j].Dir;
                        break;
                    }
                    if (dirCode == AStarPlanner.DirNone && runStart > 0) dirCode = steps[runStart].Dir;
                    Vector3 travel = TravelDir(steps[runStart].U, steps[runStart].V, dirCode, stepAngle, stepPhi,
                        up, forward, right);
                    if (travel.sqrMagnitude > 1e-12f)
                    {
                        float sign = ascending ? 1f : -1f;
                        for (int j = runStart; j <= runEnd; j++)
                        {
                            int h = Mathf.Abs(steps[j].Level - baseLevel);
                            if (h == 0) continue;
                            dirs[j] = (dirs[j] + travel * (sign * h * 1e-5f)).normalized;
                        }
                    }
                    cursor = runEnd;
                }
                else
                {
                    cursor++;
                }
            }

            var positions = new Vector3[n];
            for (int i = 0; i < n; i++) positions[i] = dirs[i] * radii[i];
            positions[0] = start;
            positions[n - 1] = end;
            return positions;
        }

        private static Vector3 TravelDir(int u, int v, int dirCode, float stepAngle, float stepPhi,
            Vector3 up, Vector3 forward, Vector3 right)
        {
            float theta = u * stepAngle;
            float phi = v * stepPhi;
            if (dirCode == 0 || dirCode == 1)
            {
                Vector3 tu = -up * Mathf.Sin(theta) + forward * Mathf.Cos(theta);
                if (tu.sqrMagnitude < 1e-12f) return Vector3.zero;
                tu.Normalize();
                return dirCode == 0 ? tu : -tu;
            }
            if (dirCode == 2 || dirCode == 3)
            {
                Vector3 baseDir = up * Mathf.Cos(theta) + forward * Mathf.Sin(theta);
                Vector3 tv = -baseDir * Mathf.Sin(phi) + right * Mathf.Cos(phi);
                if (tv.sqrMagnitude < 1e-12f) return Vector3.zero;
                tv.Normalize();
                return dirCode == 2 ? tv : -tv;
            }
            return Vector3.zero;
        }

        private static long CellKey(int u, int v) =>
            ((long)(u + 32768) << 16) | (long)(v + 32768);

        private static long BucketKey(int bu, int bv) =>
            ((long)(bu + 32768) << 16) | (long)(bv + 32768);

        private static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);
    }
}
