using System;
using BeltOverpass.Core;
using UnityEngine;

namespace BeltOverpass
{
    /// <summary>
    /// Bridges the Unity game world to the corridor A*: builds the local spherical frame,
    /// answers terrain and collider queries for grid cells, and converts the found state
    /// sequence into native preview positions.
    /// </summary>
    internal static class AStarRoute
    {
        private const float GridSpacing = 1.25f;
        private const float HeightStep = 2f / 3f;
        private const int VHalf = 10;
        private const int MaxUCells = 96;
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
            if (angle < 0.01f)
            {
                failure = "路径太短";
                return null;
            }
            float arc = planetRadius * angle;
            int uEnd = Mathf.Max(2, Mathf.RoundToInt(arc / GridSpacing));
            if (uEnd > MaxUCells)
            {
                failure = "路径太长";
                return null;
            }
            Vector3 forward = dirEnd - Vector3.Dot(dirEnd, up) * up;
            if (forward.sqrMagnitude < 1e-8f)
            {
                failure = "端点方向无效";
                return null;
            }
            forward.Normalize();
            Vector3 right = Vector3.Cross(up, forward).normalized;
            float stepAngle = angle / uEnd;
            float stepU = arc / uEnd;
            float stepV = GridSpacing;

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

            int vCount = VHalf * 2 + 1;
            int vCenter = VHalf;

            // Make sure physics chunks across the whole corridor are loaded before querying.
            try
            {
                var logic = tool.planet.physics?.nearColliderLogic;
                if (logic != null)
                {
                    int count = Mathf.Min(tool.pathPointCount, tool.pathPoints.Length);
                    for (int i = 0; i < count; i += 6) logic.ActiveCollidersInArea(tool.pathPoints[i], 30f);
                    logic.ActiveCollidersInArea(start, 30f);
                    logic.ActiveCollidersInArea(end, 30f);
                }
            }
            catch { }

            Vector3 DirAt(int u, int vIndex)
            {
                float a = u * stepAngle;
                Vector3 baseDir = up * Mathf.Cos(a) + forward * Mathf.Sin(a);
                int iv = vIndex - vCenter;
                if (iv == 0) return baseDir;
                return (baseDir + right * (iv * stepV / planetRadius)).normalized;
            }

            var cellMinLevel = new int[uEnd + 1, vCount];
            var cellMinKnown = new bool[uEnd + 1, vCount];
            int MinLevelAt(int u, int vIndex)
            {
                if (cellMinKnown[u, vIndex]) return cellMinLevel[u, vIndex];
                Vector3 dir = DirAt(u, vIndex);
                float ground = tool.planet.realRadius + 0.2f;
                try
                {
                    float modified = tool.planet.data.QueryModifiedHeight(dir * startRadius);
                    if (modified > ground) ground = modified;
                }
                catch { }
                int ml = Mathf.CeilToInt((ground - startRadius) / HeightStep - 0.0002f);
                if (ml < minLevel) ml = minLevel;
                cellMinLevel[u, vIndex] = ml;
                cellMinKnown[u, vIndex] = true;
                return ml;
            }

            bool IsBlocked(int u, int vIndex, int level)
            {
                if (u == 0 && vIndex == vCenter) return false;
                if (u == uEnd && vIndex == vCenter) return false;
                Vector3 dir = DirAt(u, vIndex);
                float radius = startRadius + level * HeightStep;
                Vector3 probe = dir * (radius + 0.22f);
                int hits;
                try { hits = Physics.OverlapSphereNonAlloc(probe, 0.28f, OverlapBuffer, 393216, QueryTriggerInteraction.Collide); }
                catch { hits = 0; }
                return hits > 0;
            }

            bool verticalTech = GamePathAdapter.VerticalConstructionUnlocked(tool);
            var options = new AStarOptions
            {
                UCount = uEnd + 1,
                VCount = vCount,
                MinLevel = minLevel,
                MaxLevel = maxLevel,
                StartU = 0,
                StartV = vCenter,
                StartLevel = 0,
                GoalU = uEnd,
                GoalV = vCenter,
                GoalLevel = endLevel,
                StepU = stepU,
                StepV = stepV,
                StepH = HeightStep,
                AllowVertical = verticalTech,
                AllowRamp = true,
                MinLevelAt = MinLevelAt,
                IsBlocked = IsBlocked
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
                    Vector3 travel = TravelDir(steps[runStart].U, steps[runStart].V, dirCode, stepAngle, up, forward, right,
                        vCenter, stepV, planetRadius);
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

        private static Vector3 TravelDir(int u, int vIndex, int dirCode, float stepAngle,
            Vector3 up, Vector3 forward, Vector3 right, int vCenter, float stepV, float planetRadius)
        {
            float a = u * stepAngle;
            Vector3 cell = up * Mathf.Cos(a) + forward * Mathf.Sin(a);
            int iv = vIndex - vCenter;
            if (iv != 0) cell = (cell + right * (iv * stepV / planetRadius)).normalized;
            if (dirCode == 0 || dirCode == 1)
            {
                Vector3 tu = -up * Mathf.Sin(a) + forward * Mathf.Cos(a);
                tu -= Vector3.Dot(tu, cell) * cell;
                if (tu.sqrMagnitude < 1e-12f) return Vector3.zero;
                tu.Normalize();
                return dirCode == 0 ? tu : -tu;
            }
            if (dirCode == 2 || dirCode == 3)
            {
                Vector3 tv = right - Vector3.Dot(right, cell) * cell;
                if (tv.sqrMagnitude < 1e-12f) return Vector3.zero;
                tv.Normalize();
                return dirCode == 2 ? tv : -tv;
            }
            return Vector3.zero;
        }
    }
}
