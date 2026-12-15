using System;
using System.Collections.Generic;
using BeltOverpass.Core;
using UnityEngine;

namespace BeltOverpass
{
    internal enum SearchMode
    {
        Idle,
        Searching,
        Applied,
        Exhausted
    }

    internal sealed class SearchState
    {
        public string Fingerprint;
        public SearchMode Mode;
        public PathNode[] Nodes;
        public bool[] BaselineCollision;
        public int PlanningDirection;
        public int CandidateIndex;
        public int Direction;
        public int TargetSteps = 1;
        public int ComparedTargetSteps = -1;
        public int ValidatedDirections;
        public float Slope;
        public bool[] FixedNodes;
        public HeightPlan Plan;
        public string LastFailure;
        public int FailureNode = -1;
        public EBuildCondition FailureCondition;
        public float[] VerifiedRadii;
        public int[] VerifiedLevels;
        public int[] RequiredRaise;
        public int[] RequiredLower;
        public bool ManualRequested;
        public bool AutoRequested;
        public bool RestoreRequested;
        public bool CancelRequested;
        public bool CandidateAppliedThisFrame;
        public bool RepeatCandidate;
        public bool TriedOppositePlanningDirection;
        public bool TriedAutoForFingerprint;
        public string Status;
        public float StatusUntil;
        public int LastAppliedFrame = -1;
    }

    internal static class OverpassController
    {
        private static readonly Dictionary<int, SearchState> States = new Dictionary<int, SearchState>();
        private static GUIStyle _statusStyle;
        private static Texture2D _background;

        public static void ResetAll()
        {
            States.Clear();
        }

        private static int ToolId(BuildTool_Path tool) => tool.GetHashCode();

        public static void Update()
        {
            var tool = GamePathAdapter.ActiveTool;
            if (tool == null) return;
            if (Plugin.SearchHotkey.Value.IsDown())
                RequestSearch(tool, manual: true);
            if (Plugin.ClearHotkey.Value.IsDown())
                RequestRestore(tool);
        }

        public static void OnGUI()
        {
            var tool = GamePathAdapter.ActiveTool;
            if (tool == null) return;
            string text = GetCursorStatus(tool);
            if (string.IsNullOrEmpty(text) || Event.current == null || Event.current.type != EventType.Repaint) return;
            EnsureStyle();
            float width = Mathf.Min(480f, _statusStyle.CalcSize(new GUIContent(text)).x + 18f);
            var rect = new Rect(18f, Screen.height - 104f, width, 27f);
            GUI.DrawTexture(rect, _background);
            GUI.Label(new Rect(rect.x + 5f, rect.y + 2f, rect.width - 8f, rect.height - 2f), text, _statusStyle);
        }

        private static SearchState StateFor(BuildTool_Path tool)
        {
            int id = ToolId(tool);
            if (!States.TryGetValue(id, out var state))
            {
                state = new SearchState();
                States[id] = state;
            }
            return state;
        }

        private static void RequestSearch(BuildTool_Path tool, bool manual)
        {
            var state = StateFor(tool);
            if (state.Mode == SearchMode.Applied)
            {
                // Let the next native DeterminePreviews rebuild the original path and
                // run a fresh baseline check before capturing collision nodes again.
                state.Mode = SearchMode.Idle;
                state.Plan = null;
                state.VerifiedRadii = null;
                state.VerifiedLevels = null;
            }
            if (manual) state.ManualRequested = true;
            else state.AutoRequested = true;
            state.CancelRequested = false;
            state.Status = "等待原生碰撞结果…";
            state.StatusUntil = Time.realtimeSinceStartup + 3f;
        }

        private static void RequestRestore(BuildTool_Path tool)
        {
            var state = StateFor(tool);
            state.RestoreRequested = true;
            state.ManualRequested = false;
            state.AutoRequested = false;
            state.Plan = null;
            state.VerifiedRadii = null;
            state.Mode = SearchMode.Idle;
            state.Status = "下一帧恢复原高度";
            state.StatusUntil = Time.realtimeSinceStartup + 2f;
        }

        public static void ToolClosed(BuildTool_Path tool)
        {
            if (tool == null) return;
            States.Remove(ToolId(tool));
        }

        public static void AfterDeterminePreviews(BuildTool_Path tool)
        {
            if (tool == null || tool.buildPreviews == null || tool.buildPreviews.Count == 0) return;
            var state = StateFor(tool);
            string fingerprint = GamePathAdapter.Fingerprint(tool);
            state.CandidateAppliedThisFrame = false;

            if (state.Fingerprint == null) state.Fingerprint = fingerprint;
            if (state.Fingerprint != fingerprint)
            {
                bool continuesAfterClick = state.Mode == SearchMode.Applied || state.ManualRequested;
                state.Fingerprint = fingerprint;
                state.Nodes = null;
                state.Plan = null;
                state.VerifiedRadii = null;
                state.VerifiedLevels = null;
                state.RequiredRaise = null;
                state.RequiredLower = null;
                state.FixedNodes = null;
                state.TriedAutoForFingerprint = false;
                state.CandidateIndex = 0;
                state.Direction = 0;
                state.TargetSteps = 1;
                state.Mode = SearchMode.Idle;
                if (continuesAfterClick && Plugin.AutoTryOnCollision.Value)
                    state.AutoRequested = true;
            }

            if (state.RestoreRequested)
            {
                state.RestoreRequested = false;
                state.Mode = SearchMode.Idle;
                state.Plan = null;
                state.VerifiedRadii = null;
                state.Status = "已恢复原高度";
                state.StatusUntil = Time.realtimeSinceStartup + 2f;
                return;
            }

            if (state.CancelRequested)
            {
                state.CancelRequested = false;
                state.Mode = SearchMode.Idle;
                state.Plan = null;
                state.VerifiedRadii = null;
                state.Status = "已取消自动绕行";
                state.StatusUntil = Time.realtimeSinceStartup + 2f;
                return;
            }

            if (state.Mode == SearchMode.Applied && state.VerifiedRadii != null &&
                state.VerifiedRadii.Length == tool.buildPreviews.Count)
            {
                GamePathAdapter.ApplyRadii(tool, state.VerifiedRadii);
                state.CandidateAppliedThisFrame = true;
                state.LastAppliedFrame = tool.frame;
                return;
            }

            if (state.Mode == SearchMode.Searching && state.Plan == null)
            {
                // A geometrically impossible direction is advanced here, one candidate
                // per native frame, without recursive planning calls.
                PrepareNextPlan(tool, state);
            }

            if (state.Mode == SearchMode.Searching && state.Plan != null &&
                state.Plan.Radii.Length == tool.buildPreviews.Count)
            {
                GamePathAdapter.ApplyRadii(tool, state.Plan.Radii);
                state.CandidateAppliedThisFrame = true;
                state.LastAppliedFrame = tool.frame;
            }
        }

        public static void AfterNativeColliderActivation(BuildTool_Path tool)
        {
            if (tool == null) return;
            if (!States.TryGetValue(ToolId(tool), out var state)) return;
            if (state.CandidateAppliedThisFrame || state.Mode == SearchMode.Applied)
                GamePathAdapter.ActivatePathColliders(tool);
        }

        /// <summary>Runs immediately after the game's own condition check, once per frame.</summary>
        public static bool AfterNativeCheck(BuildTool_Path tool, bool nativeResult)
        {
            if (tool == null || tool.buildPreviews == null) return nativeResult;
            if (!States.TryGetValue(ToolId(tool), out var state))
            {
                if (Plugin.AutoTryOnCollision.Value && GamePathAdapter.HasBuildingCollision(tool))
                {
                    state = StateFor(tool);
                    state.TriedAutoForFingerprint = true;
                    StartSearch(tool, state, false);
                    PrepareNextPlan(tool, state);
                }
                return nativeResult;
            }

            // The original path finished checking. A hotkey or auto request can now use
            // the actual collision nodes rather than guessing from pre-check conditions.
            if (!state.CandidateAppliedThisFrame)
            {
                if (state.ManualRequested || state.AutoRequested)
                {
                    bool manual = state.ManualRequested;
                    state.ManualRequested = false;
                    state.AutoRequested = false;
                    if (!manual && state.TriedAutoForFingerprint)
                    {
                        state.AutoRequested = false;
                        return nativeResult;
                    }
                    if (GamePathAdapter.HasBuildingCollision(tool))
                    {
                        if (!manual) state.TriedAutoForFingerprint = true;
                        StartSearch(tool, state, manual);
                        PrepareNextPlan(tool, state);
                    }
                    else if (manual)
                    {
                        state.Mode = SearchMode.Idle;
                        state.Status = "当前路径没有需要绕行的建筑碰撞";
                        state.StatusUntil = Time.realtimeSinceStartup + 2.5f;
                    }
                }
                else if (state.Mode == SearchMode.Applied)
                {
                    // The path was rebuilt without our radii (for example after an external
                    // refresh). Do not claim that the old verified profile is still active.
                    state.Mode = SearchMode.Idle;
                    state.VerifiedRadii = null;
                }
                else if (Plugin.AutoTryOnCollision.Value && !state.TriedAutoForFingerprint &&
                         GamePathAdapter.HasBuildingCollision(tool))
                {
                    state.AutoRequested = true;
                    state.TriedAutoForFingerprint = true;
                    StartSearch(tool, state, false);
                    PrepareNextPlan(tool, state);
                }
                return nativeResult;
            }

            state.CandidateAppliedThisFrame = false;
            // A request only starts a search. Do not leave it set while candidates are
            // being tested; otherwise a later mouse movement could auto-start another
            // search even when automatic mode is disabled.
            state.ManualRequested = false;
            state.AutoRequested = false;
            string failure = GamePathAdapter.SearchFailure(tool, out int index, out var condition, out bool geometryFailure);
            if (nativeResult && failure == null)
            {
                state.Mode = SearchMode.Applied;
                // CheckBuildConditions may nudge a preview by 2/3 m while resolving
                // belt-to-belt overlaps. Preserve the exact radii the game accepted;
                // reapplying the pre-check plan next frame would undo that adjustment.
                state.VerifiedRadii = GamePathAdapter.CaptureAppliedRadii(tool);
                state.VerifiedLevels = (int[])state.Plan.Levels.Clone();
                state.Status = DescribeSuccess(state.Plan);
                state.StatusUntil = Time.realtimeSinceStartup + 6f;
                state.LastFailure = null;
                Plugin.Diagnostic($"Verified candidate #{state.CandidateIndex}, cost={state.Plan.Cost}, changed={state.Plan.ChangedNodes}");
                return true;
            }

            if (state.Mode == SearchMode.Applied)
            {
                // Existing solution became invalid because a building/inventory/world state
                // changed. Never leave a stale profile on a confirmable preview.
                state.VerifiedRadii = null;
                state.VerifiedLevels = null;
                state.Mode = SearchMode.Idle;
                state.ManualRequested = false;
                state.AutoRequested = Plugin.AutoTryOnCollision.Value && GamePathAdapter.IsCollision(condition);
                state.TriedAutoForFingerprint = false;
                return false;
            }

            state.ValidatedDirections |= state.Direction > 0 ? 1 : 2;
            int failedDirection = state.Direction;
            state.LastFailure = failure ?? "CheckBuildConditions=false";
            state.FailureNode = index;
            state.FailureCondition = condition;
            Plugin.Diagnostic($"Reject #{state.CandidateIndex}: {condition} at {index}, dir={state.Direction}, target={state.TargetSteps}, slope={state.Slope:0.###}");

            if (!geometryFailure)
            {
                Exhaust(state, "原路径还有与高度无关的限制：" + condition);
                return false;
            }

            if (condition == EBuildCondition.Collide || condition == EBuildCondition.Covered ||
                condition == EBuildCondition.Occupied)
            {
                LearnRequiredClearance(tool, state, index, failedDirection);
                // Let the opposite direction run at this clearance tier before
                // advancing the whole path to another target height.
                state.RepeatCandidate = false;
            }
            else if (condition == EBuildCondition.TooBendToLift || condition == EBuildCondition.JointCannotLift ||
                     condition == EBuildCondition.TooBendInBeltJunction)
            {
                MarkJunctionsFixed(tool, state, index);
                state.RepeatCandidate = true;
            }
            else if (condition == EBuildCondition.TooSteep)
            {
                state.Slope = Math.Max(0.24f, state.Slope * 0.72f);
                state.RepeatCandidate = true;
            }
            else if (condition == EBuildCondition.OutOfVerticalConstructionHeight ||
                     condition == EBuildCondition.NeedGround || condition == EBuildCondition.MayBeBuried)
            {
                state.RepeatCandidate = false;
            }
            else if (!geometryFailure)
            {
                Exhaust(state, "高度方案仍受原版规则限制：" + condition);
                return false;
            }

            PrepareNextPlan(tool, state);
            return false;
        }

        private static void LearnRequiredClearance(BuildTool_Path tool, SearchState state, int failedIndex, int direction)
        {
            int n = tool.buildPreviews.Count;
            if (state.RequiredRaise == null || state.RequiredRaise.Length != n) state.RequiredRaise = new int[n];
            if (state.RequiredLower == null || state.RequiredLower.Length != n) state.RequiredLower = new int[n];

            int from = Math.Max(0, failedIndex);
            int to = failedIndex >= 0 ? Math.Min(n - 1, failedIndex) : n - 1;
            for (int i = from; i <= to; i++)
            {
                int testedLevel;
                if (i < tool.buildPreviews.Count && state.Nodes != null && i < state.Nodes.Length)
                {
                    float testedOffset = tool.buildPreviews[i].lpos.magnitude - state.Nodes[i].Radius;
                    testedLevel = Mathf.RoundToInt(testedOffset / (2f / 3f));
                }
                else
                {
                    testedLevel = state.Plan != null && i < state.Plan.Levels.Length
                        ? state.Plan.Levels[i]
                        : direction * state.TargetSteps;
                }
                if (direction > 0)
                    state.RequiredRaise[i] = Math.Max(state.RequiredRaise[i], testedLevel + 1);
                else if (direction < 0)
                    state.RequiredLower[i] = Math.Max(state.RequiredLower[i], -testedLevel + 1);
            }
        }

        private static void StartSearch(BuildTool_Path tool, SearchState state, bool manual)
        {
            state.Nodes = GamePathAdapter.CaptureNodes(tool);
            state.BaselineCollision = new bool[state.Nodes.Length];
            for (int i = 0; i < state.Nodes.Length; i++) state.BaselineCollision[i] = state.Nodes[i].Collision;
            state.PlanningDirection = 0;
            state.CandidateIndex = 0;
            state.Direction = 0;
            state.TargetSteps = 1;
            state.FixedNodes = null;
            state.TriedOppositePlanningDirection = false;
            state.Plan = null;
            state.VerifiedRadii = null;
            state.VerifiedLevels = null;
            state.RequiredRaise = new int[state.Nodes.Length];
            state.RequiredLower = new int[state.Nodes.Length];
            state.Mode = SearchMode.Searching;
            state.Slope = Math.Min(Plugin.MaxSlope.Value, NativeSlopeLimit(tool));
            state.Status = "正在比较上升与下降方案…";
            state.StatusUntil = Time.realtimeSinceStartup + 8f;
            Plugin.Diagnostic($"Start search {state.Fingerprint}; nodes={state.Nodes.Length}; manual={manual}");
        }

        private static float NativeSlopeLimit(BuildTool_Path tool)
        {
            try
            {
                if (tool.actionBuild.history != null && tool.actionBuild.history.beltVerticalConstruction)
                    return Math.Max(Plugin.MaxSlope.Value, 1.6f);
            }
            catch { }
            return 0.78f;
        }

        private static void PrepareNextPlan(BuildTool_Path tool, SearchState state)
        {
            int budget = Plugin.MaxCandidatesPerPath.Value;
            if (state.CandidateIndex >= budget)
            {
                Exhaust(state, "已达到候选验证上限，保留原版碰撞提示");
                return;
            }

            // One vanilla height level is 4/3 m; the planner's half-step is 2/3 m.
            int maxRaise = Mathf.RoundToInt(Plugin.MaxRaiseHeight.Value * 2f);
            int maxLower = Mathf.RoundToInt(Plugin.MaxLowerHeight.Value * 2f);

            if (!state.RepeatCandidate)
                AdvanceCandidate(state, maxRaise, maxLower);
            state.RepeatCandidate = false;

            // Skip only the exhausted direction. The opposite direction must still get
            // every height step; otherwise impossible lowering could hide a valid raise.
            int guard = 0;
            while (state.TargetSteps > (state.Direction > 0 ? maxRaise : maxLower) && guard++ < 64)
                AdvanceCandidate(state, maxRaise, maxLower);
            if (state.TargetSteps > Math.Max(maxRaise, maxLower))
            {
                Exhaust(state, "已达到配置的升降高度上限，保留原版碰撞提示");
                return;
            }

            state.CandidateIndex++;
            if (state.CandidateIndex > budget)
            {
                Exhaust(state, "没有找到可通过的升降路径，保留原版碰撞提示");
                return;
            }

            if (state.Nodes == null || state.Nodes.Length != tool.buildPreviews.Count)
                state.Nodes = GamePathAdapter.CaptureNodes(tool);

            var options = CreateOptions(tool, state, maxRaise, maxLower);

            // At a new clearance step, estimate both directions and validate the shorter
            // expected belt first. The other direction remains queued if native checks reject it.
            if (!state.RepeatCandidate && state.ComparedTargetSteps != state.TargetSteps && state.TargetSteps <= Math.Min(maxRaise, maxLower))
            {
                state.ComparedTargetSteps = state.TargetSteps;
                int selected = SelectCheaperDirection(state, options, maxRaise, maxLower);
                if (selected != 0) state.Direction = selected;
            }

            if (state.PlanningDirection != state.Direction)
            {
                state.PlanningDirection = state.Direction;
                if (state.BaselineCollision != null && state.Nodes != null)
                {
                    for (int i = 0; i < state.Nodes.Length && i < state.BaselineCollision.Length; i++)
                        state.Nodes[i].Collision = state.BaselineCollision[i];
                }
                state.FixedNodes = null;
                state.FailureNode = -1;
                state.Slope = Math.Min(Plugin.MaxSlope.Value, NativeSlopeLimit(tool));
            }

            options.Direction = state.Direction;
            options.AdditionalFixedNodes = state.FixedNodes;
            options.MaxSlope = state.Slope;
            HeightPlan plan = null;
            string lastPlanningFailure = "没有可用的高度剖面";
            float slopeLimit = NativeSlopeLimit(tool);
            // Iterate instead of recursing: a long path can have many junctions, and
            // recursive replanning would risk a stack overflow on an impossible route.
            for (int attempt = 0; attempt < 24; attempt++)
            {
                options.MaxSlope = state.Slope;
                try { plan = HeightPlanner.Plan(state.Nodes, options); }
                catch (Exception ex)
                {
                    Exhaust(state, "规划失败：" + ex.Message);
                    return;
                }
                if (plan.Found) break;
                lastPlanningFailure = plan.FailureReason;

                if (state.Slope + 0.04f < slopeLimit && attempt < 8)
                {
                    state.Slope = Math.Min(slopeLimit, state.Slope * 1.14f + 0.025f);
                    Plugin.Diagnostic($"Replanning with slope {state.Slope:0.###}: {plan.FailureReason}");
                    continue;
                }
                if (MarkJunctionsFixed(tool, state, state.FailureNode))
                {
                    // MarkJunctionsFixed may allocate or resize the array after options
                    // were created; always use the latest fixed-node mask on retry.
                    options.AdditionalFixedNodes = state.FixedNodes;
                    continue;
                }
                break;
            }

            if (plan == null || !plan.Found)
            {
                state.Plan = null;
                state.ValidatedDirections |= state.Direction > 0 ? 1 : 2;
                // AdvanceCandidate can switch to the opposite direction or increase the
                // clearance tier. Do not endlessly retry an identical geometric profile.
                state.RepeatCandidate = false;
                Plugin.Diagnostic("Current direction has no geometric profile; advancing candidate: " + lastPlanningFailure);
                // AfterDeterminePreviews prepares the next candidate on the following frame.
                // Do not recurse here: long paths and many junctions must never stack overflow.
                return;
            }

            state.Plan = plan;
            state.Status = $"试算 {state.CandidateIndex}/{budget}：{(state.Direction > 0 ? "上升" : "下降")} {state.TargetSteps * 0.5f:0.##} 格";
            state.StatusUntil = Time.realtimeSinceStartup + 8f;
        }

        private static PlanOptions CreateOptions(BuildTool_Path tool, SearchState state, int maxRaise, int maxLower)
        {
            return new PlanOptions
            {
                MaxSlope = state.Slope,
                MaxRaiseSteps = maxRaise,
                MaxLowerSteps = maxLower,
                AbsoluteMaxRadius = GamePathAdapter.HeightLimitRadius(tool),
                PreferLowerOnTie = Plugin.PreferLower.Value,
                Direction = state.Direction,
                TargetSteps = state.TargetSteps,
                AdditionalFixedNodes = state.FixedNodes,
                RequiredRaiseSteps = state.RequiredRaise,
                RequiredLowerSteps = state.RequiredLower
            };
        }

        private static int SelectCheaperDirection(SearchState state, PlanOptions options, int maxRaise, int maxLower)
        {
            int first = Plugin.PreferLower.Value ? -1 : 1;
            if (state.TargetSteps > (first > 0 ? maxRaise : maxLower)) first = -first;
            int second = -first;
            if (state.TargetSteps > (second > 0 ? maxRaise : maxLower)) return first;

            var savedDirection = options.Direction;
            HeightPlan a, b;
            try
            {
                options.Direction = first;
                a = HeightPlanner.Plan(state.Nodes, options);
                options.Direction = second;
                b = HeightPlanner.Plan(state.Nodes, options);
            }
            finally { options.Direction = savedDirection; }

            if (!a.Found && !b.Found) return 0;
            if (!a.Found) return second;
            if (!b.Found) return first;
            // EstimatedBeltLength includes the extra radial length of every ramp. Add a
            // small movement penalty so near-equal cases honor the configured tie break.
            double ca = a.EstimatedBeltLength + a.AscentSteps * 0.01 + a.DescentSteps * 0.01;
            double cb = b.EstimatedBeltLength + b.AscentSteps * 0.01 + b.DescentSteps * 0.01;
            if (Math.Abs(ca - cb) < 0.08) return first;
            return ca < cb ? first : second;
        }

        private static void AdvanceCandidate(SearchState state, int maxRaise, int maxLower)
        {
            if (state.Direction == 0)
            {
                state.Direction = Plugin.PreferLower.Value ? -1 : 1;
                state.ValidatedDirections = 0;
                return;
            }

            // ValidatedDirections is set ONLY after a native check (or after a
            // geometrically impossible profile has been rejected), never when a
            // candidate is merely queued. Cost comparison may switch the first
            // direction, so marking it here could skip the other direction.
            int other = -state.Direction;
            int otherLimit = other > 0 ? maxRaise : maxLower;
            if ((state.ValidatedDirections & (other > 0 ? 1 : 2)) == 0 && state.TargetSteps <= otherLimit)
            {
                state.Direction = other;
                return;
            }

            state.TargetSteps++;
            state.ValidatedDirections = 0;
            state.ComparedTargetSteps = -1;
            state.Direction = Plugin.PreferLower.Value ? -1 : 1;
            if (state.TargetSteps > maxRaise && state.TargetSteps > maxLower) return;
        }

        private static bool MarkJunctionsFixed(BuildTool_Path tool, SearchState state, int failedIndex)
        {
            int n = tool.buildPreviews.Count;
            if (state.FixedNodes == null) state.FixedNodes = new bool[n];
            else if (state.FixedNodes.Length != n) Array.Resize(ref state.FixedNodes, n);

            bool added = false;
            for (int i = 1; i < n - 1; i++)
            {
                bool isJunction = state.Nodes != null && i < state.Nodes.Length && state.Nodes[i].Junction;
                if (isJunction && !state.FixedNodes[i]) { state.FixedNodes[i] = true; added = true; }
            }
            if (failedIndex >= 0)
            {
                for (int i = Math.Max(0, failedIndex - 1); i <= Math.Min(n - 1, failedIndex + 1); i++)
                {
                    if (!state.FixedNodes[i]) { state.FixedNodes[i] = true; added = true; }
                }
            }
            if (!added && failedIndex < 0 && state.FixedNodes != null)
            {
                // Ensure a retry cannot recurse forever when no junction was identified.
                for (int i = 1; i < n - 1; i++)
                {
                    if (!state.FixedNodes[i]) { state.FixedNodes[i] = true; added = true; break; }
                }
            }
            if (!added) state.RepeatCandidate = false;
            return added;
        }

        private static string DescribeSuccess(HeightPlan plan)
        {
            int up = 0, down = 0;
            foreach (int level in plan.Levels)
            {
                up = Math.Max(up, level);
                down = Math.Max(down, -level);
            }
            string height = up > 0 ? $"最高 +{up * 0.5f:0.##} 格" : $"最低 -{down * 0.5f:0.##} 格";
            return $"立交路径已验证：{height}，{plan.ChangedNodes} 个高度调整点";
        }

        private static void Exhaust(SearchState state, string reason)
        {
            state.Mode = SearchMode.Exhausted;
            state.Plan = null;
            state.Status = reason;
            state.StatusUntil = Time.realtimeSinceStartup + 8f;
            Plugin.Diagnostic("Exhausted: " + reason + "; last=" + state.LastFailure);
        }

        public static bool IsSearchActive(BuildTool_Path tool)
        {
            return tool != null && States.TryGetValue(ToolId(tool), out var state) &&
                   (state.Mode == SearchMode.Searching || state.ManualRequested || state.AutoRequested);
        }

        public static string GetCursorStatus(BuildTool_Path tool)
        {
            if (!Plugin.ShowStatus.Value || tool == null) return null;
            if (!States.TryGetValue(ToolId(tool), out var state)) return null;
            if (state.Mode == SearchMode.Applied || state.Mode == SearchMode.Searching ||
                state.ManualRequested || state.AutoRequested) return state.Status;
            return Time.realtimeSinceStartup <= state.StatusUntil ? state.Status : null;
        }

        private static void EnsureStyle()
        {
            if (_statusStyle != null) return;
            _statusStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(8, 8, 4, 4),
                normal = { textColor = new Color(0.72f, 0.95f, 1f) }
            };
            _background = new Texture2D(1, 1);
            _background.SetPixel(0, 0, new Color(0.035f, 0.055f, 0.07f, 0.88f));
            _background.Apply();
        }
    }
}
