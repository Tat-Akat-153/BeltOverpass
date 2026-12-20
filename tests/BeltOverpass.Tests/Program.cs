using System;
using BeltOverpass.Core;

internal static class Program
{
    private static int _passed;

    private static void Main()
    {
        StraightPathRaisesCollisionNodesAndReturns();
        LoweringIsChosenWhenConfiguredAndAvailable();
        FixedPortsNeverMove();
        JunctionsRemainFlat();
        InsufficientRampDistanceFails();
        GroundAndHeightCeilingAreRespected();
        ExistingSlopeIsPreserved();
        MultipleCollisionsUseOneProfile();
        HalfStepIsSupported();
        LearnedClearanceIsPerNodeAndDirectional();
        OppositeDirectionDoesNotInheritRaiseObstacle();
        LearnedClearanceAboveLimitFails();
        DifferentObstaclesKeepDifferentClearance();
        FreeCursorEndMayRemainElevated();
        OnePressSessionFollowsPathUntilCommittedOrRestored();
        SquareRouteIsFlatAndHugsTheObstacle();
        SquareRouteStaysLevelOnSlopedTerrain();
        BlockedColumnMovesOutward();
        SquareRouteNeedsTwoRaisedNodes();
        SquareRouteFailsNextToFixedPort();
        ObstaclesMergeWhenTheGapIsTooSmall();
        LateralOffsetsRampInAndOut();
        LateralFailsWithoutApproach();
        CombinedPicksShorterPerObstacle();
        CombinedTieKeepsVertical();
        CombinedRespectsForcedMode();
        CombinedLateralCellsCostCanFlipChoice();
        VerticalStairsCarveApproach();
        VerticalFreeEndExtendsPlateau();
        LateralFreeEndKeepsFullOffset();
        CombinedConflictShrinksPreviousLateral();
        LateralCanStartAtFirstMovableNode();
        VerticalFallsBackToBendTopWhenNoStraightFoot();
        CombinedMixesStartLateralAndLaterVertical();
        AStarFindsStraightPath();
        AStarRoutesAroundBlockedCells();
        AStarClimbsOverObstacleAndReturns();
        AStarNeverTurnsWhileSloped();
        AStarHandlesLongPathsAndWideDetours();
        ZeroLengthPathIsRejected();

        Console.WriteLine($"PASS: {_passed} tests");
    }

    private static void StraightPathRaisesCollisionNodesAndReturns()
    {
        var nodes = Straight(21, 1.25f, 202f);
        nodes[9].Collision = nodes[10].Collision = nodes[11].Collision = true;
        var plan = HeightPlanner.Plan(nodes, Up());
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.Radii[0] < 202.001f && Math.Abs(plan.Offsets[0]) < 0.0001f, "start moved");
        Assert(Math.Abs(plan.Offsets[20]) < 0.0001f, "end did not return to original height");
        Assert(plan.Levels[10] >= 1, "collision was not raised");
        for (int i = 1; i < nodes.Length; i++)
            Assert(Math.Abs(plan.Levels[i] - plan.Levels[i - 1]) <= 1, "ramp exceeds one half-step per grid");
    }

    private static void LoweringIsChosenWhenConfiguredAndAvailable()
    {
        var nodes = Straight(21, 1.25f, 206f);
        nodes[10].Collision = true;
        var options = Up();
        options.Direction = -1;
        var plan = HeightPlanner.Plan(nodes, options);
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.Levels[10] <= -1, "did not lower");
    }

    private static void FixedPortsNeverMove()
    {
        var nodes = Straight(21, 1.25f, 202f);
        nodes[0].FixedHeight = true;
        nodes[20].FixedHeight = true;
        nodes[10].Collision = true;
        var plan = HeightPlanner.Plan(nodes, Up());
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.Levels[0] == 0 && plan.Levels[20] == 0, "fixed endpoint moved");
    }

    private static void JunctionsRemainFlat()
    {
        var nodes = Straight(25, 1.25f, 202f);
        nodes[12].Junction = true;
        nodes[10].Collision = true;
        var plan = HeightPlanner.Plan(nodes, Up());
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.Levels[12] == plan.Levels[11] && plan.Levels[12] == plan.Levels[13], "height changes at junction");
    }

    private static void InsufficientRampDistanceFails()
    {
        var nodes = Straight(5, 0.35f, 202f);
        nodes[2].Collision = true;
        nodes[1].Junction = nodes[3].Junction = true;
        var plan = HeightPlanner.Plan(nodes, Up());
        Assert(!plan.Found, "impossible short ramp unexpectedly succeeded");
    }

    private static void GroundAndHeightCeilingAreRespected()
    {
        var nodes = Straight(15, 1.25f, 202f);
        for (int i = 0; i < nodes.Length; i++) nodes[i].GroundMinimumRadius = 202.1f;
        nodes[10].Collision = true;
        var options = Up();
        options.AbsoluteMaxRadius = 202.2f;
        var plan = HeightPlanner.Plan(nodes, options);
        Assert(!plan.Found, "allowed collision above height ceiling");
    }

    private static void ExistingSlopeIsPreserved()
    {
        var nodes = Straight(15, 1.25f, 202f);
        for (int i = 0; i < nodes.Length; i++) nodes[i].Radius += i * 0.12f;
        var before = nodes[7].Radius;
        nodes[10].Collision = true;
        var plan = HeightPlanner.Plan(nodes, Up());
        Assert(plan.Found, plan.FailureReason);
        Assert(Math.Abs(plan.Radii[7] - before) < 2f, "existing slope was globally flattened");
    }

    private static void MultipleCollisionsUseOneProfile()
    {
        var nodes = Straight(41, 1.25f, 202f);
        nodes[6].Collision = true;
        nodes[20].Collision = true;
        nodes[34].Collision = true;
        var plan = HeightPlanner.Plan(nodes, Up());
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.Levels[6] > 0 && plan.Levels[20] > 0 && plan.Levels[34] > 0, "a collision was not covered");
        Assert(Math.Abs(plan.Offsets[0]) < 0.001f && Math.Abs(plan.Offsets[40]) < 0.001f, "endpoints changed");
    }

    private static void HalfStepIsSupported()
    {
        var nodes = Straight(21, 1.25f, 202f);
        nodes[10].Collision = true;
        var plan = HeightPlanner.Plan(nodes, Up());
        Assert(plan.Found, plan.FailureReason);
        bool half = false;
        foreach (var level in plan.Levels) if (Math.Abs(level) == 1) half = true;
        Assert(half, "no half-step candidate was used");
        Assert(Math.Abs(plan.Radii[10] - nodes[10].Radius) <= 8.01f, "unexpected large raise");
    }

    private static void LearnedClearanceIsPerNodeAndDirectional()
    {
        var nodes = Straight(31, 1.25f, 202f);
        nodes[15].Collision = true;
        var options = Up();
        options.TargetSteps = 1;
        options.RequiredRaiseSteps = new int[nodes.Length];
        options.RequiredRaiseSteps[15] = 4;
        var plan = HeightPlanner.Plan(nodes, options);
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.Levels[15] >= 4, "learned raise clearance was not applied");
        Assert(plan.Levels[14] < 4 || plan.Levels[16] < 4, "learned clearance was unnecessarily applied to every node");
    }

    private static void OppositeDirectionDoesNotInheritRaiseObstacle()
    {
        var nodes = Straight(25, 1.25f, 206f);
        nodes[12].Collision = true;
        var options = Up();
        options.Direction = -1;
        options.RequiredRaiseSteps = new int[nodes.Length];
        options.RequiredRaiseSteps[12] = 12;
        var plan = HeightPlanner.Plan(nodes, options);
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.Levels[12] <= -1, "lowering inherited a raise-only obstacle constraint");
    }

    private static void LearnedClearanceAboveLimitFails()
    {
        var nodes = Straight(21, 1.25f, 202f);
        nodes[10].Collision = true;
        var options = Up();
        options.MaxRaiseSteps = 3;
        options.RequiredRaiseSteps = new int[nodes.Length];
        options.RequiredRaiseSteps[10] = 4;
        var plan = HeightPlanner.Plan(nodes, options);
        Assert(!plan.Found, "learned clearance beyond configured maximum was accepted");
    }

    private static void DifferentObstaclesKeepDifferentClearance()
    {
        var nodes = Straight(61, 1.25f, 202f);
        nodes[12].Collision = true;
        nodes[45].Collision = true;
        var options = Up();
        options.UsePerNodeClearance = true;
        options.TargetSteps = 8;
        options.RequiredRaiseSteps = new int[nodes.Length];
        // The second machine needed four half-steps; the first only one.
        options.RequiredRaiseSteps[45] = 4;
        var plan = HeightPlanner.Plan(nodes, options);
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.Levels[45] >= 4, "tall obstacle did not keep its learned clearance");
        Assert(plan.Levels[12] < plan.Levels[45], "all obstacles were flattened to the highest clearance");
        Assert(plan.Levels[30] < plan.Levels[45], "path did not descend between separated obstacles");
    }

    private static void FreeCursorEndMayRemainElevated()
    {
        var nodes = Straight(6, 1.25f, 202f);
        for (int i = 1; i < nodes.Length; i++) nodes[i].FixedHeight = false;
        nodes[0].FixedHeight = true;
        // The obstacle reaches the free cursor end: there is no post-obstacle
        // approach yet, so the unfinished path may remain temporarily elevated.
        nodes[5].Collision = true;
        var options = Up();
        var plan = HeightPlanner.Plan(nodes, options);
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.Levels[0] == 0, "connected start moved");
        Assert(plan.Levels[5] > 0, "free cursor end was incorrectly forced back to the original height");

        var extended = Straight(21, 1.25f, 202f);
        for (int i = 1; i < extended.Length; i++) extended[i].FixedHeight = false;
        extended[0].FixedHeight = true;
        extended[5].Collision = true;
        var returned = HeightPlanner.Plan(extended, options);
        Assert(returned.Found, returned.FailureReason);
        Assert(returned.Levels[20] == 0, "extended path did not descend after clearing the obstacle");
    }

    private static void OnePressSessionFollowsPathUntilCommittedOrRestored()
    {
        var session = new DragOverpassSession();
        session.Arm("path-1");
        Assert(session.Armed, "hotkey did not arm the session");
        Assert(!session.Observe("path-1"), "unchanged path reported a change");
        Assert(session.Observe("path-2"), "extended path was not observed");
        Assert(session.Armed, "path extension cancelled the one-press session");
        session.Disarm();
        Assert(!session.Armed, "commit/restore did not end the session");
        Assert(session.Observe("path-3"), "new path was not tracked after disarm");
        Assert(!session.Armed, "observing a new path unexpectedly re-armed the session");
    }

    private static void ZeroLengthPathIsRejected()
    {
        var plan = HeightPlanner.Plan(new PathNode[0], Up());
        Assert(!plan.Found, "empty path accepted");
    }

    private static void SquareRouteIsFlatAndHugsTheObstacle()
    {
        var nodes = Straight(15, 1.25f, 202f);
        nodes[6].Collision = nodes[7].Collision = nodes[8].Collision = true;
        var plan = SquarePlanner.Plan(nodes, new SquareOptions());
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.Spans.Count == 1, "expected one raised span");
        var span = plan.Spans[0];
        Assert(span.AscentFoot == 5 && span.DescentFoot == 9, "columns do not hug the obstacle");
        Assert(plan.Anchors[6] == 5 && plan.Anchors[8] == 9, "column tops are not above their feet");
        for (int i = 6; i <= 8; i++)
            Assert(Math.Abs(plan.Radii[i] - span.TopRadius) < 0.0001f, "raised run is not flat");
        Assert(Math.Abs(plan.Radii[5] - 202f) < 0.0001f && Math.Abs(plan.Radii[9] - 202f) < 0.0001f,
            "a column foot moved");
        Assert(Math.Abs(plan.Climb - (span.TopRadius - 202f)) < 0.0001f, "unexpected climb");
        for (int i = 0; i < nodes.Length; i++)
            if (i < 6 || i > 8)
                Assert(plan.Anchors[i] < 0, "an unrelated node was moved");
    }

    private static void SquareRouteStaysLevelOnSlopedTerrain()
    {
        // The original path drops about one half-step per node. Raising a node by one
        // step relative to its own baseline used to land it on its neighbour's height.
        var nodes = Straight(16, 1.26f, 202f);
        for (int i = 0; i < nodes.Length; i++) nodes[i].Radius = 202f - i * 0.665f;
        nodes[8].Collision = nodes[9].Collision = nodes[10].Collision = nodes[11].Collision = true;
        var plan = SquarePlanner.Plan(nodes, new SquareOptions());
        Assert(plan.Found, plan.FailureReason);
        var span = plan.Spans[0];
        for (int i = span.AscentFoot + 1; i <= span.DescentFoot - 1; i++)
            Assert(Math.Abs(plan.Radii[i] - span.TopRadius) < 0.0001f, "raised run follows the terrain");
        Assert(span.TopRadius - plan.Radii[span.AscentFoot] >= 2f / 3f - 0.001f, "ascent column is too short");
        Assert(span.TopRadius - plan.Radii[span.DescentFoot] >= 2f / 3f - 0.001f, "descent column is too short");
    }

    private static void BlockedColumnMovesOutward()
    {
        var nodes = Straight(15, 1.25f, 202f);
        nodes[6].Collision = nodes[7].Collision = nodes[8].Collision = true;
        var options = new SquareOptions { AscentShift = new int[15], DescentShift = new int[15] };
        options.AscentShift[6] = 1;
        options.DescentShift[6] = 2;
        var plan = SquarePlanner.Plan(nodes, options);
        Assert(plan.Found, plan.FailureReason);
        var span = plan.Spans[0];
        Assert(span.AscentFoot == 4, "ascent column did not move one node outward");
        Assert(span.DescentFoot == 11, "descent column did not move two nodes outward");
        Assert(plan.Anchors[5] == 4 && plan.Anchors[10] == 11, "column tops do not follow their feet");
    }

    private static void SquareRouteNeedsTwoRaisedNodes()
    {
        var nodes = Straight(15, 1.25f, 202f);
        nodes[7].Collision = true;
        var plan = SquarePlanner.Plan(nodes, new SquareOptions());
        Assert(plan.Found, plan.FailureReason);
        var span = plan.Spans[0];
        Assert(span.AscentFoot == 6, "ascent column does not hug the obstacle");
        Assert(span.DescentFoot - span.AscentFoot >= 3, "span is too narrow for two column tops");
    }

    private static void SquareRouteFailsNextToFixedPort()
    {
        var nodes = Straight(15, 1.25f, 202f);
        nodes[1].Collision = true;
        var plan = SquarePlanner.Plan(nodes, new SquareOptions());
        Assert(!plan.Found, "a column was placed on the fixed start node");
    }

    private static void ObstaclesMergeWhenTheGapIsTooSmall()
    {
        var nodes = Straight(21, 1.25f, 202f);
        nodes[5].Collision = nodes[8].Collision = true;
        Assert(SquarePlanner.Obstacles(nodes, null).Count == 1, "close obstacles were not merged");

        var apart = Straight(21, 1.25f, 202f);
        apart[5].Collision = apart[12].Collision = true;
        Assert(SquarePlanner.Obstacles(apart, null).Count == 2, "separate obstacles were merged");
        var plan = SquarePlanner.Plan(apart, new SquareOptions());
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.Spans.Count == 2 && plan.Spans[0].DescentFoot < plan.Spans[1].AscentFoot, "spans overlap");
    }

    private static void LateralOffsetsRampInAndOut()
    {
        var nodes = Straight(15, 1.25f, 202f);
        nodes[6].Collision = nodes[7].Collision = nodes[8].Collision = true;
        var options = new LateralOptions { CellSize = 1.25f, Cells = 2, Side = 1, Taper = 3 };
        var plan = LateralPlanner.Plan(nodes, SquarePlanner.Obstacles(nodes, null), options);
        Assert(plan.Found, plan.FailureReason);
        Assert(Math.Abs(plan.Distance - 2.5f) < 0.0001f, "unexpected offset distance");
        Assert(Math.Abs(plan.Offsets[3] - 2.5f / 3f) < 0.0001f, "ramp-in does not start one step in");
        Assert(Math.Abs(plan.Offsets[5] - 2.5f) < 0.0001f, "ramp-in does not reach the obstacle at full offset");
        for (int i = 6; i <= 8; i++)
            Assert(Math.Abs(plan.Offsets[i] - 2.5f) < 0.0001f, "obstacle nodes are not fully displaced");
        Assert(Math.Abs(plan.Offsets[11] - 2.5f / 3f) < 0.0001f, "ramp-out does not end one step out");
        Assert(Math.Abs(plan.Offsets[2]) < 0.0001f && Math.Abs(plan.Offsets[12]) < 0.0001f,
            "nodes outside the ramp moved");
        for (int i = 0; i < nodes.Length; i++)
            Assert(Math.Abs(plan.Radii[i] - nodes[i].Radius) < 0.0001f, "sideways bypass changed a height");
    }

    private static void LateralFailsWithoutApproach()
    {
        var nodes = Straight(15, 1.25f, 202f);
        nodes[1].Collision = true;
        var plan = LateralPlanner.Plan(nodes, SquarePlanner.Obstacles(nodes, null), new LateralOptions());
        Assert(!plan.Found, "sideways bypass moved the fixed start node");
    }

    private static void CombinedPicksShorterPerObstacle()
    {
        var nodes = Straight(31, 1.25f, 202f);
        nodes[6].Collision = nodes[7].Collision = true;
        nodes[20].Collision = nodes[21].Collision = true;
        var options = new CombinedOptions();
        options.Vertical.MinRadius = new float[nodes.Length];
        // The second machine is taller: a 1.5 m climb loses to a 1.25 m sideways step.
        options.Vertical.MinRadius[20] = 203.5f;
        var plan = CombinedPlanner.Plan(nodes, options);
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.VerticalCount == 1 && plan.LateralCount == 1, "obstacles were not split between modes");
        Assert(plan.Spans[0].Mode == BypassMode.Vertical && plan.Spans[0].ObstacleFirst == 6,
            "the low obstacle was not climbed over");
        Assert(plan.Spans[1].Mode == BypassMode.Lateral && plan.Spans[1].ObstacleFirst == 20,
            "the tall obstacle was not bypassed sideways");
        Assert(Math.Abs(plan.Radii[6] - (202f + 2f / 3f)) < 0.001f && Math.Abs(plan.Radii[7] - plan.Radii[6]) < 0.001f,
            "climbed run is not flat");
        Assert(plan.Anchors[6] == 5 && plan.Anchors[7] == 8, "column tops do not sit above their feet");
        Assert(Math.Abs(plan.LateralOffsets[20] - 1.25f) < 0.001f && Math.Abs(plan.LateralOffsets[21] - 1.25f) < 0.001f,
            "sideways run was not displaced by one cell");
        Assert(Math.Abs(plan.LateralOffsets[0]) < 0.001f && Math.Abs(plan.LateralOffsets[30]) < 0.001f,
            "endpoints were moved sideways");
        Assert(Math.Abs(plan.Radii[20] - 202f) < 0.001f, "sideways obstacle changed height");
    }

    private static void CombinedTieKeepsVertical()
    {
        var nodes = Straight(15, 1.25f, 202f);
        nodes[6].Collision = nodes[7].Collision = true;
        var options = new CombinedOptions();
        // One vertical step (0.667 m) equals a one-cell sideways offset: the default stays vertical.
        options.Lateral.CellSize = 2f / 3f;
        var plan = CombinedPlanner.Plan(nodes, options);
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.Spans[0].Mode == BypassMode.Vertical, "tie did not keep the vertical default");
    }

    private static void CombinedRespectsForcedMode()
    {
        var nodes = Straight(15, 1.25f, 202f);
        nodes[6].Collision = nodes[7].Collision = true;
        var options = new CombinedOptions();
        options.ForcedMode = new int[nodes.Length];
        options.ForcedMode[6] = 2;
        var lateral = CombinedPlanner.Plan(nodes, options);
        Assert(lateral.Found, lateral.FailureReason);
        Assert(lateral.Spans[0].Mode == BypassMode.Lateral, "forced lateral was not used");

        var options2 = new CombinedOptions();
        options2.Vertical.MinRadius = new float[nodes.Length];
        options2.Vertical.MinRadius[6] = 204f;
        options2.ForcedMode = new int[nodes.Length];
        options2.ForcedMode[6] = 1;
        var vertical = CombinedPlanner.Plan(nodes, options2);
        Assert(vertical.Found, vertical.FailureReason);
        Assert(vertical.Spans[0].Mode == BypassMode.Vertical, "forced vertical was not used");
    }

    private static void CombinedLateralCellsCostCanFlipChoice()
    {
        var nodes = Straight(15, 1.25f, 202f);
        nodes[6].Collision = nodes[7].Collision = true;
        var options = new CombinedOptions();
        options.Vertical.MinRadius = new float[nodes.Length];
        options.Vertical.MinRadius[6] = 203.5f;
        var oneCell = CombinedPlanner.Plan(nodes, options);
        Assert(oneCell.Found && oneCell.Spans[0].Mode == BypassMode.Lateral, "one-cell offset should beat a 1.5 m climb");

        options.LateralCells = new int[nodes.Length];
        options.LateralCells[6] = 3;
        var threeCells = CombinedPlanner.Plan(nodes, options);
        Assert(threeCells.Found, threeCells.FailureReason);
        Assert(threeCells.Spans[0].Mode == BypassMode.Vertical, "a 3.75 m sideways offset should lose to a 1.5 m climb");
    }

    private static void VerticalStairsCarveApproach()
    {
        var nodes = Straight(20, 1.25f, 202f);
        nodes[10].Collision = nodes[11].Collision = true;
        var options = new SquareOptions
        {
            AscentShift = new int[nodes.Length],
            DescentShift = new int[nodes.Length],
            MinRadius = new float[nodes.Length]
        };
        options.AscentShift[10] = 3;
        options.MinRadius[10] = 203f;
        var plan = SquarePlanner.Plan(nodes, options);
        Assert(plan.Found, plan.FailureReason);
        var span = plan.Spans[0];
        Assert(span.AscentFoot == 6, "ascent foot did not move outward");
        Assert(Math.Abs(plan.Radii[7] - (202f + 2f / 3f)) < 0.001f, "first stair is not one level high");
        Assert(Math.Abs(plan.Radii[8] - plan.Radii[7]) < 0.001f, "stair tread is not level");
        Assert(plan.Anchors[7] == 6, "stair step does not rise above the foot");
        Assert(plan.Anchors[8] == -1, "stair tread was moved horizontally");
        Assert(plan.Anchors[9] == 8, "top step does not rise above the tread");
        Assert(plan.Anchors[10] == -1 && Math.Abs(plan.Radii[10] - span.TopRadius) < 0.001f,
            "obstacle node is not on its own position at the top");
    }

    private static void VerticalFreeEndExtendsPlateau()
    {
        var nodes = Straight(12, 1.25f, 202f);
        for (int i = 1; i < nodes.Length; i++) nodes[i].FixedHeight = false;
        nodes[10].Collision = true;
        var plan = SquarePlanner.Plan(nodes, new SquareOptions());
        Assert(plan.Found, plan.FailureReason);
        var span = plan.Spans[0];
        Assert(span.FreeEnd && span.DescentFoot == nodes.Length, "free end was not detected");
        Assert(plan.Anchors[10] == 9, "ascent column is not above the foot");
        Assert(plan.Anchors[11] == -1, "free cursor end was moved horizontally");
        Assert(Math.Abs(plan.Radii[11] - plan.Radii[10]) < 0.001f, "free cursor end is not level with the plateau");
        Assert(plan.Radii[11] > nodes[11].Radius + 0.5f, "free cursor end did not stay elevated");
    }

    private static void LateralFreeEndKeepsFullOffset()
    {
        var nodes = Straight(12, 1.25f, 202f);
        for (int i = 1; i < nodes.Length; i++) nodes[i].FixedHeight = false;
        nodes[8].Collision = nodes[9].Collision = true;
        var options = new CombinedOptions();
        options.ForcedMode = new int[nodes.Length];
        options.ForcedMode[8] = 2;
        var plan = CombinedPlanner.Plan(nodes, options);
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.Spans[0].Mode == BypassMode.Lateral, "free-end obstacle did not choose a sideways bypass");
        Assert(Math.Abs(plan.LateralOffsets[11] - 1.25f) < 0.001f, "free cursor end did not keep the full offset");
        Assert(Math.Abs(plan.LateralOffsets[6] - 0.625f) < 0.001f, "ramp-in is not half a cell at its first node");
        Assert(Math.Abs(plan.LateralOffsets[5]) < 0.001f, "node before the ramp moved");
    }

    private static void CombinedConflictShrinksPreviousLateral()
    {
        var nodes = Straight(40, 1.25f, 202f);
        for (int i = 8; i <= 12; i++) nodes[i].Collision = true;
        nodes[17].Collision = nodes[18].Collision = true;
        var options = new CombinedOptions();
        options.Vertical.MinRadius = new float[nodes.Length];
        options.Vertical.MinRadius[8] = 205f;
        options.LateralTaper = new int[nodes.Length];
        options.LateralTaper[8] = 4;
        options.ForcedMode = new int[nodes.Length];
        options.ForcedMode[17] = 1;
        var plan = CombinedPlanner.Plan(nodes, options);
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.Spans.Count == 2, "expected two spans");
        Assert(plan.Spans[0].Mode == BypassMode.Lateral && plan.Spans[0].TaperOut == 3,
            "previous sideways ramp was not shortened to free room");
        Assert(plan.Spans[1].Mode == BypassMode.Vertical && plan.Spans[1].RangeFirst == 16,
            "second obstacle lost its vertical span");
    }

    private static void LateralCanStartAtFirstMovableNode()
    {
        var nodes = Straight(14, 1.25f, 202f);
        for (int i = 1; i < nodes.Length; i++) nodes[i].FixedHeight = false;
        nodes[1].Collision = nodes[2].Collision = nodes[3].Collision = true;
        var plan = CombinedPlanner.Plan(nodes, new CombinedOptions());
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.Spans[0].Mode == BypassMode.Lateral, "start-adjacent obstacle was not bypassed sideways");
        Assert(plan.Spans[0].Taper == 0 && plan.Spans[0].RangeFirst == 1,
            "sideways offset did not begin at the first movable node");
        Assert(Math.Abs(plan.LateralOffsets[0]) < 0.001f, "fixed start node was moved sideways");
        Assert(Math.Abs(plan.LateralOffsets[1] - 1.25f) < 0.001f, "first movable node is not at full offset");
    }

    private static void VerticalFallsBackToBendTopWhenNoStraightFoot()
    {
        var nodes = Straight(14, 1.25f, 202f);
        for (int i = 1; i < nodes.Length; i++) nodes[i].FixedHeight = false;
        nodes[2].Collision = nodes[3].Collision = true;
        nodes[2].Junction = true;
        var options = new SquareOptions();
        var plan = SquarePlanner.Plan(nodes, options);
        Assert(plan.Found, plan.FailureReason);
        var span = plan.Spans[0];
        Assert(span.AscentFoot == 1, "search did not fall back to the bend-adjacent foot");
        Assert(plan.Anchors[2] == 1, "bend node is not replaced by the column top");
    }

    private static void CombinedMixesStartLateralAndLaterVertical()
    {
        // Mirrors the in-game case: the drag starts right next to a first obstacle, then a
        // free stretch leads to a bend and a row of machines.
        var nodes = Straight(32, 1.25f, 202f);
        nodes[0].FixedHeight = true;
        for (int i = 1; i < nodes.Length; i++) nodes[i].FixedHeight = false;
        nodes[nodes.Length - 1].Junction = false;
        for (int i = 1; i <= 5; i++) nodes[i].Collision = true;
        nodes[10].Junction = true;
        for (int i = 10; i <= 25; i++) nodes[i].Collision = true;
        var plan = CombinedPlanner.Plan(nodes, new CombinedOptions());
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.Spans.Count == 2, "expected two obstacle spans");
        Assert(plan.Spans[0].Mode == BypassMode.Lateral && plan.Spans[0].Taper == 0,
            "start-adjacent obstacle did not start its sideways offset at the first movable node");
        Assert(plan.Spans[1].Mode == BypassMode.Vertical, "bend-adjacent machine row did not use vertical bypass");
    }

    private static AStarOptions AStarGrid(int uCount, int vCount)
    {
        int half = vCount / 2;
        return new AStarOptions
        {
            UMin = 0,
            UMax = uCount - 1,
            VMin = -half,
            VMax = vCount - half - 1,
            StartU = 0,
            StartV = 0,
            StartLevel = 0,
            GoalU = uCount - 1,
            GoalV = 0,
            GoalLevel = 0,
            MinLevel = 0,
            MaxLevel = 6,
            AllowVertical = true,
            AllowRamp = true
        };
    }

    private static void AStarFindsStraightPath()
    {
        var o = AStarGrid(6, 5);
        var r = AStarPlanner.Plan(o);
        Assert(r.Found, r.FailureReason);
        Assert(r.Steps.Count == 6, "straight path should use every cell");
        for (int i = 0; i < r.Steps.Count; i++)
            Assert(r.Steps[i].U == i && r.Steps[i].V == o.StartV && r.Steps[i].Level == 0,
                "straight path deviated");
    }

    private static void AStarRoutesAroundBlockedCells()
    {
        var o = AStarGrid(8, 5);
        o.AllowVertical = false;
        o.AllowRamp = false;
        o.IsBlocked = (u, v, l) => u >= 3 && u <= 4 && v == o.StartV && l == 0;
        var r = AStarPlanner.Plan(o);
        Assert(r.Found, r.FailureReason);
        bool detoured = false;
        foreach (var s in r.Steps)
        {
            Assert(!(s.U >= 3 && s.U <= 4 && s.V == o.StartV && s.Level == 0), "path crossed a blocked cell");
            if (s.V != o.StartV) detoured = true;
        }
        Assert(detoured, "path did not detour sideways");
    }

    private static void AStarClimbsOverObstacleAndReturns()
    {
        var o = AStarGrid(8, 5);
        o.IsBlocked = (u, v, l) => u >= 3 && u <= 4 && v == o.StartV && l < 2;
        var r = AStarPlanner.Plan(o);
        Assert(r.Found, r.FailureReason);
        int maxLevel = 0;
        foreach (var s in r.Steps)
        {
            Assert(!(s.U >= 3 && s.U <= 4 && s.V == o.StartV && s.Level < 2), "path crossed the obstacle");
            if (s.Level > maxLevel) maxLevel = s.Level;
        }
        Assert(maxLevel >= 2, "path did not climb over the obstacle");
        Assert(r.Steps[r.Steps.Count - 1].Level == 0, "path did not return to the goal level");
    }

    private static void AStarNeverTurnsWhileSloped()
    {
        var o = AStarGrid(10, 7);
        // A wall that forces a climb and a sideways detour.
        o.IsBlocked = (u, v, l) => u >= 4 && u <= 5 && l < 2;
        var r = AStarPlanner.Plan(o);
        Assert(r.Found, r.FailureReason);
        for (int i = 1; i + 1 < r.Steps.Count; i++)
        {
            var prev = r.Steps[i - 1];
            var cur = r.Steps[i];
            var next = r.Steps[i + 1];
            int d1 = HorizontalDir(prev, cur);
            int d2 = HorizontalDir(cur, next);
            if (d1 >= 0 && d2 >= 0 && d1 != d2)
            {
                Assert(prev.Level == cur.Level && cur.Level == next.Level,
                    "path turned while sloped");
            }
        }
    }

    private static void AStarHandlesLongPathsAndWideDetours()
    {
        var longPath = AStarGrid(140, 5);
        var longResult = AStarPlanner.Plan(longPath);
        Assert(longResult.Found, longResult.FailureReason);
        Assert(longResult.Steps.Count == 140, "long straight path should use every cell");

        var wide = AStarGrid(24, 30);
        wide.AllowVertical = false;
        wide.AllowRamp = false;
        wide.IsBlocked = (u, v, l) => u == 10 && v >= -12 && v <= 12;
        var detour = AStarPlanner.Plan(wide);
        Assert(detour.Found, detour.FailureReason);
        int maxAbsV = 0;
        foreach (var s in detour.Steps)
            if (Math.Abs(s.V) > maxAbsV) maxAbsV = Math.Abs(s.V);
        Assert(maxAbsV >= 13, "detour did not go past the old corridor width");
    }

    private static int HorizontalDir(AStarStep a, AStarStep b)
    {
        int du = b.U - a.U;
        int dv = b.V - a.V;
        if (du > 0) return 0;
        if (du < 0) return 1;
        if (dv > 0) return 2;
        if (dv < 0) return 3;
        return -1;
    }

    private static PathNode[] Straight(int count, float spacing, float radius)
    {
        var nodes = new PathNode[count];
        for (int i = 0; i < count; i++)
        {
            nodes[i] = new PathNode
            {
                Radius = radius,
                GroundMinimumRadius = 202f,
                HorizontalDistanceToNext = spacing,
                FixedHeight = i == 0 || i == count - 1,
                Junction = i == 0 || i == count - 1
            };
        }
        return nodes;
    }

    private static PlanOptions Up()
    {
        return new PlanOptions { Direction = 1, TargetSteps = 1, MaxRaiseSteps = 18, MaxLowerSteps = 9 };
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        _passed++;
    }
}
