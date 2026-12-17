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
        VerticalJumpsClearObstaclesWithoutRampSpace();
        VerticalJumpsStillKeepJunctionEdgesFlat();
        VerticalStepsRiseAboveTheLowerNode();
        VerticalAnchorsAlwaysPointToALowerFlattenedNode();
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
        Assert(plan.VerticalAnchors == null, "ramp plan carries vertical anchors");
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

    private static void VerticalJumpsClearObstaclesWithoutRampSpace()
    {
        // Too tight for any slope: adjacent nodes are 0.3 m apart, so a ramp cannot
        // change height at all between them.
        var nodes = Straight(7, 0.3f, 202f);
        nodes[3].Collision = true;
        var ramp = HeightPlanner.Plan(nodes, Up());
        Assert(!ramp.Found, "tight obstacle unexpectedly fit a ramp");

        var options = Up();
        options.VerticalJumps = true;
        var plan = HeightPlanner.Plan(nodes, options);
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.Levels[3] >= 1, "vertical profile did not clear the obstacle");
        Assert(plan.Levels[0] == 0 && plan.Levels[6] == 0, "vertical profile moved an endpoint");
    }

    private static void VerticalJumpsStillKeepJunctionEdgesFlat()
    {
        var nodes = Straight(9, 1.25f, 202f);
        nodes[4].Junction = true;
        nodes[5].Collision = true;
        var options = Up();
        options.VerticalJumps = true;
        var plan = HeightPlanner.Plan(nodes, options);
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.Levels[4] == plan.Levels[3] && plan.Levels[4] == plan.Levels[5],
            "vertical jump crossed a junction edge");
    }

    private static void VerticalStepsRiseAboveTheLowerNode()
    {
        var nodes = Straight(11, 1.25f, 202f);
        nodes[4].Collision = nodes[5].Collision = true;
        var options = Up();
        options.VerticalJumps = true;
        var plan = HeightPlanner.Plan(nodes, options);
        Assert(plan.Found, plan.FailureReason);
        Assert(plan.VerticalAnchors != null, "vertical plan carries no anchors");

        int first = -1, last = -1;
        for (int i = 0; i < plan.Levels.Length; i++)
        {
            if (plan.Levels[i] == 0) continue;
            if (first < 0) first = i;
            last = i;
        }
        Assert(first == 4 && last == 5, "raised plateau does not match the colliding nodes");
        Assert(plan.VerticalAnchors[first] == first - 1, "ascent does not rise above the node before the obstacle");
        Assert(plan.VerticalAnchors[last] == last + 1, "descent does not drop onto the node after the obstacle");
        for (int i = 0; i < plan.Levels.Length; i++)
            if (i != first && i != last)
                Assert(plan.VerticalAnchors[i] < 0, "an unrelated node was moved");
    }

    private static void VerticalAnchorsAlwaysPointToALowerFlattenedNode()
    {
        var nodes = Straight(13, 1.25f, 202f);
        nodes[4].Collision = nodes[5].Collision = true;
        var options = Up();
        options.VerticalJumps = true;
        options.RequiredRaiseSteps = new int[nodes.Length];
        // A taller machine behind the first one turns the plateau into a staircase.
        options.RequiredRaiseSteps[5] = 4;
        var plan = HeightPlanner.Plan(nodes, options);
        Assert(plan.Found, plan.FailureReason);
        var anchors = plan.VerticalAnchors;
        Assert(anchors != null && anchors.Length == nodes.Length, "vertical plan carries no anchors");

        for (int i = 1; i < plan.Levels.Length; i++)
        {
            if (plan.Levels[i] == plan.Levels[i - 1]) continue;
            int high = plan.Levels[i] > plan.Levels[i - 1] ? i : i - 1;
            int anchor = anchors[high];
            Assert(anchor >= 0, $"height step at {i} leaves the higher node unmoved");
            Assert(plan.Levels[anchor] < plan.Levels[high], "a node was moved above a node that is not lower");
            Assert(anchors[anchor] < 0, "anchor chain was not flattened");
        }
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
