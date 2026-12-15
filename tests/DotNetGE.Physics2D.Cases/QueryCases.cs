using System;
using System.Numerics;
using DotNetGE.Physics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>
/// Queries on a small static scene whose answers can be checked by hand. All four shapes sit on their own static body, gravity is off:
/// shape 0 the Ball, a circle of radius 1 at (3, 3); shape 1 the Crate, a box of half extents (1, 1) at (8, 3) in category 2; shape 2 the Zone, a Sensor box of half
/// extents (1, 1) at (0, 6); shape 3 the Floor, a box of half extents (20, 0.5) centred at (0, -0.5) so that its top is at y = 0.
/// </summary>
public static class QueryCases
{
    private static readonly CollisionFilter Everything = new(ulong.MaxValue, ulong.MaxValue);

    [Case(Name = "query-raycast-closest")]
    public static void RayCastClosest()
    {
        var world = Scene();
        var tolerance = Tolerances.GetF("raycast-fraction");

        Assert.True(world.RayCastClosest(new Vector2(-5f, 3f), new Vector2(20f, 0f), Everything, out var hit), "A ray along y = 3 hits.");
        Assert.Equal(0, hit.ShapeId, "The Ball is the first shape along y = 3.");
        Assert.Near(0.35f, hit.Fraction, tolerance, "Ball hit fraction ((2 - -5) / 20).");
        Assert.Near(-1f, hit.Normal.X, tolerance, "Ball hit normal X.");
        Assert.Near(0f, hit.Normal.Y, tolerance, "Ball hit normal Y.");
        Assert.Near(2f, hit.Point.X, 0.001f, "Ball hit point X.");
        Assert.Near(3f, hit.Point.Y, 0.001f, "Ball hit point Y.");
        Assert.Equal(1000L, hit.UserData, "The hit carries the shape's user data.");

        Assert.True(world.RayCastClosest(new Vector2(8f, 10f), new Vector2(0f, -20f), Everything, out hit), "A ray straight down at x = 8 hits.");
        Assert.Equal(1, hit.ShapeId, "The Crate is the first shape below (8, 10).");
        Assert.Near(0.3f, hit.Fraction, tolerance, "Crate hit fraction ((10 - 4) / 20).");
        Assert.Near(1f, hit.Normal.Y, tolerance, "Crate hit normal points up.");

        Assert.False(world.RayCastClosest(new Vector2(-5f, 6f), new Vector2(20f, 0f), Everything, out _), "A ray through the Zone (a Sensor) and nothing else hits nothing.");
        Assert.False(world.RayCastClosest(new Vector2(-5f, 30f), new Vector2(20f, 0f), Everything, out _), "A ray above everything hits nothing.");
        Assert.False(world.RayCastClosest(new Vector2(-5f, 3f), new Vector2(2f, 0f), Everything, out _), "A ray that stops short of the Ball hits nothing.");
    }

    [Case(Name = "query-raycast-all")]
    public static void RayCastAll()
    {
        var world = Scene();
        var tolerance = Tolerances.GetF("raycast-fraction");
        var hits = new QueryHit2D[8];

        var count = world.RayCastAll(new Vector2(-5f, 3f), new Vector2(20f, 0f), Everything, hits);
        Assert.Equal(2, count, "Along y = 3 the ray crosses the Ball and the Crate.");
        Assert.Equal(0, hits[0].ShapeId, "Nearest first: the Ball.");
        Assert.Near(0.35f, hits[0].Fraction, tolerance, "Ball fraction.");
        Assert.Equal(1, hits[1].ShapeId, "Then the Crate.");
        Assert.Near(0.6f, hits[1].Fraction, tolerance, "Crate fraction ((7 - -5) / 20).");

        count = world.RayCastAll(new Vector2(8f, 10f), new Vector2(0f, -20f), Everything, hits);
        Assert.Equal(2, count, "Straight down at x = 8 the ray crosses the Crate and the Floor.");
        Assert.Equal(1, hits[0].ShapeId, "The Crate first.");
        Assert.Near(0.3f, hits[0].Fraction, tolerance, "Crate top fraction.");
        Assert.Equal(3, hits[1].ShapeId, "Then the Floor.");
        Assert.Near(0.5f, hits[1].Fraction, tolerance, "Floor top fraction (10 / 20).");

        Assert.Equal(0, world.RayCastAll(new Vector2(-5f, 6f), new Vector2(20f, 0f), Everything, hits), "Sensors are skipped.");

        var one = new QueryHit2D[1];
        Assert.Equal(1, world.RayCastAll(new Vector2(-5f, 3f), new Vector2(20f, 0f), Everything, one), "A buffer of one receives one hit.");
    }

    [Case(Name = "query-filter-selects-shapes")]
    public static void QueryFilter()
    {
        var world = Scene();
        var hits = new QueryHit2D[8];
        var ray = (Origin: new Vector2(-5f, 3f), Translation: new Vector2(20f, 0f));

        Assert.False(world.RayCastClosest(ray.Origin, ray.Translation, new CollisionFilter(ulong.MaxValue, 0UL), out _), "A query that accepts no category hits nothing.");
        Assert.Equal(0, world.RayCastAll(ray.Origin, ray.Translation, new CollisionFilter(ulong.MaxValue, 0UL), hits), "A query mask of 0 reports nothing.");

        // The Crate is in category 2 only: a query whose mask is 1 does not see it.
        var onlyOne = new CollisionFilter(ulong.MaxValue, 1UL);
        Assert.Equal(1, world.RayCastAll(ray.Origin, ray.Translation, onlyOne, hits), "A query mask of 1 sees the Ball but not the Crate.");
        Assert.Equal(0, hits[0].ShapeId, "The one hit is the Ball.");

        // A query that is itself only in category 4 is not seen by shapes whose mask lacks it; the shapes here accept everything, so it sees both.
        Assert.Equal(2, world.RayCastAll(ray.Origin, ray.Translation, new CollisionFilter(4UL, ulong.MaxValue), hits), "Every shape's mask accepts category 4.");
        Assert.Equal(1, world.OverlapBox(new Vector2(0f, 2f), new Vector2(9f, 4f), onlyOne, hits), "The overlap box over the Ball and Crate with mask 1 reports the Ball only.");
    }

    [Case(Name = "query-overlap-box")]
    public static void OverlapBox()
    {
        var world = Scene();
        var hits = new QueryHit2D[8];

        Assert.Equal(1, world.OverlapBox(new Vector2(2.5f, 2.5f), new Vector2(3.5f, 3.5f), Everything, hits), "A small box inside the Ball overlaps only the Ball.");
        Assert.Equal(0, hits[0].ShapeId, "The Ball.");

        var count = world.OverlapBox(new Vector2(0f, 2f), new Vector2(9f, 4f), Everything, hits);
        Assert.Equal(2, count, "A box over the Ball and the Crate reports both.");
        Assert.Equal(0, hits[0].ShapeId, "In shape id order: the Ball.");
        Assert.Equal(1, hits[1].ShapeId, "Then the Crate.");

        Assert.Equal(0, world.OverlapBox(new Vector2(4.5f, 8f), new Vector2(6f, 9f), Everything, hits), "An empty region reports nothing.");

        // The corner of the Ball's bounding box is outside the circle: the geometry decides, not the fat box.
        Assert.Equal(0, world.OverlapBox(new Vector2(3.9f, 3.9f), new Vector2(4.5f, 4.5f), Everything, hits), "A box in the corner of the Ball's bounding box misses the circle.");
    }

    [Case(Name = "query-overlap-shape")]
    public static void OverlapShape()
    {
        var world = Scene();
        var hits = new QueryHit2D[8];

        var circle = Collider2D.Circle(Vector2.Zero, 0.5f);
        var pose = Pose2D.At(new Vector2(7.5f, 3f));
        Assert.Equal(1, world.OverlapShape(in circle, in pose, Everything, hits), "A circle at (7.5, 3) overlaps the Crate only.");
        Assert.Equal(1, hits[0].ShapeId, "The Crate.");

        var wide = Collider2D.Box(5.5f, 0.25f);
        var widePose = Pose2D.At(new Vector2(5.5f, 3f));
        var count = world.OverlapShape(in wide, in widePose, Everything, hits);
        Assert.Equal(2, count, "A long thin box from x = 0 to x = 11 along y = 3 overlaps the Ball and the Crate.");
        Assert.Equal(0, hits[0].ShapeId, "In shape id order: the Ball.");
        Assert.Equal(1, hits[1].ShapeId, "Then the Crate.");

        var apart = Pose2D.At(new Vector2(5.5f, 8f));
        Assert.Equal(0, world.OverlapShape(in circle, in apart, Everything, hits), "A circle in an empty region overlaps nothing.");
    }

    [Case(Name = "query-cast-shape")]
    public static void CastShape()
    {
        var world = Scene();
        var tolerance = Tolerances.GetF("query-cast-tolerance");

        var circle = Collider2D.Circle(Vector2.Zero, 0.25f);
        var from = Pose2D.At(new Vector2(-5f, 3f));
        Assert.True(world.CastShape(in circle, in from, new Vector2(20f, 0f), Everything, out var hit), "A circle swept along y = 3 hits.");
        Assert.Equal(0, hit.ShapeId, "The Ball.");
        Assert.Near(0.3375f, hit.Fraction, tolerance, "The circle of radius 0.25 touches the Ball (surface at x = 2) when its centre reaches 1.75: (1.75 - -5) / 20.");
        Assert.Near(-1f, hit.Normal.X, tolerance, "Hit normal X.");
        Assert.Near(0f, hit.Normal.Y, tolerance, "Hit normal Y.");

        var above = Pose2D.At(new Vector2(-5f, 30f));
        Assert.False(world.CastShape(in circle, in above, new Vector2(20f, 0f), Everything, out _), "A sweep above everything hits nothing.");

        var box = Collider2D.Box(0.25f, 0.25f);
        var down = Pose2D.At(new Vector2(8f, 9f));
        Assert.True(world.CastShape(in box, in down, new Vector2(0f, -9f), Everything, out hit), "A box swept down at x = 8 hits.");
        Assert.Equal(1, hit.ShapeId, "The Crate.");
        Assert.Near((9f - 0.25f - 4f) / 9f, hit.Fraction, tolerance, "The box's bottom (0.25 below its centre) reaches the Crate's top at y = 4.");
    }

    [Case(Name = "query-cast-mover")]
    public static void CastMover()
    {
        var world = Scene();
        var tolerance = Tolerances.GetF("query-cast-tolerance");

        var fraction = world.CastMover(new Vector2(-5f, 2.5f), new Vector2(-5f, 3.5f), 0.25f, new Vector2(20f, 0f), Everything);
        Assert.Near(0.3375f, fraction, tolerance, "A vertical capsule of radius 0.25 pushed along +x stops where it touches the Ball (as the circle does).");

        fraction = world.CastMover(new Vector2(0f, 1.5f), new Vector2(0f, 2f), 0.25f, new Vector2(0f, -3f), Everything);
        Assert.Near((1.25f + 0.005f) / 3f, fraction, tolerance, "Dropped onto the Floor the capsule's lowest point (1.25) travels 1.25 of the 3, plus one linear slop (0.005) because b2World_CastMover lets the capsule encroach.");

        fraction = world.CastMover(new Vector2(0f, 1.5f), new Vector2(0f, 2f), 0.25f, new Vector2(0f, 3f), Everything);
        Assert.Equal(1f, fraction, "Moving up into the Zone (a Sensor) is not blocked.");

        fraction = world.CastMover(new Vector2(-5f, 2.5f), new Vector2(-5f, 3.5f), 0.25f, new Vector2(20f, 0f), new CollisionFilter(ulong.MaxValue, 0UL));
        Assert.Equal(1f, fraction, "A filter that accepts nothing never blocks.");
    }

    [Case(Name = "query-collide-mover")]
    public static void CollideMover()
    {
        var world = Scene();
        var planes = new MoverPlane2D[8];

        var count = world.CollideMover(new Vector2(0f, 0.3f), new Vector2(0f, 0.8f), 0.5f, Everything, planes);
        Assert.Equal(1, count, "A capsule sunk 0.2 into the Floor collides with the Floor alone.");
        Assert.Equal(3, planes[0].ShapeId, "The Floor.");
        Assert.Near(0f, planes[0].Normal.X, Tolerances.GetF("manifold-normal"), "Plane normal X.");
        Assert.Near(1f, planes[0].Normal.Y, Tolerances.GetF("manifold-normal"), "Plane normal points up out of the Floor.");
        Assert.Near(0.2f, MathF.Abs(planes[0].Separation), Tolerances.GetF("manifold-position-m"), "The plane is 0.2 from the capsule's core (the sign convention is the engine's own).");
        Assert.Equal(1003L, planes[0].UserData, "The plane carries the shape's user data.");

        Assert.Equal(0, world.CollideMover(new Vector2(0f, 2f), new Vector2(0f, 2.5f), 0.5f, Everything, planes), "A capsule clear of everything collides with nothing.");
        Assert.Equal(0, world.CollideMover(new Vector2(0f, 0.3f), new Vector2(0f, 0.8f), 0.5f, new CollisionFilter(ulong.MaxValue, 0UL), planes), "A filter that accepts nothing yields no planes.");
    }

    private static PhysicsWorld2D Scene()
    {
        var settings = PhysicsSettings2D.Default();
        settings.Gravity = Vector2.Zero;
        var world = new PhysicsWorld2D(in settings, useSimd: true);

        AddShape(world, new Vector2(3f, 3f), Collider2D.Circle(Vector2.Zero, 1f), 0);
        var crate = Collider2D.Box(1f, 1f);
        crate.Filter = new CollisionFilter(2UL, ulong.MaxValue);
        AddShape(world, new Vector2(8f, 3f), crate, 1);
        var zone = Collider2D.Box(1f, 1f);
        zone.Flags = ColliderFlags.Sensor;
        AddShape(world, new Vector2(0f, 6f), zone, 2);
        AddShape(world, new Vector2(0f, -0.5f), Collider2D.Box(20f, 0.5f), 3);
        world.Step(1f / 60f);
        return world;
    }

    private static void AddShape(PhysicsWorld2D world, Vector2 position, Collider2D shape, int index)
    {
        var body = Body2D.Static();
        var pose = Pose2D.At(position);
        var bodyId = world.CreateBody(in body, in pose, 100 + index, false);
        Assert.Equal(index, bodyId, "Body ids are creation indices.");
        Assert.Equal(index, world.CreateShape(bodyId, in shape, 1000 + index), "Shape ids are creation indices.");
    }
}
