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
        public readonly DragOverpassSession DragSession = new DragOverpassSession();
        public string Fingerprint => DragSession.Fingerprint;
        public SearchMode Mode;
        public PathNode[] Nodes;
        public bool[] BaselineCollision;
        public int PlanningDirection;
        public int CandidateIndex;
        public bool SearchStarted;
        public int Direction;
        public int TargetSteps = 1;
        /// <summary>The user asked for ramps for this session (double hotkey press).</summary>
        public bool ForceRamp;
        /// <summary>The native check refused a vertical step, so this search stays on ramps.</summary>
        public bool VerticalRejected;
        /// <summary>The current search plans vertical jumps instead of ramps.</summary>
        public bool VerticalMode;
        public int BlockedDirections;
        public float Slope;
        public bool[] FixedNodes;
        public HeightPlan Plan;
        public string LastFailure;
        public int FailureNode = -1;
        public EBuildCondition FailureCondition;
        public Vector3[] VerifiedPositions;
        public int[] VerifiedLevels;
        public int[] RequiredRaise;
        public int[] RequiredLower;
        public bool ManualRequested;
        public bool AutoRequested;
        public bool RestoreRequested;
        public bool CancelRequested;
        public bool CandidateAppliedThisFrame;
        public bool RepeatCandidate;
        public bool TriedAutoForFingerprint;
        public string Status;
        public float StatusUntil;
        public int LastAppliedFrame = -1;
    }

    internal static class OverpassController
    {
        private const float DoublePressWindow = 0.35f;
        private static readonly Dictionary<int, SearchState> States = new Dictionary<int, SearchState>();
        private static float _lastSearchPress = -10f;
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
            {
                float now = Time.realtimeSinceStartup;
                bool doublePress = now - _lastSearchPress <= DoublePressWindow;
                _lastSearchPress = now;
                RequestSearch(tool, manual: true, forceRamp: doublePress);
            }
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

        private static void RequestSearch(BuildTool_Path tool, bool manual, bool forceRamp = false)
        {
            var state = StateFor(tool);
            if (manual)
            {
                // One press arms the whole drag. It must work from Idle, Exhausted and
                // Applied; a second press is never needed to continue or to retry.
                state.DragSession.Arm(state.Fingerprint ?? GamePathAdapter.Fingerprint(tool));
                state.ForceRamp = forceRamp;
                state.VerticalRejected = false;
                state.VerticalMode = false;
                // A press restarts planning so the chosen mode applies to the next
                // candidate instead of the one already applied this frame.
                state.Mode = SearchMode.Idle;
                state.Plan = null;
                state.VerifiedPositions = null;
                state.VerifiedLevels = null;
                state.RequiredRaise = null;
                state.RequiredLower = null;
                state.FixedNodes = null;
                state.SearchStarted = false;
                state.CandidateIndex = 0;
                state.Direction = 0;
                state.PlanningDirection = 0;
                state.TargetSteps = 1;
                state.BlockedDirections = 0;
                state.RepeatCandidate = false;
                state.ManualRequested = true;
                state.AutoRequested = false;
                state.CancelRequested = false;
                state.Status = forceRamp
                    ? "两次按键：本次拖拽改用斜坡…"
                    : GamePathAdapter.VerticalConstructionUnlocked(tool)
                        ? "一次按键：垂直上下（0.35 秒内连按两次改用斜坡）…"
                        : "一次按键：斜坡（未解锁垂直建造科技）…";
                state.StatusUntil = Time.realtimeSinceStartup + 4f;
                // The request is consumed by this frame's native CheckBuildConditions,
                // which captures fresh collision nodes. No second key press is needed.
            }
            else
            {
                state.AutoRequested = true;
                state.Status = "等待原生碰撞结果…";
                state.StatusUntil = Time.realtimeSinceStartup + 3f;
            }
        }

        private static void RequestRestore(BuildTool_Path tool)
        {
            var state = StateFor(tool);
            state.RestoreRequested = true;
            state.DragSession.Disarm();
            state.ManualRequested = false;
            state.AutoRequested = false;
            state.ForceRamp = false;
            state.VerticalRejected = false;
            state.VerticalMode = false;
            state.Plan = null;
            state.VerifiedPositions = null;
            state.VerifiedLevels = null;
            state.RequiredRaise = null;
            state.RequiredLower = null;
            state.Mode = SearchMode.Idle;
            state.Status = "已退出自动立交，下一帧恢复原高度";
            state.StatusUntil = Time.realtimeSinceStartup + 2f;
        }

        public static void ToolClosed(BuildTool_Path tool)
        {
            if (tool == null) return;
            States.Remove(ToolId(tool));
        }

        public static void PathCommitted(BuildTool_Path tool)
        {
            if (tool == null || !States.TryGetValue(ToolId(tool), out var state)) return;
            // A confirmed click ends only this one-press session. Continuous belt
            // building starts a new native path and must not inherit the old request.
            state.DragSession.Disarm();
            state.ManualRequested = false;
            state.AutoRequested = false;
            state.ForceRamp = false;
            state.VerticalRejected = false;
            state.VerticalMode = false;
            state.Mode = SearchMode.Idle;
            state.Plan = null;
            state.VerifiedPositions = null;
            state.VerifiedLevels = null;
        }

        public static void AfterDeterminePreviews(BuildTool_Path tool)
        {
            if (tool == null || tool.buildPreviews == null || tool.buildPreviews.Count == 0) return;
            var state = StateFor(tool);
            string fingerprint = GamePathAdapter.Fingerprint(tool);
            state.CandidateAppliedThisFrame = false;

            bool pathChanged = state.DragSession.Observe(fingerprint);
            if (pathChanged)
            {
                bool continueArmed = state.DragSession.Armed;
                state.Nodes = null;
                state.Plan = null;
                state.VerifiedPositions = null;
                state.VerifiedLevels = null;
                state.RequiredRaise = null;
                state.RequiredLower = null;
                state.FixedNodes = null;
                state.TriedAutoForFingerprint = false;
                state.CandidateIndex = 0;
                state.SearchStarted = false;
                state.Direction = 0;
                state.TargetSteps = 1;
                state.BlockedDirections = 0;
                state.RepeatCandidate = false;
                state.ManualRequested = continueArmed;
                state.AutoRequested = !continueArmed && Plugin.AutoTryOnCollision.Value;
                state.Mode = SearchMode.Idle;
                if (continueArmed)
                    state.Status = "路径已变化，继续自动越障并在通过后回落…";
            }

            if (state.RestoreRequested)
            {
                state.RestoreRequested = false;
                state.ManualRequested = false;
                state.AutoRequested = false;
                state.SearchStarted = false;
                state.Mode = SearchMode.Idle;
                state.Plan = null;
                state.VerifiedPositions = null;
                state.Status = "已恢复原高度";
                state.StatusUntil = Time.realtimeSinceStartup + 2f;
                return;
            }

            if (state.CancelRequested)
            {
                state.CancelRequested = false;
                state.Mode = SearchMode.Idle;
                state.Plan = null;
                state.VerifiedPositions = null;
                state.Status = "已取消自动绕行";
                state.StatusUntil = Time.realtimeSinceStartup + 2f;
                return;
            }

            if (state.Mode == SearchMode.Applied && state.VerifiedPositions != null &&
                state.VerifiedPositions.Length == tool.buildPreviews.Count)
            {
                GamePathAdapter.ApplyPositions(tool, state.VerifiedPositions);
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
                if (state.VerticalMode && state.Plan.VerticalAnchors != null)
                    GamePathAdapter.ApplyVerticalProfile(tool, state.Plan.Radii, state.Plan.Levels,
                        state.Plan.VerticalAnchors);
                else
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
                if (state.DragSession.Armed && !state.SearchStarted && state.Mode == SearchMode.Idle &&
                    GamePathAdapter.SearchFailure(tool, out _, out var pendingCondition, out _) != null &&
                    pendingCondition == EBuildCondition.NeedExport &&
                    !GamePathAdapter.HasBuildingCollision(tool))
                {
                    // A very short/unfinished drag may report NeedExport before there
                    // is a route to evaluate. Keep the one-press session armed and wait
                    // for more path points instead of burning the candidate budget.
                    state.ManualRequested = false;
                    state.AutoRequested = false;
                    if (state.FailureCondition == EBuildCondition.NeedExport)
                        state.Status = "继续拖过障碍；路径形成后将自动升降并回落";
                    return nativeResult;
                }

                bool armedRestart = state.DragSession.Armed && state.Mode == SearchMode.Idle &&
                                    GamePathAdapter.HasBuildingCollision(tool);
                if (state.ManualRequested || state.AutoRequested || armedRestart)
                {
                    bool manual = state.ManualRequested || state.DragSession.Armed;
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
                        state.Status = "当前路径没有需要绕行的建筑碰撞；继续拖动后将自动重试";
                        state.StatusUntil = Time.realtimeSinceStartup + 2.5f;
                    }
                }
                else if (state.Mode == SearchMode.Applied)
                {
                    // The path was rebuilt without our radii (for example after an external
                    // refresh). Do not claim that the old verified profile is still active.
                    state.Mode = SearchMode.Idle;
                    state.VerifiedPositions = null;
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
            if (state.Plan == null)
            {
                // A hotkey press restarted the search while this candidate was being
                // verified. Keep the request for the next frame, where the native
                // conditions are fresh again.
                return false;
            }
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
                state.VerifiedPositions = GamePathAdapter.CaptureAppliedPositions(tool);
                state.VerifiedLevels = (int[])state.Plan.Levels.Clone();
                state.Status = DescribeSuccess(state.Plan, state.VerticalMode);
                state.StatusUntil = Time.realtimeSinceStartup + 6f;
                state.LastFailure = null;
                Plugin.Diagnostic($"Verified candidate #{state.CandidateIndex}, cost={state.Plan.Cost}, changed={state.Plan.ChangedNodes}");
                return true;
            }

            if (state.Mode == SearchMode.Applied)
            {
                // Existing solution became invalid because a building/inventory/world state
                // changed. Never leave a stale profile on a confirmable preview.
                state.VerifiedPositions = null;
                state.VerifiedLevels = null;
                state.Mode = SearchMode.Idle;
                state.ManualRequested = false;
                state.AutoRequested = Plugin.AutoTryOnCollision.Value && GamePathAdapter.IsCollision(condition);
                state.TriedAutoForFingerprint = false;
                return false;
            }

            int failedDirection = state.Direction;
            if (condition == EBuildCondition.OutOfVerticalConstructionHeight ||
                condition == EBuildCondition.NeedGround || condition == EBuildCondition.MayBeBuried ||
                condition == EBuildCondition.JointCannotLift)
                state.BlockedDirections |= failedDirection > 0 ? 1 : 2;
            if (index >= 0 && state.Nodes != null && index < state.Nodes.Length)
            {
                float actualOffset = tool.buildPreviews[index].lpos.magnitude - state.Nodes[index].Radius;
                int limitSteps = failedDirection > 0
                    ? Mathf.RoundToInt(Plugin.MaxRaiseHeight.Value * 2f)
                    : Mathf.RoundToInt(Plugin.MaxLowerHeight.Value * 2f);
                if (actualOffset * failedDirection >= limitSteps * (2f / 3f) - 0.05f)
                    state.BlockedDirections |= failedDirection > 0 ? 1 : 2;
            }
            state.RepeatCandidate = false;
            state.LastFailure = failure ?? "CheckBuildConditions=false";
            state.FailureNode = index;
            state.FailureCondition = condition;
            Plugin.Diagnostic($"Reject #{state.CandidateIndex}: {condition} at {index}, dir={state.Direction}, target={state.TargetSteps}, slope={state.Slope:0.###}");

            if (!geometryFailure)
            {
                Exhaust(state, "原路径还有与高度无关的限制：" + condition, tryRampFallback: false);
                return false;
            }

            if (condition == EBuildCondition.NeedExport)
            {
                // This is a path-length/endpoint state, not a rejected height profile.
                // Keep the one-press session alive; a changed path restarts planning.
                Exhaust(state, "继续把传送带拖过接口；路径延长后会自动重试", tryRampFallback: false);
                return false;
            }

            if (condition == EBuildCondition.Collide || condition == EBuildCondition.Covered ||
                condition == EBuildCondition.Occupied)
            {
                int testedLevel = ReadTestedLevel(tool, state, index);
                int directionLimit = failedDirection > 0
                    ? Mathf.RoundToInt(Plugin.MaxRaiseHeight.Value * 2f)
                    : Mathf.RoundToInt(Plugin.MaxLowerHeight.Value * 2f);
                bool fixedPort = index >= 0 && state.Nodes != null && index < state.Nodes.Length &&
                                  state.Nodes[index].FixedHeight;
                if (testedLevel * failedDirection >= directionLimit || fixedPort)
                {
                    state.BlockedDirections |= failedDirection > 0 ? 1 : 2;
                    state.RepeatCandidate = false;
                }
                else
                {
                    // Keep increasing ONLY this obstacle's nodes by half a step.
                    // A tall machine may need multiple increments before clearing.
                    state.RepeatCandidate = true;
                }
                LearnRequiredClearance(tool, state, index, failedDirection, testedLevel);
                LearnAllCollisionClearances(tool, state, failedDirection, directionLimit);
            }
            else if (condition == EBuildCondition.TooBendToLift || condition == EBuildCondition.JointCannotLift ||
                     condition == EBuildCondition.TooBendInBeltJunction)
            {
                state.RepeatCandidate = MarkJunctionsFixed(tool, state, index);
            }
            else if (condition == EBuildCondition.TooSteep)
            {
                if (state.VerticalMode)
                {
                    // The native check refused the vertical step here. Keep this search
                    // on ramps and restart the candidate walk with a fresh budget.
                    state.VerticalRejected = true;
                    state.VerticalMode = false;
                    state.RepeatCandidate = false;
                    state.CandidateIndex = 0;
                    state.Direction = 0;
                    state.PlanningDirection = 0;
                    state.TargetSteps = 1;
                    state.BlockedDirections = 0;
                    state.Status = "垂直上下被原版拒绝，本次拖拽改用斜坡…";
                    state.StatusUntil = Time.realtimeSinceStartup + 6f;
                }
                else
                {
                    float oldSlope = state.Slope;
                    state.Slope = Math.Max(0.24f, state.Slope * 0.72f);
                    state.RepeatCandidate = state.Slope < oldSlope - 0.001f;
                }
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

            // Let the next DeterminePreviews prepare exactly one replacement profile.
            // Keeping the rejected Plan here would reapply the same radii and skip the
            // newly learned clearance.
            state.Plan = null;
            return false;
        }

        private static int ReadTestedLevel(BuildTool_Path tool, SearchState state, int index)
        {
            if (index >= 0 && index < tool.buildPreviews.Count && state.Nodes != null && index < state.Nodes.Length)
            {
                float testedOffset = tool.buildPreviews[index].lpos.magnitude - state.Nodes[index].Radius;
                return Mathf.RoundToInt(testedOffset / (2f / 3f));
            }
            if (state.Plan != null && index >= 0 && index < state.Plan.Levels.Length)
                return state.Plan.Levels[index];
            return state.Direction * state.TargetSteps;
        }

        private static void LearnRequiredClearance(BuildTool_Path tool, SearchState state, int failedIndex, int direction, int testedLevel)
        {
            int n = tool.buildPreviews.Count;
            if (state.RequiredRaise == null || state.RequiredRaise.Length != n) state.RequiredRaise = new int[n];
            if (state.RequiredLower == null || state.RequiredLower.Length != n) state.RequiredLower = new int[n];

            int i = failedIndex >= 0 ? failedIndex : 0;
            if (i < 0 || i >= n) return;
            if (direction > 0)
                state.RequiredRaise[i] = Math.Max(state.RequiredRaise[i], testedLevel + 1);
            else if (direction < 0)
                state.RequiredLower[i] = Math.Max(state.RequiredLower[i], -testedLevel + 1);
        }

        private static void LearnAllCollisionClearances(BuildTool_Path tool, SearchState state, int direction, int directionLimit)
        {
            for (int i = 0; i < tool.buildPreviews.Count; i++)
            {
                if (!GamePathAdapter.IsCollision(tool.buildPreviews[i].condition)) continue;
                int level = ReadTestedLevel(tool, state, i);
                if (level * direction >= directionLimit)
                {
                    state.BlockedDirections |= direction > 0 ? 1 : 2;
                    state.RepeatCandidate = false;
                }
                else
                {
                    LearnRequiredClearance(tool, state, i, direction, level);
                }
            }
        }

        private static void StartSearch(BuildTool_Path tool, SearchState state, bool manual)
        {
            state.Nodes = GamePathAdapter.CaptureNodes(tool);
            state.BaselineCollision = new bool[state.Nodes.Length];
            for (int i = 0; i < state.Nodes.Length; i++) state.BaselineCollision[i] = state.Nodes[i].Collision;
            state.PlanningDirection = 0;
            state.CandidateIndex = 0;
            state.BlockedDirections = 0;
            state.SearchStarted = true;
            state.Direction = 0;
            state.TargetSteps = 1;
            state.FixedNodes = null;
            state.Plan = null;
            state.VerifiedPositions = null;
            state.VerifiedLevels = null;
            state.RequiredRaise = new int[state.Nodes.Length];
            state.RequiredLower = new int[state.Nodes.Length];
            state.Mode = SearchMode.Searching;
            state.Slope = Math.Min(Plugin.MaxSlope.Value, NativeSlopeLimit(tool));
            state.VerticalMode = !state.ForceRamp && !state.VerticalRejected &&
                                 GamePathAdapter.VerticalConstructionUnlocked(tool);
            state.Status = state.VerticalMode ? "正在比较垂直上升与下降方案…" : "正在比较上升与下降斜坡方案…";
            state.StatusUntil = Time.realtimeSinceStartup + 8f;
            Plugin.Diagnostic($"Start search {state.Fingerprint}; nodes={state.Nodes.Length}; manual={manual}; vertical={state.VerticalMode}");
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
            // RepeatCandidate is consumed here: the learned per-node clearance is
            // already stored in RequiredRaise/RequiredLower for this next profile.
            state.RepeatCandidate = false;

            if ((state.BlockedDirections & 3) == 3)
            {
                Exhaust(state, "上升和下降均无可行高度剖面，保留原版碰撞提示");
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

            if (state.CandidateIndex == 1 && state.PlanningDirection == 0)
                state.Direction = ChooseInitialDirection(state, CreateOptions(tool, state, maxRaise, maxLower));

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
                int directionBit = state.Direction > 0 ? 1 : 2;
                state.BlockedDirections |= directionBit;
                state.RepeatCandidate = false;
                Plugin.Diagnostic("Current direction has no geometric profile; trying the other direction: " + lastPlanningFailure);
                if ((state.BlockedDirections & 3) == 3)
                {
                    Exhaust(state, "上升和下降都没有足够的引道或净空，保留原版碰撞提示");
                    return;
                }
                // AfterDeterminePreviews prepares the opposite direction next frame.
                return;
            }

            state.Plan = plan;
            state.Status = $"试算 {state.CandidateIndex}/{budget}（{(state.VerticalMode ? "垂直" : "斜坡")}）：{(state.Direction > 0 ? "上升" : "下降")} {state.TargetSteps * 0.5f:0.##} 格";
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
                UsePerNodeClearance = true,
                VerticalJumps = state.VerticalMode,
                AdditionalFixedNodes = state.FixedNodes,
                RequiredRaiseSteps = state.RequiredRaise,
                RequiredLowerSteps = state.RequiredLower
            };
        }

        private static int ChooseInitialDirection(SearchState state, PlanOptions options)
        {
            int preferred = Plugin.PreferLower.Value ? -1 : 1;
            int other = -preferred;
            var saved = options.Direction;
            try
            {
                options.Direction = preferred;
                var a = HeightPlanner.Plan(state.Nodes, options);
                options.Direction = other;
                var b = HeightPlanner.Plan(state.Nodes, options);
                if (!a.Found && b.Found) return other;
                if (a.Found && b.Found)
                {
                    // Preserve the requested raise-first behavior unless lowering is
                    // materially shorter; small differences honor the tie-break config.
                    double ca = a.EstimatedBeltLength + a.AscentSteps * 0.01 + a.DescentSteps * 0.01;
                    double cb = b.EstimatedBeltLength + b.AscentSteps * 0.01 + b.DescentSteps * 0.01;
                    if (cb + 0.35 < ca) return other;
                }
                return preferred;
            }
            catch
            {
                return preferred;
            }
            finally { options.Direction = saved; }
        }

        private static void AdvanceCandidate(SearchState state, int maxRaise, int maxLower)
        {
            int preferred = Plugin.PreferLower.Value ? -1 : 1;
            if (state.Direction == 0)
            {
                state.Direction = preferred;
                state.TargetSteps = 1;
                return;
            }

            int currentBit = state.Direction > 0 ? 1 : 2;
            int other = -state.Direction;
            int otherBit = other > 0 ? 1 : 2;
            if ((state.BlockedDirections & currentBit) != 0)
            {
                if ((state.BlockedDirections & otherBit) != 0)
                {
                    Exhaust(state, "上升和下降均无可行高度剖面，保留原版碰撞提示");
                    return;
                }
                state.Direction = other;
                state.TargetSteps = 1;
                state.RepeatCandidate = false;
                return;
            }

            // Only a safety/display tier. Actual clearance is learned independently
            // for each colliding node and is never copied to unrelated obstacles.
            state.TargetSteps++;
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

        private static string DescribeSuccess(HeightPlan plan, bool vertical)
        {
            int up = 0, down = 0;
            foreach (int level in plan.Levels)
            {
                up = Math.Max(up, level);
                down = Math.Max(down, -level);
            }
            string height = up > 0 ? $"最高 +{up * 0.5f:0.##} 格" : $"最低 -{down * 0.5f:0.##} 格";
            string mode = vertical ? "垂直上下" : "斜坡";
            return $"立交路径已验证（{mode}）：{height}，{plan.ChangedNodes} 个高度调整点";
        }

        private static void Exhaust(SearchState state, string reason, bool tryRampFallback = true)
        {
            if (tryRampFallback && state.VerticalMode && !state.ForceRamp && !state.VerticalRejected)
            {
                // A default vertical press must never lose a route that ramps could
                // still build, so restart the candidate walk on ramps for this drag.
                state.VerticalRejected = true;
                state.VerticalMode = false;
                state.Plan = null;
                state.FixedNodes = null;
                state.RequiredRaise = null;
                state.RequiredLower = null;
                state.FailureNode = -1;
                state.CandidateIndex = 0;
                state.Direction = 0;
                state.PlanningDirection = 0;
                state.TargetSteps = 1;
                state.BlockedDirections = 0;
                state.RepeatCandidate = false;
                state.Mode = SearchMode.Searching;
                state.Status = "垂直上下无可行解，本次拖拽自动改用斜坡…";
                state.StatusUntil = Time.realtimeSinceStartup + 6f;
                Plugin.Diagnostic("Vertical search exhausted, falling back to ramps: " + reason);
                return;
            }

            state.Mode = SearchMode.Exhausted;
            state.Plan = null;
            state.Status = reason;
            state.StatusUntil = Time.realtimeSinceStartup + 8f;
            Plugin.Diagnostic("Exhausted: " + reason + "; last=" + state.LastFailure);
        }

        public static bool IsSearchActive(BuildTool_Path tool)
        {
            return tool != null && States.TryGetValue(ToolId(tool), out var state) &&
                   (state.Mode == SearchMode.Searching || state.ManualRequested || state.AutoRequested ||
                    state.DragSession.Armed);
        }

        public static string GetCursorStatus(BuildTool_Path tool)
        {
            if (!Plugin.ShowStatus.Value || tool == null) return null;
            if (!States.TryGetValue(ToolId(tool), out var state)) return null;
            if (state.Mode == SearchMode.Applied || state.Mode == SearchMode.Searching ||
                state.ManualRequested || state.AutoRequested || state.DragSession.Armed) return state.Status;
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
