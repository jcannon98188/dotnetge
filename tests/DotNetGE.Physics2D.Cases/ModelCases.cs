using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Physics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>
/// The world against naive reference models (ADR 0020): a brute-force scan over the shapes for ray casts and overlap queries, the exact float recurrence for a body
/// in free flight, a measured swing and a measured collision for the mass properties of compound bodies, and energy for a resting stack. Random inputs come from
/// <see cref="CaseSeed.Use"/>.
/// </summary>
public static class ModelCases
{
    private const float Dt = 1f / 60f;

    /// <summary>
    /// A body with no contacts follows the per-substep recurrence of Box2D's integrator exactly (gravity scaled, damped, rotation integrated and renormalised each
    /// substep, then position and rotation applied once per step); the Case evaluates that recurrence with the same single-precision operations.
    /// </summary>
    [Case(Name = "model-ballistic-integration")]
    public static void Ballistic()
    {
        var settings = PhysicsSettings2D.Default();
        var world = new PhysicsWorld2D(in settings, useSimd: true);
        var body = Body2D.Dynamic();
        body.LinearVelocity = new Vector2(6f, 10f);
        body.AngularVelocity = 2f;
        body.GravityScale = 0.7f;
        body.LinearDamping = 0.3f;
        body.AngularDamping = 0.2f;
        var pose = Pose2D.At(new Vector2(0f, 50f));
        var id = world.CreateBody(in body, in pose, 0, false);
        var shape = Collider2D.Box(0.5f, 0.5f);
        world.CreateShape(id, in shape, 0);

        var substeps = settings.SubStepCount;
        var h = Dt / substeps;
        var linearDamping = 1f / (1f + (h * body.LinearDamping));
        var angularDamping = 1f / (1f + (h * body.AngularDamping));
        float px = pose.Position.X, py = pose.Position.Y, c = pose.Cos, s = pose.Sin;
        float vx = body.LinearVelocity.X, vy = body.LinearVelocity.Y, w = body.AngularVelocity;
        var positionTolerance = Tolerances.GetF("ballistic-position-m");
        var velocityTolerance = Tolerances.GetF("step-velocity-ms");
        var rotationTolerance = Tolerances.GetF("step-rotation");
        for (var step = 1; step <= 90; step++)
        {
            float dpx = 0f, dpy = 0f, dc = 1f, ds = 0f;
            for (var k = 0; k < substeps; k++)
            {
                vx = (h * body.GravityScale * settings.Gravity.X) + (linearDamping * vx);
                vy = (h * body.GravityScale * settings.Gravity.Y) + (linearDamping * vy);
                w = angularDamping * w;
                Integrate(ref dc, ref ds, h * w);
                dpx += h * vx;
                dpy += h * vy;
            }

            px += dpx;
            py += dpy;
            var nc = (dc * c) - (ds * s);
            var ns = (ds * c) + (dc * s);
            Normalize(ref nc, ref ns);
            c = nc;
            s = ns;

            world.Step(Dt);
            world.GetBodyState(id, out var actualPose, out var actualBody);
            var where = "ballistic step " + step;
            StepCompare.Near(where, "position.X", px, actualPose.Position.X, positionTolerance);
            StepCompare.Near(where, "position.Y", py, actualPose.Position.Y, positionTolerance);
            StepCompare.Near(where, "cos", c, actualPose.Cos, rotationTolerance);
            StepCompare.Near(where, "sin", s, actualPose.Sin, rotationTolerance);
            StepCompare.Near(where, "velocity.X", vx, actualBody.LinearVelocity.X, velocityTolerance);
            StepCompare.Near(where, "velocity.Y", vy, actualBody.LinearVelocity.Y, velocityTolerance);
            StepCompare.Near(where, "angular velocity", w, actualBody.AngularVelocity, Tolerances.GetF("step-angular-velocity-rads"));
        }
    }

    /// <summary>A resting stack of ten restitution-0 boxes on the ground never gains energy: kinetic plus potential energy does not rise from one step to the next.</summary>
    [Case(Name = "model-energy-of-a-resting-stack-never-rises")]
    public static void StackEnergy()
    {
        var settings = PhysicsSettings2D.Default();
        var world = new PhysicsWorld2D(in settings, useSimd: true);
        var ground = Body2D.Static();
        var groundId = world.CreateBody(in ground, Pose2D.At(new Vector2(0f, -1f)), 0, false);
        var groundShape = Collider2D.Box(20f, 1f);
        groundShape.Material = new PhysicsMaterial(0.6f, 0f);
        world.CreateShape(groundId, in groundShape, 0);

        const int count = 10;
        var ids = new int[count];
        for (var i = 0; i < count; i++)
        {
            var body = Body2D.Dynamic();
            var id = world.CreateBody(in body, Pose2D.At(new Vector2(0f, 0.5f + i)), 1 + i, false);
            var shape = Collider2D.Box(0.5f, 0.5f);
            shape.Material = new PhysicsMaterial(0.6f, 0f);
            world.CreateShape(id, in shape, 1 + i);
            ids[i] = id;
        }

        // A 1 by 1 box of density 1 has mass 1 and rotational inertia (1 + 1) / 12 about its centre.
        const float mass = 1f;
        const float inertia = 2f / 12f;
        var gravity = -settings.Gravity.Y;
        var tolerance = Tolerances.GetF("energy-increase-j");
        var previous = Energy();
        for (var step = 1; step <= 180; step++)
        {
            world.Step(Dt);
            var energy = Energy();
            if (energy > previous + tolerance)
            {
                Assert.Fail("Stack energy rose at step " + step + " from " + previous.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + " to " + energy.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                    + " J (more than the allowed " + tolerance.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + " J).");
            }

            previous = energy;
        }

        // The stack stood: the top box is still near the top.
        world.GetBodyState(ids[count - 1], out var top, out _);
        Assert.Near(count - 0.5f, top.Position.Y, 0.2f, "The resting stack still stands (top box height).");

        float Energy()
        {
            var sum = 0f;
            foreach (var id in ids)
            {
                world.GetBodyState(id, out var pose, out var body);
                sum += (0.5f * mass * body.LinearVelocity.LengthSquared()) + (0.5f * inertia * body.AngularVelocity * body.AngularVelocity) + (mass * gravity * pose.Position.Y);
            }

            return sum;
        }
    }

    /// <summary>
    /// Mass of a compound body through momentum: a 1 kg box slides into a compound of a circle and a box (zero gravity, restitution 1, no friction, contact on the line
    /// through the centre of mass), and momentum conservation gives the compound's mass from the two final velocities. It must equal the sum of the shape masses.
    /// </summary>
    [Case(Name = "model-compound-mass-by-collision")]
    public static void CompoundMassByCollision()
    {
        var settings = PhysicsSettings2D.Default();
        settings.Gravity = Vector2.Zero;
        var world = new PhysicsWorld2D(in settings, useSimd: true);
        var elastic = new PhysicsMaterial(0f, 1f);

        var probe = Body2D.Dynamic();
        probe.LinearVelocity = new Vector2(5f, 0f);
        probe.Flags |= BodyFlags.DisableSleep;
        var probeId = world.CreateBody(in probe, Pose2D.At(new Vector2(-3f, 0f)), 0, false);
        var probeShape = Collider2D.Box(0.5f, 0.5f);
        probeShape.Material = elastic;
        world.CreateShape(probeId, in probeShape, 0);
        const float probeMass = 1f;

        var target = Body2D.Dynamic();
        target.Flags |= BodyFlags.DisableSleep;
        var targetId = world.CreateBody(in target, Pose2D.At(Vector2.Zero), 1, false);
        var circle = Collider2D.Circle(new Vector2(-1f, 0f), 0.5f, density: 2f);
        circle.Material = elastic;
        var box = Collider2D.Box(0.5f, 0.25f, new Vector2(1f, 0f), 0f, density: 3f);
        box.Material = elastic;
        world.CreateShape(targetId, in circle, 1);
        world.CreateShape(targetId, in box, 2);
        var expected = (2f * MathF.PI * 0.5f * 0.5f) + (3f * 1.0f * 0.5f);

        for (var step = 0; step < 45; step++)
        {
            world.Step(Dt);
        }

        world.GetBodyState(probeId, out _, out var probeAfter);
        world.GetBodyState(targetId, out _, out var targetAfter);
        Assert.True(targetAfter.LinearVelocity.X > 0.5f, "The probe hit the compound and pushed it (compound velocity " + targetAfter.LinearVelocity.X.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ").");
        Assert.True(probeAfter.LinearVelocity.X < 5f, "The probe lost momentum to the compound.");
        var measured = probeMass * (5f - probeAfter.LinearVelocity.X) / targetAfter.LinearVelocity.X;
        Assert.Near(expected, measured, expected * Tolerances.GetF("mass-proxy-relative"), "Compound mass seen through momentum exchange (expected the sum of the shape masses).");
    }

    /// <summary>
    /// Centre of mass and rotational inertia of a compound body through a swing: a compound of a box and a circle hangs from a revolute joint at a pivot; its small-swing
    /// period is <c>2 pi sqrt(I / (m g d))</c> with the inertia about the pivot from the parallel-axis theorem and the sum of the shape masses.
    /// </summary>
    [Case(Name = "model-compound-inertia-by-pendulum-period")]
    public static void CompoundInertiaByPendulum()
    {
        var settings = PhysicsSettings2D.Default();
        var world = new PhysicsWorld2D(in settings, useSimd: true);
        var ground = Body2D.Static();
        var groundId = world.CreateBody(in ground, Pose2D.At(Vector2.Zero), 0, false);

        const float amplitude = 0.1f;
        var pendulum = Body2D.Dynamic();
        pendulum.Flags |= BodyFlags.DisableSleep;
        var pendulumId = world.CreateBody(in pendulum, Pose2D.At(new Vector2(0f, 10f), amplitude), 1, false);
        var box = Collider2D.Box(0.25f, 1f, new Vector2(0f, -1.5f), 0f, density: 1f);
        var circle = Collider2D.Circle(new Vector2(0f, -3.5f), 0.5f, density: 2f);
        world.CreateShape(pendulumId, in box, 1);
        world.CreateShape(pendulumId, in circle, 2);
        var joint = new Joint2D { Kind = JointKind2D.Revolute, LocalAnchorA = new Vector2(0f, 10f), LocalAnchorB = Vector2.Zero };
        world.CreateJoint(in joint, groundId, pendulumId, 0);

        // The reference: masses and inertias of the two shapes about their own centres, moved to the pivot by the parallel-axis theorem.
        var m1 = 1.0 * (0.5 * 2.0);
        var i1 = m1 * ((0.5 * 0.5) + (2.0 * 2.0)) / 12.0;
        var m2 = 2.0 * Math.PI * 0.5 * 0.5;
        var i2 = 0.5 * m2 * 0.5 * 0.5;
        var mass = m1 + m2;
        var d = ((m1 * 1.5) + (m2 * 3.5)) / mass;
        var inertia = i1 + (m1 * 1.5 * 1.5) + i2 + (m2 * 3.5 * 3.5);
        var g = -settings.Gravity.Y;
        var expected = 2.0 * Math.PI * Math.Sqrt(inertia / (mass * g * d)) * (1.0 + (amplitude * amplitude / 16.0));

        var crossings = new List<double>();
        var previousAngle = Angle(world, pendulumId);
        for (var step = 1; step <= 1000; step++)
        {
            world.Step(Dt);
            var angle = Angle(world, pendulumId);
            if ((previousAngle < 0f) != (angle < 0f))
            {
                crossings.Add(((step - 1) + (previousAngle / (previousAngle - angle))) * Dt);
            }

            previousAngle = angle;
        }

        Assert.True(crossings.Count >= 6, "The pendulum swung through zero at least six times (" + crossings.Count + ").");
        var measured = 2.0 * (crossings[^1] - crossings[0]) / (crossings.Count - 1);
        Assert.Near(expected, measured, expected * Tolerances.Get("pendulum-period-relative"), "The period of the compound pendulum (parallel-axis theorem over the shape masses).");
    }

    /// <summary>Ray casts against a random scene of static circles and boxes (with some sensors, which rays skip): closest and all hits equal a scan over the shapes with the per-shape ray casts.</summary>
    [Case(Name = "model-raycast-against-brute-force")]
    public static void RayCastBruteForce()
    {
        var random = new SeededRandom(CaseSeed.Use());
        var models = new List<ShapeModel>();
        var world = ModelScene.Build(ref random, count: 16, sensors: 3, models);
        var tolerance = Tolerances.GetF("raycast-fraction");
        var everything = new CollisionFilter(ulong.MaxValue, ulong.MaxValue);
        var hits = new QueryHit2D[64];
        var expected = new List<(float Fraction, int Shape)>();
        var hitRays = 0;
        for (var ray = 0; ray < 80; ray++)
        {
            var origin = new Vector2(-25f, ModelScene.Range(ref random, -12f, 12f));
            var target = new Vector2(ModelScene.Range(ref random, -12f, 12f), ModelScene.Range(ref random, -12f, 12f));
            var translation = target - origin;
            expected.Clear();
            foreach (var m in models)
            {
                if (!m.Sensor && m.RayCast(origin, translation, out var fraction))
                {
                    expected.Add((fraction, m.ShapeId));
                }
            }

            expected.Sort(static (a, b) => a.Fraction.CompareTo(b.Fraction));
            var where = "ray " + ray + " from (" + origin.X + ", " + origin.Y + ") by (" + translation.X + ", " + translation.Y + ")";

            var any = world.RayCastClosest(origin, translation, everything, out var closest);
            Assert.Equal(expected.Count > 0, any, where + ": whether the ray hit anything.");
            if (any)
            {
                hitRays++;
                Assert.Near(expected[0].Fraction, closest.Fraction, tolerance, where + ": closest fraction.");
                if (expected.Count == 1 || expected[1].Fraction - expected[0].Fraction > 1e-3f)
                {
                    Assert.Equal(expected[0].Shape, closest.ShapeId, where + ": closest shape.");
                }
            }

            var count = world.RayCastAll(origin, translation, everything, hits);
            Assert.Equal(expected.Count, count, where + ": number of hits along the ray.");
            for (var i = 0; i < count; i++)
            {
                Assert.Near(expected[i].Fraction, hits[i].Fraction, tolerance, where + ": fraction of hit " + i + ".");
                var separated = (i == 0 || expected[i].Fraction - expected[i - 1].Fraction > 1e-3f) && (i == count - 1 || expected[i + 1].Fraction - expected[i].Fraction > 1e-3f);
                if (separated)
                {
                    Assert.Equal(expected[i].Shape, hits[i].ShapeId, where + ": shape of hit " + i + ".");
                }
            }
        }

        Assert.True(hitRays >= 20, "The random scene gave the rays something to hit (" + hitRays + " of 80 rays hit).");
    }

    /// <summary>Box overlap queries against a scan: shapes clearly overlapping the box are reported, shapes clearly apart are not, in shape id order.</summary>
    [Case(Name = "model-overlap-box-against-brute-force")]
    public static void OverlapBoxBruteForce()
    {
        var random = new SeededRandom(CaseSeed.Use());
        var models = new List<ShapeModel>();
        var world = ModelScene.Build(ref random, count: 24, sensors: 0, models);
        var everything = new CollisionFilter(ulong.MaxValue, ulong.MaxValue);
        var hits = new QueryHit2D[64];
        var reported = 0;
        for (var query = 0; query < 60; query++)
        {
            var centre = new Vector2(ModelScene.Range(ref random, -10f, 10f), ModelScene.Range(ref random, -10f, 10f));
            var half = new Vector2(ModelScene.Range(ref random, 0.3f, 3f), ModelScene.Range(ref random, 0.3f, 3f));
            var count = world.OverlapBox(centre - half, centre + half, everything, hits);
            CheckOverlap("box query " + query, models, hits, count, m => m.GapToBox(centre, half));
            reported += count;
        }

        Assert.True(reported >= 20, "The random queries found shapes to report (" + reported + ").");
    }

    /// <summary>Shape overlap queries with a random circle against a scan: shapes clearly overlapping the circle are reported, shapes clearly apart are not, in shape id order.</summary>
    [Case(Name = "model-overlap-shape-against-brute-force")]
    public static void OverlapShapeBruteForce()
    {
        var random = new SeededRandom(CaseSeed.Use());
        var models = new List<ShapeModel>();
        var world = ModelScene.Build(ref random, count: 24, sensors: 0, models);
        var everything = new CollisionFilter(ulong.MaxValue, ulong.MaxValue);
        var hits = new QueryHit2D[64];
        var reported = 0;
        for (var query = 0; query < 60; query++)
        {
            var centre = new Vector2(ModelScene.Range(ref random, -10f, 10f), ModelScene.Range(ref random, -10f, 10f));
            var radius = ModelScene.Range(ref random, 0.2f, 2f);
            var shape = Collider2D.Circle(Vector2.Zero, radius);
            var pose = Pose2D.At(centre, ModelScene.Range(ref random, -3f, 3f));
            var count = world.OverlapShape(in shape, in pose, everything, hits);
            CheckOverlap("circle query " + query, models, hits, count, m => m.GapToCircle(centre, radius));
            reported += count;
        }

        Assert.True(reported >= 20, "The random queries found shapes to report (" + reported + ").");
    }

    /// <summary>Shapes whose gap to the query is clearly negative must be reported, shapes whose gap is clearly positive must not; in between (fat boxes, slop) either is fine.</summary>
    private static void CheckOverlap(string where, List<ShapeModel> models, QueryHit2D[] hits, int count, Func<ShapeModel, float> gap)
    {
        const float definitelyInside = -0.02f;
        const float definitelyApart = 0.15f;
        var reported = new HashSet<int>();
        var previous = -1;
        for (var i = 0; i < count; i++)
        {
            Assert.True(hits[i].ShapeId > previous, where + ": hits are in ascending shape id order (" + previous + " then " + hits[i].ShapeId + ").");
            previous = hits[i].ShapeId;
            reported.Add(hits[i].ShapeId);
        }

        foreach (var m in models)
        {
            var g = gap(m);
            if (g < definitelyInside)
            {
                Assert.True(reported.Contains(m.ShapeId), where + ": shape " + m.ShapeId + " overlaps (gap " + g + ") but was not reported.");
            }
            else if (g > definitelyApart)
            {
                Assert.False(reported.Contains(m.ShapeId), where + ": shape " + m.ShapeId + " is apart (gap " + g + ") but was reported.");
            }
        }
    }

    private static float Angle(PhysicsWorld2D world, int body)
    {
        world.GetBodyState(body, out var pose, out _);
        return MathF.Atan2(pose.Sin, pose.Cos);
    }

    private static void Integrate(ref float c, ref float s, float deltaAngle)
    {
        var nc = c - (deltaAngle * s);
        var ns = s + (deltaAngle * c);
        Normalize(ref nc, ref ns);
        c = nc;
        s = ns;
    }

    private static void Normalize(ref float c, ref float s)
    {
        var mag = MathF.Sqrt((s * s) + (c * c));
        var inv = mag > 0f ? 1f / mag : 0f;
        c *= inv;
        s *= inv;
    }
}

/// <summary>One shape of a random scene, with a brute-force ray cast and the gap to a box or a circle.</summary>
internal sealed class ShapeModel
{
    public bool IsCircle;

    public float Radius;

    public float HalfWidth;

    public float HalfHeight;

    public Vector2 Position;

    public float Cos;

    public float Sin;

    public bool Sensor;

    public int ShapeId;

    /// <summary>Ray cast with the collision layer's per-shape functions in the shape's local space.</summary>
    public bool RayCast(Vector2 origin, Vector2 translation, out float fraction)
    {
        var o = ToLocal(origin - Position);
        var t = ToLocal(translation);
        var input = new RayCastInput { Origin = new Vec2(o.X, o.Y), Translation = new Vec2(t.X, t.Y), MaxFraction = 1f };
        CastOutput output;
        if (IsCircle)
        {
            var circle = new Circle { Center = default, Radius = Radius };
            output = GeometryFunctions.RayCastCircle(in input, in circle);
        }
        else
        {
            var polygon = GeometryFunctions.MakeBox(HalfWidth, HalfHeight);
            output = GeometryFunctions.RayCastPolygon(in input, in polygon);
        }

        fraction = output.Fraction;
        return output.Hit;
    }

    /// <summary>The signed gap between this shape and an axis-aligned box: negative when they overlap (by the smallest separating-axis depth), positive when apart (a lower bound on the distance).</summary>
    public float GapToBox(Vector2 centre, Vector2 half)
    {
        if (IsCircle)
        {
            var d = Vector2.Abs(Position - centre) - half;
            var outside = new Vector2(MathF.Max(d.X, 0f), MathF.Max(d.Y, 0f)).Length();
            var inside = MathF.Min(MathF.Max(d.X, d.Y), 0f);
            return outside + inside - Radius;
        }

        var u = new Vector2(Cos, Sin);
        var v = new Vector2(-Sin, Cos);
        var best = float.NegativeInfinity;
        foreach (var axis in new[] { new Vector2(1f, 0f), new Vector2(0f, 1f), u, v })
        {
            var boxRadius = (HalfWidth * MathF.Abs(Vector2.Dot(u, axis))) + (HalfHeight * MathF.Abs(Vector2.Dot(v, axis)));
            var aabbRadius = (half.X * MathF.Abs(axis.X)) + (half.Y * MathF.Abs(axis.Y));
            var separation = MathF.Abs(Vector2.Dot(Position - centre, axis)) - boxRadius - aabbRadius;
            best = MathF.Max(best, separation);
        }

        return best;
    }

    /// <summary>The signed gap between this shape and a circle.</summary>
    public float GapToCircle(Vector2 centre, float radius)
    {
        if (IsCircle)
        {
            return (Position - centre).Length() - Radius - radius;
        }

        var local = ToLocal(centre - Position);
        var d = Vector2.Abs(local) - new Vector2(HalfWidth, HalfHeight);
        var outside = new Vector2(MathF.Max(d.X, 0f), MathF.Max(d.Y, 0f)).Length();
        var inside = MathF.Min(MathF.Max(d.X, d.Y), 0f);
        return outside + inside - radius;
    }

    private Vector2 ToLocal(Vector2 v) => new((Cos * v.X) + (Sin * v.Y), (-Sin * v.X) + (Cos * v.Y));
}

/// <summary>Builds random static scenes of circles and boxes, one shape per body.</summary>
internal static class ModelScene
{
    public static float Range(ref SeededRandom random, float low, float high) => low + ((float)random.NextDouble() * (high - low));

    public static PhysicsWorld2D Build(ref SeededRandom random, int count, int sensors, List<ShapeModel> models)
    {
        var settings = PhysicsSettings2D.Default();
        settings.Gravity = Vector2.Zero;
        var world = new PhysicsWorld2D(in settings, useSimd: true);
        for (var i = 0; i < count; i++)
        {
            var circle = random.NextInt(2) == 0;
            var position = new Vector2(Range(ref random, -9f, 9f), Range(ref random, -9f, 9f));
            var angle = Range(ref random, -3f, 3f);
            var pose = Pose2D.At(position, angle);
            var model = new ShapeModel { IsCircle = circle, Position = position, Cos = pose.Cos, Sin = pose.Sin, Sensor = i >= count - sensors };
            Collider2D shape;
            if (circle)
            {
                model.Radius = Range(ref random, 0.3f, 1.5f);
                shape = Collider2D.Circle(Vector2.Zero, model.Radius);
            }
            else
            {
                model.HalfWidth = Range(ref random, 0.3f, 1.5f);
                model.HalfHeight = Range(ref random, 0.3f, 1.5f);
                shape = Collider2D.Box(model.HalfWidth, model.HalfHeight);
            }

            if (model.Sensor)
            {
                shape.Flags = ColliderFlags.Sensor;
            }

            var body = Body2D.Static();
            var bodyId = world.CreateBody(in body, in pose, i, false);
            model.ShapeId = world.CreateShape(bodyId, in shape, i);
            models.Add(model);
        }

        world.Step(1f / 60f);
        return world;
    }
}
