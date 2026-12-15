using System;
using BeltOverpass.Core;
using UnityEngine;

namespace BeltOverpass
{
    internal static class GamePathAdapter
    {
        public static BuildTool_Path ActiveTool
        {
            get
            {
                try
                {
                    if (GameMain.mainPlayer == null || GameMain.mainPlayer.controller == null) return null;
                    var build = GameMain.mainPlayer.controller.actionBuild;
                    if (build == null || !build.active || build.pathTool == null || !build.pathTool.active) return null;
                    if (build.blueprintMode != EBlueprintMode.None) return null;
                    var tool = build.pathTool;
                    if (tool.buildPreviews == null || tool.buildPreviews.Count < 2) return null;
                    if (tool.handPrefabDesc == null || !tool.handPrefabDesc.isBelt) return null;
                    if (tool.planet == null || tool.factory == null || tool.planet.data == null) return null;
                    return tool;
                }
                catch { return null; }
            }
        }

        public static string Fingerprint(BuildTool_Path tool)
        {
            var previews = tool.buildPreviews;
            int count = previews.Count;
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + count;
                hash = hash * 31 + (tool.handItem == null ? 0 : tool.handItem.ID);
                hash = hash * 31 + tool.startObjectId;
                hash = hash * 31 + tool.castObjectId;
                hash = hash * 31 + tool.pathAlternative;
                hash = hash * 31 + tool.geodesic.GetHashCode();
                hash = hash * 31 + tool.forceVertical.GetHashCode();
                hash = hash * 31 + tool.altitude;
                for (int i = 0; i < count; i++)
                {
                    var p = previews[i].lpos;
                    // Ignore radial movement: that is our own profile. Horizontal changes
                    // and endpoint identities must invalidate a previous solution.
                    var dir = p.sqrMagnitude > 1e-8f ? p.normalized : Vector3.zero;
                    hash = hash * 31 + Quantize(dir.x);
                    hash = hash * 31 + Quantize(dir.y);
                    hash = hash * 31 + Quantize(dir.z);
                    hash = hash * 31 + previews[i].inputObjId;
                    hash = hash * 31 + previews[i].outputObjId;
                    hash = hash * 31 + previews[i].addonObjId;
                }
                return hash.ToString("X8");
            }
        }

        private static int Quantize(float value) => Mathf.RoundToInt(value * 10000f);

        public static PathNode[] CaptureNodes(BuildTool_Path tool)
        {
            var previews = tool.buildPreviews;
            int count = previews.Count;
            var nodes = new PathNode[count];
            float baseRadius = tool.planet.realRadius + 0.2f;
            for (int i = 0; i < count; i++)
            {
                var bp = previews[i];
                var pos = bp.lpos;
                float radius = pos.magnitude;
                float ground = baseRadius;
                try
                {
                    float modified = tool.planet.data.QueryModifiedHeight(pos);
                    if (modified > ground) ground = modified;
                }
                catch { }

                bool endpoint = i == 0 || i == count - 1;
                // NOTE: for every internal path node, DeterminePreviews assigns
                // bp.output = buildPreviews[i + 1]. That is an internal segment link,
                // NOT an external connection. Only object IDs identify a fixed port.
                bool existingConnection = bp.inputObjId != 0 || bp.outputObjId != 0 ||
                                          bp.addonObjId != 0 || bp.coverObjId != 0;
                bool junction = false;
                if (i > 0 && i < count - 1)
                {
                    var normal = pos.normalized;
                    var a = previews[i - 1].lpos - pos;
                    var b = previews[i + 1].lpos - pos;
                    a -= Vector3.Dot(a, normal) * normal;
                    b -= Vector3.Dot(b, normal) * normal;
                    if (a.sqrMagnitude > 0.002f && b.sqrMagnitude > 0.002f && Vector3.Angle(a, b) < 155f)
                        junction = true;
                }

                float distance = 1.25f;
                if (i + 1 < count)
                {
                    var b = previews[i + 1].lpos;
                    // Maths.SphericalSlopeRatio uses the end vector scaled to the start
                    // radius, then measures its tangent displacement. Match that exactly.
                    if (b.sqrMagnitude > 1e-8f)
                    {
                        var tangent = b * (radius / b.magnitude) - pos;
                        distance = tangent.magnitude;
                    }
                    if (distance < 0.15f) distance = Vector3.Distance(pos, b);
                }

                nodes[i] = new PathNode
                {
                    Radius = radius,
                    GroundMinimumRadius = ground,
                    Collision = IsCollision(bp.condition),
                    FixedHeight = endpoint || existingConnection,
                    Junction = junction || existingConnection || endpoint,
                    HorizontalDistanceToNext = distance
                };
            }
            return nodes;
        }

        public static bool IsCollision(EBuildCondition condition)
        {
            return condition == EBuildCondition.Collide || condition == EBuildCondition.Covered;
        }

        public static bool HasBuildingCollision(BuildTool_Path tool)
        {
            // Collisions at the first/last two previews are often intentionally exempted
            // by the game, but including them here is harmless: the native check decides.
            for (int i = 0; i < tool.buildPreviews.Count; i++)
                if (IsCollision(tool.buildPreviews[i].condition)) return true;
            return false;
        }

        public static bool HasAnyBuildingCollision(BuildTool_Path tool) => HasBuildingCollision(tool);

        public static void ApplyRadii(BuildTool_Path tool, float[] radii)
        {
            var previews = tool.buildPreviews;
            int n = Math.Min(previews.Count, radii.Length);
            for (int i = 0; i < n; i++)
            {
                var bp = previews[i];
                var dir = bp.lpos.sqrMagnitude > 1e-8f ? bp.lpos.normalized : Vector3.up;
                bp.lpos = dir * radii[i];
                bp.lpos2 = bp.lpos;
                if (bp.isConnNode) bp.lrot = Maths.SphericalRotation(bp.lpos, 0f);
                if (IsCollision(bp.condition) || bp.condition == EBuildCondition.Ok)
                    bp.condition = EBuildCondition.Ok;
            }
            ActivateColliders(tool);
        }

        private static void ActivateColliders(BuildTool_Path tool)
        {
            try
            {
                var logic = tool.planet?.physics?.nearColliderLogic;
                if (logic == null) return;
                var previews = tool.buildPreviews;
                for (int i = 0; i < previews.Count; i += 4)
                {
                    float radius = Mathf.Max(14f, previews[i].desc.selectSize.magnitude + 10f);
                    logic.ActiveCollidersInArea(previews[i].lpos, radius);
                }
            }
            catch (Exception ex)
            {
                Plugin.Diagnostic("ActivateColliders: " + ex.Message);
            }
        }

        public static string SearchFailure(BuildTool_Path tool, out int index, out EBuildCondition condition, out bool geometryFailure)
        {
            index = -1;
            condition = EBuildCondition.Ok;
            geometryFailure = false;
            for (int i = 0; i < tool.buildPreviews.Count; i++)
            {
                var c = tool.buildPreviews[i].condition;
                if (c == EBuildCondition.Ok || c == EBuildCondition.NeedExport) continue;
                index = i;
                condition = c;
                geometryFailure = c == EBuildCondition.Collide || c == EBuildCondition.Covered ||
                                  c == EBuildCondition.TooSteep || c == EBuildCondition.TooBendToLift ||
                                  c == EBuildCondition.JointCannotLift || c == EBuildCondition.TooBend ||
                                  c == EBuildCondition.TooBendInBeltJunction ||
                                  c == EBuildCondition.OutOfVerticalConstructionHeight ||
                                  c == EBuildCondition.MayBeBuried;
                return c.ToString();
            }
            return null;
        }

        public static float HeightLimitRadius(BuildTool_Path tool)
        {
            float heightAboveRadius = 64.5f;
            try { heightAboveRadius = tool.actionBuild.history.buildMaxHeight + 0.5f; } catch { }
            return tool.planet.realRadius + Mathf.Min(heightAboveRadius, 64.5f);
        }
    }
}
