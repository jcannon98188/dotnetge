// Jolt Physics oracle harness for DotNetGE.Physics3D (ADR 0019, ADR 0020).
//
// Runs fixed scenarios through Jolt (v5.3.0, CROSS_PLATFORM_DETERMINISTIC) and writes the
// inputs it used and Jolt's outputs as plain text, one file per group, under the output
// directory given as argv[1]:
//
//   shapes.txt    mass properties and local bounds per shape
//   collide.txt   CollideShape between shape pairs (deepest hit)
//   rays.txt      closest ray cast hits
//   steps.txt     stepped scenes (state of every named body at the sampled steps)
//
// Every line is "<tag> <number> <number> ..." with floats printed as %.9g (round-trippable).
// The matching scenario definitions live in tests/DotNetGE.Physics3D.Cases (JoltScenes.cs); both
// sides must be edited together, and the recordings must be regenerated afterwards.

#include <Jolt/Jolt.h>
#include <Jolt/RegisterTypes.h>
#include <Jolt/Core/Factory.h>
#include <Jolt/Core/TempAllocator.h>
#include <Jolt/Core/JobSystemSingleThreaded.h>
#include <Jolt/Physics/PhysicsSettings.h>
#include <Jolt/Physics/PhysicsSystem.h>
#include <Jolt/Physics/Collision/Shape/BoxShape.h>
#include <Jolt/Physics/Collision/Shape/SphereShape.h>
#include <Jolt/Physics/Collision/Shape/CapsuleShape.h>
#include <Jolt/Physics/Collision/Shape/ConvexHullShape.h>
#include <Jolt/Physics/Collision/Shape/MeshShape.h>
#include <Jolt/Physics/Collision/RayCast.h>
#include <Jolt/Physics/Collision/CastResult.h>
#include <Jolt/Physics/Collision/CollideShape.h>
#include <Jolt/Physics/Collision/CollisionDispatch.h>
#include <Jolt/Physics/Collision/CollisionCollectorImpl.h>
#include <Jolt/Physics/Collision/NarrowPhaseQuery.h>
#include <Jolt/Physics/Body/BodyCreationSettings.h>
#include <Jolt/Physics/Body/BodyLock.h>
#include <Jolt/Physics/Constraints/HingeConstraint.h>
#include <Jolt/Physics/Constraints/PointConstraint.h>
#include <Jolt/Physics/Constraints/DistanceConstraint.h>
#include <Jolt/Physics/Constraints/FixedConstraint.h>
#include <Jolt/Physics/Constraints/SliderConstraint.h>

#include <cstdio>
#include <cstdlib>
#include <cstdarg>
#include <string>
#include <vector>

using namespace JPH;
using namespace JPH::literals;

namespace Layers
{
	static constexpr ObjectLayer NON_MOVING = 0;
	static constexpr ObjectLayer MOVING = 1;
	static constexpr ObjectLayer NUM_LAYERS = 2;
}

namespace BroadPhaseLayers
{
	static constexpr BroadPhaseLayer NON_MOVING(0);
	static constexpr BroadPhaseLayer MOVING(1);
	static constexpr uint NUM_LAYERS(2);
}

class ObjectLayerPairFilterImpl : public ObjectLayerPairFilter
{
public:
	virtual bool ShouldCollide(ObjectLayer a, ObjectLayer b) const override
	{
		if (a == Layers::NON_MOVING) return b == Layers::MOVING;
		return true;
	}
};

class BPLayerInterfaceImpl final : public BroadPhaseLayerInterface
{
public:
	virtual uint GetNumBroadPhaseLayers() const override { return BroadPhaseLayers::NUM_LAYERS; }
	virtual BroadPhaseLayer GetBroadPhaseLayer(ObjectLayer l) const override
	{
		return l == Layers::NON_MOVING ? BroadPhaseLayers::NON_MOVING : BroadPhaseLayers::MOVING;
	}
#if defined(JPH_EXTERNAL_PROFILE) || defined(JPH_PROFILE_ENABLED)
	virtual const char *GetBroadPhaseLayerName(BroadPhaseLayer) const override { return "L"; }
#endif
};

class ObjectVsBroadPhaseLayerFilterImpl : public ObjectVsBroadPhaseLayerFilter
{
public:
	virtual bool ShouldCollide(ObjectLayer l1, BroadPhaseLayer l2) const override
	{
		if (l1 == Layers::NON_MOVING) return l2 == BroadPhaseLayers::MOVING;
		return true;
	}
};

static FILE *gOut = nullptr;

static void Line(const char *tag, const std::vector<float> &v)
{
	fprintf(gOut, "%s", tag);
	for (float f : v) fprintf(gOut, " %.9g", (double)f);
	fprintf(gOut, "\n");
}

static void OpenOut(const std::string &dir, const char *name)
{
	if (gOut) fclose(gOut);
	std::string p = dir + "/" + name;
	gOut = fopen(p.c_str(), "wb");
	if (!gOut) { fprintf(stderr, "cannot open %s\n", p.c_str()); exit(2); }
}

static Ref<Shape> Make(ShapeSettings::ShapeResult r)
{
	if (r.HasError()) { fprintf(stderr, "shape error: %s\n", r.GetError().c_str()); exit(3); }
	return r.Get();
}

// ---------------------------------------------------------------------------------------------
// Shapes (mass properties and bounds)

static void ShapeLine(const char *tag, const Shape *s, float density)
{
	MassProperties mp = s->GetMassProperties();
	Vec3 com = s->GetCenterOfMass();
	AABox b = s->GetLocalBounds();
	// mp.mMass is for density 1000; scale to the requested density.
	float mass = mp.mMass * (density / 1000.0f);
	float k = density / 1000.0f;
	Line(tag, { mass, mp.mInertia(0, 0) * k, mp.mInertia(1, 1) * k, mp.mInertia(2, 2) * k,
		mp.mInertia(0, 1) * k, mp.mInertia(0, 2) * k, mp.mInertia(1, 2) * k,
		com.GetX(), com.GetY(), com.GetZ(),
		b.mMin.GetX(), b.mMin.GetY(), b.mMin.GetZ(), b.mMax.GetX(), b.mMax.GetY(), b.mMax.GetZ(),
		s->GetInnerRadius() });
}

static Array<Vec3> WedgePoints()
{
	Array<Vec3> p;
	p.push_back(Vec3(-1.0f, 0.0f, -0.5f)); p.push_back(Vec3(1.0f, 0.0f, -0.5f));
	p.push_back(Vec3(1.0f, 0.0f, 0.5f)); p.push_back(Vec3(-1.0f, 0.0f, 0.5f));
	p.push_back(Vec3(-0.5f, 1.0f, -0.25f)); p.push_back(Vec3(0.5f, 1.0f, -0.25f));
	p.push_back(Vec3(0.5f, 1.0f, 0.25f)); p.push_back(Vec3(-0.5f, 1.0f, 0.25f));
	return p;
}

static Array<Vec3> CubePoints(float h)
{
	Array<Vec3> p;
	for (int i = 0; i < 8; ++i)
		p.push_back(Vec3((i & 1) ? h : -h, (i & 2) ? h : -h, (i & 4) ? h : -h));
	return p;
}

static Ref<Shape> BoxA() { return Make(BoxShapeSettings(Vec3(0.5f, 0.25f, 0.75f)).Create()); }
static Ref<Shape> SphereA() { return Make(SphereShapeSettings(0.5f).Create()); }
static Ref<Shape> CapsuleA() { return Make(CapsuleShapeSettings(0.5f, 0.25f).Create()); }
static Ref<Shape> HullA() { return Make(ConvexHullShapeSettings(WedgePoints(), 0.0f).Create()); }

static void DumpShapes()
{
	ShapeLine("box", BoxA(), 1000.0f);
	ShapeLine("sphere", SphereA(), 1000.0f);
	ShapeLine("capsule", CapsuleA(), 1000.0f);
	ShapeLine("hull", HullA(), 1000.0f);
	ShapeLine("box-d250", BoxA(), 250.0f);
}

// ---------------------------------------------------------------------------------------------
// Collide

struct CollideCase
{
	const char *tag;
	Ref<Shape> a, b;
	Vec3 pa, pb;
	Quat ra, rb;
};

static void DumpCollide()
{
	Quat id = Quat::sIdentity();
	Quat rz45 = Quat::sRotation(Vec3::sAxisZ(), 0.25f * JPH_PI);
	Quat ry30 = Quat::sRotation(Vec3::sAxisY(), 30.0f * JPH_PI / 180.0f);
	Quat rx90 = Quat::sRotation(Vec3::sAxisX(), 0.5f * JPH_PI);
	Quat rz90 = Quat::sRotation(Vec3::sAxisZ(), 0.5f * JPH_PI);
	Ref<Shape> unitBox = Make(BoxShapeSettings(Vec3(0.5f, 0.5f, 0.5f)).Create());
	Ref<Shape> bigBox = Make(BoxShapeSettings(Vec3(5.0f, 0.5f, 5.0f)).Create());
	Ref<Shape> cube = Make(ConvexHullShapeSettings(CubePoints(0.5f), 0.0f).Create());

	std::vector<CollideCase> cases = {
		{ "sphere-sphere", SphereA(), SphereA(), Vec3(0, 0, 0), Vec3(0.8f, 0.3f, -0.2f), id, id },
		{ "sphere-box", SphereA(), unitBox, Vec3(0, 0.9f, 0), Vec3(0, 0, 0), id, id },
		{ "sphere-box-edge", SphereA(), unitBox, Vec3(0.8f, 0.8f, 0.1f), Vec3(0, 0, 0), id, id },
		{ "box-box-face", unitBox, unitBox, Vec3(0, 0.9f, 0), Vec3(0, 0, 0), id, id },
		{ "box-box-rotated", unitBox, unitBox, Vec3(0.1f, 0.93f, 0.2f), Vec3(0, 0, 0), ry30, id },
		{ "box-box-overlap", unitBox, unitBox, Vec3(0.1f, 0.85f, 0.2f), Vec3(0, 0, 0), ry30, id },
		{ "box-box-edge", unitBox, unitBox, Vec3(0.0f, 1.15f, 0.0f), Vec3(0, 0, 0), rz45, ry30 },
		{ "capsule-box", CapsuleA(), bigBox, Vec3(0.3f, 0.6f, 0), Vec3(0, 0, 0), rz90, id },
		{ "capsule-capsule", CapsuleA(), CapsuleA(), Vec3(0, 0, 0), Vec3(0.3f, 0.2f, 0), id, rx90 },
		{ "capsule-sphere", CapsuleA(), SphereA(), Vec3(0, 0, 0), Vec3(0.5f, 0.2f, 0.1f), id, id },
		{ "hull-box", HullA(), unitBox, Vec3(0.1f, 0.75f, 0), Vec3(0, 1.3f, 0.1f), id, id },
		{ "hull-hull", cube, cube, Vec3(0.2f, 0.9f, 0.1f), Vec3(0, 0, 0), ry30, id },
	};

	for (auto &c : cases)
	{
		CollideShapeSettings settings;
		settings.mCollectFacesMode = ECollectFacesMode::NoFaces;
		AllHitCollisionCollector<CollideShapeCollector> collector;
		RMat44 t1 = RMat44::sRotationTranslation(c.ra, RVec3(c.pa));
		RMat44 t2 = RMat44::sRotationTranslation(c.rb, RVec3(c.pb));
		// Transforms are of the center of mass: add the center-of-mass offset like Body::GetCenterOfMassTransform does.
		Mat44 com1 = Mat44::sRotationTranslation(c.ra, c.pa + c.ra * c.a->GetCenterOfMass());
		Mat44 com2 = Mat44::sRotationTranslation(c.rb, c.pb + c.rb * c.b->GetCenterOfMass());
		CollisionDispatch::sCollideShapeVsShape(c.a, c.b, Vec3::sReplicate(1.0f), Vec3::sReplicate(1.0f), com1, com2,
			SubShapeIDCreator(), SubShapeIDCreator(), settings, collector);
		(void)t1; (void)t2;
		if (collector.mHits.empty()) { Line(c.tag, { 0 }); continue; }
		const CollideShapeResult *best = &collector.mHits[0];
		for (auto &h : collector.mHits) if (h.mPenetrationDepth > best->mPenetrationDepth) best = &h;
		Vec3 n = best->mPenetrationAxis.Normalized();
		Line(c.tag, { 1.0f, best->mPenetrationDepth, n.GetX(), n.GetY(), n.GetZ(),
			best->mContactPointOn1.GetX(), best->mContactPointOn1.GetY(), best->mContactPointOn1.GetZ(),
			best->mContactPointOn2.GetX(), best->mContactPointOn2.GetY(), best->mContactPointOn2.GetZ() });
	}
}

// ---------------------------------------------------------------------------------------------
// Ray casts

static void DumpRays()
{
	TempAllocatorImpl tempAllocator(10 * 1024 * 1024);
	JobSystemSingleThreaded jobSystem(cMaxPhysicsJobs);
	BPLayerInterfaceImpl bpl;
	ObjectVsBroadPhaseLayerFilterImpl ovb;
	ObjectLayerPairFilterImpl olp;
	PhysicsSystem ps;
	ps.Init(64, 0, 64, 64, bpl, ovb, olp);
	BodyInterface &bi = ps.GetBodyInterface();

	struct R { const char *tag; Ref<Shape> shape; Vec3 pos; Quat rot; Vec3 origin; Vec3 dir; };
	Quat id = Quat::sIdentity();
	Quat ry30 = Quat::sRotation(Vec3::sAxisY(), 30.0f * JPH_PI / 180.0f);
	std::vector<R> rays = {
		{ "sphere", SphereA(), Vec3(1, 2, 3), id, Vec3(1, 2, 8), Vec3(0, 0, -10) },
		{ "sphere-off", SphereA(), Vec3(0, 0, 0), id, Vec3(-5, 0.25f, 0), Vec3(10, 0, 0) },
		{ "box", BoxA(), Vec3(0, 0, 0), id, Vec3(-5, 0.1f, 0.2f), Vec3(10, 0, 0) },
		{ "box-rot", BoxA(), Vec3(1, 0, 0), ry30, Vec3(-5, 0.1f, 0.2f), Vec3(12, 0, 0) },
		{ "capsule-side", CapsuleA(), Vec3(0, 0, 0), id, Vec3(-5, 0.2f, 0), Vec3(10, 0, 0) },
		{ "capsule-cap", CapsuleA(), Vec3(0, 0, 0), id, Vec3(0.1f, 5, 0.05f), Vec3(0, -10, 0) },
		{ "hull", HullA(), Vec3(0, 0, 0), id, Vec3(0.2f, 5, 0.1f), Vec3(0, -10, 0) },
		{ "hull-side", HullA(), Vec3(0, 0, 0), id, Vec3(5, 0.5f, 0.1f), Vec3(-10, 0, 0) },
		{ "miss", SphereA(), Vec3(0, 0, 0), id, Vec3(-5, 2, 0), Vec3(10, 0, 0) },
	};
	for (auto &r : rays)
	{
		BodyCreationSettings s(r.shape, RVec3(r.pos), r.rot, EMotionType::Static, Layers::NON_MOVING);
		BodyID bid = bi.CreateAndAddBody(s, EActivation::DontActivate);
		ps.OptimizeBroadPhase();
		RRayCast ray(RVec3(r.origin), r.dir);
		RayCastResult hit;
		if (ps.GetNarrowPhaseQuery().CastRay(ray, hit))
		{
			Vec3 p = ray.GetPointOnRay(hit.mFraction);
			BodyLockRead lock(ps.GetBodyLockInterface(), hit.mBodyID);
			Vec3 n = lock.GetBody().GetWorldSpaceSurfaceNormal(hit.mSubShapeID2, RVec3(p));
			Line(r.tag, { 1.0f, hit.mFraction, n.GetX(), n.GetY(), n.GetZ() });
		}
		else
			Line(r.tag, { 0.0f });
		bi.RemoveBody(bid);
		bi.DestroyBody(bid);
	}
}

// ---------------------------------------------------------------------------------------------
// Stepped scenes

struct Scene
{
	TempAllocatorImpl tempAllocator { 32 * 1024 * 1024 };
	JobSystemSingleThreaded jobSystem { cMaxPhysicsJobs };
	BPLayerInterfaceImpl bpl;
	ObjectVsBroadPhaseLayerFilterImpl ovb;
	ObjectLayerPairFilterImpl olp;
	PhysicsSystem ps;
	std::vector<std::pair<std::string, BodyID>> named;

	Scene()
	{
		ps.Init(1024, 0, 4096, 4096, bpl, ovb, olp);
	}

	BodyInterface &BI() { return ps.GetBodyInterface(); }

	BodyID Add(const char *name, BodyCreationSettings &s, EActivation act = EActivation::Activate)
	{
		BodyID id = BI().CreateAndAddBody(s, act);
		named.push_back({ name, id });
		return id;
	}

	BodyID Floor(float friction)
	{
		BodyCreationSettings s(Make(BoxShapeSettings(Vec3(50.0f, 0.5f, 50.0f)).Create()), RVec3(0, -0.5f, 0), Quat::sIdentity(), EMotionType::Static, Layers::NON_MOVING);
		s.mFriction = friction;
		s.mRestitution = 0.0f;
		return Add("floor", s, EActivation::DontActivate);
	}

	void Emit(const char *scene, int step)
	{
		for (auto &n : named)
		{
			if (n.first == "floor") continue;
			RVec3 p; Quat q;
			BI().GetPositionAndRotation(n.second, p, q);
			Vec3 v = BI().GetLinearVelocity(n.second);
			Vec3 w = BI().GetAngularVelocity(n.second);
			char tag[256];
			snprintf(tag, sizeof(tag), "%s %d %s", scene, step, n.first.c_str());
			Line(tag, { (float)p.GetX(), (float)p.GetY(), (float)p.GetZ(), q.GetX(), q.GetY(), q.GetZ(), q.GetW(),
				v.GetX(), v.GetY(), v.GetZ(), w.GetX(), w.GetY(), w.GetZ(), BI().IsActive(n.second) ? 1.0f : 0.0f });
		}
	}
};

static Body &B(Scene &sc, BodyID id) { return *sc.ps.GetBodyLockInterfaceNoLock().TryGetBody(id); }

static const float kDt = 1.0f / 60.0f;

static BodyCreationSettings DynBox(Vec3 half, RVec3 pos, float friction, float restitution = 0.0f, Quat rot = Quat::sIdentity())
{
	BodyCreationSettings s(Make(BoxShapeSettings(half).Create()), pos, rot, EMotionType::Dynamic, Layers::MOVING);
	s.mFriction = friction;
	s.mRestitution = restitution;
	return s;
}

template <class F>
static void Run(const char *name, Scene &sc, int steps, F sampleAt, void (*pre)(Scene &, int) = nullptr)
{
	sc.ps.OptimizeBroadPhase();
	for (int i = 1; i <= steps; ++i)
	{
		if (pre) pre(sc, i);
		sc.ps.Update(kDt, 1, &sc.tempAllocator, &sc.jobSystem);
		if (sampleAt(i)) sc.Emit(name, i);
	}
}

static bool Every(int i, int k) { return i % k == 0; }

static void KinematicPre(Scene &sc, int step)
{
	// kinematic box starts at x=-3 and moves 2 m/s
	BodyID k = sc.named[1].second;
	float x = -3.0f + 2.0f * kDt * (float)step;
	sc.BI().MoveKinematic(k, RVec3(x, 0.5f, 0), Quat::sIdentity(), kDt);
}

static void DumpSteps()
{
	{ // free-fall
		Scene sc;
		BodyCreationSettings s(Make(SphereShapeSettings(0.5f).Create()), RVec3(0, 10, 0), Quat::sIdentity(), EMotionType::Dynamic, Layers::MOVING);
		s.mLinearVelocity = Vec3(1, 0, 2);
		sc.Add("ball", s);
		Run("free-fall", sc, 60, [](int i) { return i == 1 || i == 15 || i == 30 || i == 60; });
	}
	{ // bounce
		Scene sc; sc.Floor(0.5f);
		BodyCreationSettings s(Make(SphereShapeSettings(0.5f).Create()), RVec3(0, 2, 0), Quat::sIdentity(), EMotionType::Dynamic, Layers::MOVING);
		s.mRestitution = 0.8f; s.mFriction = 0.5f;
		sc.Add("ball", s);
		Run("bounce", sc, 150, [](int i) { return Every(i, 5); });
	}
	{ // rest-box (also sleeping)
		Scene sc; sc.Floor(0.5f);
		BodyCreationSettings s = DynBox(Vec3(0.5f, 0.5f, 0.5f), RVec3(0, 0.6f, 0), 0.5f);
		sc.Add("box", s);
		Run("rest-box", sc, 150, [](int i) { return Every(i, 10); });
	}
	{ // slide
		Scene sc; sc.Floor(0.5f);
		BodyCreationSettings s = DynBox(Vec3(0.5f, 0.5f, 0.5f), RVec3(0, 0.5f, 0), 0.5f);
		s.mLinearVelocity = Vec3(5, 0, 0);
		sc.Add("box", s);
		Run("slide", sc, 120, [](int i) { return Every(i, 10); });
	}
	{ // stack3
		Scene sc; sc.Floor(0.5f);
		for (int i = 0; i < 3; ++i)
		{
			BodyCreationSettings s = DynBox(Vec3(0.5f, 0.5f, 0.5f), RVec3(0, 0.5f + (float)i, 0), 0.5f);
			char nm[16]; snprintf(nm, sizeof(nm), "box%d", i);
			sc.Add(nm, s);
		}
		Run("stack3", sc, 180, [](int i) { return Every(i, 20); });
	}
	{ // tumble
		Scene sc;
		BodyCreationSettings s = DynBox(Vec3(0.2f, 0.5f, 0.9f), RVec3(0, 0, 0), 0.5f);
		s.mGravityFactor = 0.0f;
		s.mAngularVelocity = Vec3(1.5f, 8.0f, 0.5f);
		sc.Add("box", s);
		Run("tumble", sc, 120, [](int i) { return Every(i, 20); });
	}
	{ // hinge pendulum
		Scene sc;
		BodyCreationSettings s = DynBox(Vec3(0.5f, 0.1f, 0.1f), RVec3(1, 5, 0), 0.5f);
		BodyID b = sc.Add("arm", s);
		HingeConstraintSettings hs;
		hs.mSpace = EConstraintSpace::WorldSpace;
		hs.mPoint1 = hs.mPoint2 = RVec3(0, 5, 0);
		hs.mHingeAxis1 = hs.mHingeAxis2 = Vec3::sAxisZ();
		hs.mNormalAxis1 = hs.mNormalAxis2 = Vec3::sAxisX();
		sc.ps.AddConstraint(hs.Create(Body::sFixedToWorld, B(sc, b)));
		Run("hinge", sc, 120, [](int i) { return Every(i, 10); });
	}
	{ // ball (point constraint)
		Scene sc;
		BodyCreationSettings s(Make(SphereShapeSettings(0.25f).Create()), RVec3(2, 5, 0), Quat::sIdentity(), EMotionType::Dynamic, Layers::MOVING);
		s.mLinearVelocity = Vec3(0, 0, 3);
		BodyID b = sc.Add("ball", s);
		PointConstraintSettings ps2;
		ps2.mSpace = EConstraintSpace::WorldSpace;
		ps2.mPoint1 = ps2.mPoint2 = RVec3(0, 5, 0);
		sc.ps.AddConstraint(ps2.Create(Body::sFixedToWorld, B(sc, b)));
		Run("ball", sc, 120, [](int i) { return Every(i, 10); });
	}
	{ // distance
		Scene sc;
		BodyCreationSettings s(Make(SphereShapeSettings(0.25f).Create()), RVec3(0, 3, 0), Quat::sIdentity(), EMotionType::Dynamic, Layers::MOVING);
		s.mLinearVelocity = Vec3(3, 0, 0);
		BodyID b = sc.Add("ball", s);
		DistanceConstraintSettings ds;
		ds.mSpace = EConstraintSpace::WorldSpace;
		ds.mPoint1 = RVec3(0, 5, 0);
		ds.mPoint2 = RVec3(0, 3, 0);
		sc.ps.AddConstraint(ds.Create(Body::sFixedToWorld, B(sc, b)));
		Run("distance", sc, 120, [](int i) { return Every(i, 10); });
	}
	{ // slider with limits
		Scene sc;
		BodyCreationSettings s = DynBox(Vec3(0.5f, 0.5f, 0.5f), RVec3(0, 5, 0), 0.5f);
		BodyID b = sc.Add("box", s);
		SliderConstraintSettings ss;
		ss.mSpace = EConstraintSpace::WorldSpace;
		ss.mAutoDetectPoint = true;
		ss.SetSliderAxis(Vec3(0.70710678f, -0.70710678f, 0).Normalized());
		ss.mLimitsMin = -1.0f;
		ss.mLimitsMax = 2.0f;
		sc.ps.AddConstraint(ss.Create(Body::sFixedToWorld, B(sc, b)));
		Run("slider", sc, 120, [](int i) { return Every(i, 10); });
	}
	{ // fixed: composite pendulum, B welded to A, A hinged to world
		Scene sc;
		BodyCreationSettings sa = DynBox(Vec3(0.5f, 0.1f, 0.1f), RVec3(1, 5, 0), 0.5f);
		BodyCreationSettings sb = DynBox(Vec3(0.5f, 0.1f, 0.1f), RVec3(2, 5, 0), 0.5f);
		BodyID a = sc.Add("a", sa);
		BodyID b = sc.Add("b", sb);
		HingeConstraintSettings hs;
		hs.mSpace = EConstraintSpace::WorldSpace;
		hs.mPoint1 = hs.mPoint2 = RVec3(0, 5, 0);
		hs.mHingeAxis1 = hs.mHingeAxis2 = Vec3::sAxisZ();
		hs.mNormalAxis1 = hs.mNormalAxis2 = Vec3::sAxisX();
		sc.ps.AddConstraint(hs.Create(Body::sFixedToWorld, B(sc, a)));
		FixedConstraintSettings fs;
		fs.mSpace = EConstraintSpace::WorldSpace;
		fs.mAutoDetectPoint = true;
		sc.ps.AddConstraint(fs.Create(B(sc, a), B(sc, b)));
		Run("fixed", sc, 120, [](int i) { return Every(i, 10); });
	}
	{ // kinematic pusher
		Scene sc; sc.Floor(0.5f);
		BodyCreationSettings k(Make(BoxShapeSettings(Vec3(0.5f, 0.5f, 0.5f)).Create()), RVec3(-3, 0.5f, 0), Quat::sIdentity(), EMotionType::Kinematic, Layers::MOVING);
		k.mFriction = 0.5f;
		BodyCreationSettings d = DynBox(Vec3(0.5f, 0.5f, 0.5f), RVec3(-1.5f, 0.5f, 0), 0.5f);
		// named[0] is the floor, named[1] the kinematic body.
		sc.Add("kin", k);
		sc.Add("dyn", d);
		Run("kinematic", sc, 90, [](int i) { return Every(i, 10); }, KinematicPre);
	}
	{ // continuous (LinearCast) against a thin wall
		Scene sc;
		BodyCreationSettings wall(Make(BoxShapeSettings(Vec3(0.05f, 5.0f, 5.0f)).Create()), RVec3(0, 5, 0), Quat::sIdentity(), EMotionType::Static, Layers::NON_MOVING);
		sc.Add("floor", wall, EActivation::DontActivate);
		BodyCreationSettings s(Make(SphereShapeSettings(0.1f).Create()), RVec3(-10, 5, 0), Quat::sIdentity(), EMotionType::Dynamic, Layers::MOVING);
		s.mLinearVelocity = Vec3(400, 0, 0);
		s.mGravityFactor = 0.0f;
		s.mMotionQuality = EMotionQuality::LinearCast;
		sc.Add("ball", s);
		Run("ccd", sc, 30, [](int i) { return i <= 8 || i == 15 || i == 30; });
	}
	{ // capsule lying down on the floor
		Scene sc; sc.Floor(0.5f);
		BodyCreationSettings s(Make(CapsuleShapeSettings(0.5f, 0.25f).Create()), RVec3(0, 0.45f, 0),
			Quat::sRotation(Vec3::sAxisZ(), 0.5f * JPH_PI), EMotionType::Dynamic, Layers::MOVING);
		s.mFriction = 0.5f;
		sc.Add("capsule", s);
		Run("capsule-lie", sc, 120, [](int i) { return Every(i, 20); });
	}
	{ // convex hull (a cube) falling and rotated about y
		Scene sc; sc.Floor(0.5f);
		BodyCreationSettings s(Make(ConvexHullShapeSettings(CubePoints(0.5f), 0.0f).Create()), RVec3(0, 0.7f, 0),
			Quat::sRotation(Vec3::sAxisY(), 30.0f * JPH_PI / 180.0f), EMotionType::Dynamic, Layers::MOVING);
		s.mFriction = 0.5f;
		sc.Add("hull", s);
		Run("hull-rest", sc, 120, [](int i) { return Every(i, 20); });
	}
	{ // tilted box landing on its edge
		Scene sc; sc.Floor(0.5f);
		Quat q = Quat::sRotation(Vec3::sAxisZ(), 0.25f * JPH_PI) * Quat::sRotation(Vec3::sAxisX(), 0.2f);
		BodyCreationSettings s = DynBox(Vec3(0.5f, 0.5f, 0.5f), RVec3(0, 1.4f, 0), 0.5f, 0.0f, q);
		sc.Add("box", s);
		Run("tilt-box", sc, 150, [](int i) { return Every(i, 15); });
	}
}

int main(int argc, char **argv)
{
	if (argc < 2) { fprintf(stderr, "usage: dump_jolt <outdir>\n"); return 1; }
	std::string dir = argv[1];

	RegisterDefaultAllocator();
	Factory::sInstance = new Factory();
	RegisterTypes();

	OpenOut(dir, "shapes.txt"); DumpShapes();
	OpenOut(dir, "collide.txt"); DumpCollide();
	OpenOut(dir, "rays.txt"); DumpRays();
	OpenOut(dir, "steps.txt"); DumpSteps();
	fclose(gOut);

	UnregisterTypes();
	delete Factory::sInstance;
	Factory::sInstance = nullptr;
	return 0;
}
