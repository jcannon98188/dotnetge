// dump_step.c - the Box2D v3.1.1 step oracle harness of DotNetGE Physics2D (engine-v1-build/39). See README.md.
//
// Each scene is defined here as plain data (bodies, shapes, joints, settings), written out in full to a recording file, then created in a Box2D world,
// stepped, and the world's outputs (body states, awake flags, events, touching manifolds) are appended to the same file. The C# Cases parse that one
// file and need no random-number parity with this program.
//
// Usage: dump_step <output-directory> [scene-name...]     (no scene names: every scene; writes step-<scene>.txt)
//
// Recording format (UTF-8, LF line endings, one record per line, fields separated by single spaces, every float printed with %.9g so it round-trips):
//   #...                      comment
//   format 1
//   oracle <text>             free text: Box2D tag and commit
//   scene <name>
//   dt <float>                the time step, 1/60 as a float
//   steps <n>
//   settings <gx> <gy> <substeps> <restitutionThreshold> <maximumLinearSpeed> <contactHertz> <contactDampingRatio> <jointHertz> <jointDampingRatio>
//            <contactPushMaxVelocity> <enableSleep> <enableContinuous>        (the PhysicsSettings2D fields in declaration order, gravity as two floats)
//   samples <step>...         the steps whose body states are recorded
//   manifolds <step>...       the steps whose touching contacts are recorded
//   bodies <n>
//   body <type> <flags> <px> <py> <cos> <sin> <vx> <vy> <w> <linearDamping> <angularDamping> <gravityScale> <sleepThreshold>
//        type: 0 static, 1 kinematic, 2 dynamic. flags: BodyFlags bits (1 Awake, 2 DisableSleep, 4 FixedRotation, 8 Bullet, 16 ContactEvents, 32 SensorEvents,
//        64 AllowFastRotation, 128 Disabled). The pose is given as the cos and sin floats exactly as the engine passes them (b2Rot is built from them, never
//        recomputed). Box2D has no body-level event switch: the shape flags alone decide which events it reports, and
//        the harness derives the body's ContactEvents and SensorEvents bits from the flags of the body's shapes.
//   shapes <n>
//   shape <body> <kind> <flags> <count> <radius> <density> <friction> <restitution> <rollingResistance> <categories> <mask> <group> <npoints> <x y>...
//        kind: 0 circle (1 point: centre), 1 capsule (2 points), 2 polygon (count points, a point cloud: the harness runs b2ComputeHull then
//        b2MakePolygon(hull, radius)), 3 segment (2 points), 4 chain segment (4 points: ghost1, point1, point2, ghost2; the harness creates the links of one
//        chain through b2CreateChain, whose links have exactly these points). flags: ColliderFlags bits (1 Sensor, 2 ContactEvents, 4 SensorEvents).
//   joints <n>
//   joint <kind> <flags> <bodyA> <bodyB> <localAnchorA x y> <localAnchorB x y> <localAxisA x y> <referenceAngle> <length> <lower> <upper> <hertz> <dampingRatio>
//         <angularHertz> <angularDampingRatio> <motorSpeed> <maxMotorForce> <target x y> <maxForce> <linearOffset x y> <angularOffset> <maxTorque> <correctionFactor>
//        kind: 0 revolute, 1 prismatic, 2 distance, 3 weld, 4 mouse, 5 motor. flags: 1 Spring, 2 Limit, 4 MotorEnabled, 8 CollideConnected. The fields follow
//        Joint2D; each kind reads what Joint2D documents (revolute: lower and upper are angles, maxMotorForce is the torque; weld: hertz and dampingRatio are
//        the linear pair; mouse: bodyB is dragged; motor: bodyA is the frame). The joint constraint tuning of every joint is set to jointHertz and
//        jointDampingRatio of the settings.
//   -- outputs, in step order --
//   awake <step> <string of 0 and 1, one per body>           after every step
//   state <step>                                            then one line per body:
//   b <id> <px> <py> <cos> <sin> <vx> <vy> <w> <awake>
//   contacts <step> <count>                                  then one line per touching contact, sorted by (shapeA, shapeB):
//   c <shapeA> <shapeB> <pointCount> <nx> <ny> then per point: <x> <y> <separation> <normalImpulse>
//   event <step> <kind> <shapeA> <shapeB>                    kinds: cb contact begin, ce contact end, sb sensor begin (A = sensor, B = visitor),
//                                                            se sensor end; per step in this order, each in the order Box2D reports them
//   end

#include "box2d/box2d.h"

#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define ORACLE_TEXT "Box2D v3.1.1, tag v3.1.1, commit 8c661469c9507d3ad6fbd2fea3f1aa71669c2fe3, float"

enum { BT_STATIC = 0, BT_KINEMATIC = 1, BT_DYNAMIC = 2 };
enum
{
	BF_AWAKE = 1,
	BF_DISABLE_SLEEP = 2,
	BF_FIXED_ROTATION = 4,
	BF_BULLET = 8,
	BF_CONTACT_EVENTS = 16,
	BF_SENSOR_EVENTS = 32,
	BF_ALLOW_FAST_ROTATION = 64,
	BF_DISABLED = 128
};
enum { SK_CIRCLE = 0, SK_CAPSULE = 1, SK_POLYGON = 2, SK_SEGMENT = 3, SK_CHAIN = 4 };
enum { SF_SENSOR = 1, SF_CONTACT_EVENTS = 2, SF_SENSOR_EVENTS = 4 };
enum { JK_REVOLUTE = 0, JK_PRISMATIC = 1, JK_DISTANCE = 2, JK_WELD = 3, JK_MOUSE = 4, JK_MOTOR = 5 };
enum { JF_SPRING = 1, JF_LIMIT = 2, JF_MOTOR = 4, JF_COLLIDE = 8 };

#define MAX_BODIES 512
#define MAX_SHAPES 1024
#define MAX_JOINTS 64
#define MAX_CHAINS 16
#define MAX_SAMPLES 64
#define PI_F 3.14159265359f

typedef struct
{
	int type, flags;
	float px, py, c, s, vx, vy, w, linearDamping, angularDamping, gravityScale, sleepThreshold;
} SBody;

typedef struct
{
	int body, kind, flags, count;
	float radius, density, friction, restitution, rolling;
	uint64_t categories, mask;
	int group;
	int npoints;
	b2Vec2 points[8];
	int chain, link; // chain index and link index for chain segments, else -1
} SShape;

typedef struct
{
	int n, loop;
	b2Vec2 points[64];
} SChain;

typedef struct
{
	int kind, flags, bodyA, bodyB;
	b2Vec2 anchorA, anchorB, axisA;
	float referenceAngle, length, lower, upper, hertz, dampingRatio, angularHertz, angularDampingRatio, motorSpeed, maxMotorForce;
	b2Vec2 target;
	float maxForce;
	b2Vec2 linearOffset;
	float angularOffset, maxTorque, correctionFactor;
} SJoint;

typedef struct
{
	const char* name;
	float dt;
	int steps;
	float gx, gy;
	int substeps;
	float restitutionThreshold, maximumLinearSpeed, contactHertz, contactDampingRatio, jointHertz, jointDampingRatio, contactPush;
	int enableSleep, enableContinuous;
	int nsamples, samples[MAX_SAMPLES];
	int nmanifolds, manifolds[MAX_SAMPLES];
	int nbodies, nshapes, njoints, nchains;
	SBody bodies[MAX_BODIES];
	SShape shapes[MAX_SHAPES];
	SJoint joints[MAX_JOINTS];
	SChain chains[MAX_CHAINS];
} Scene;

static Scene G;

// ----------------------------------------------------------------------------------------------------------------------------------------------------
// Scene construction helpers
// ----------------------------------------------------------------------------------------------------------------------------------------------------

static void begin_scene( const char* name, int steps )
{
	memset( &G, 0, sizeof( G ) );
	G.name = name;
	G.dt = 0.016666668f;
	G.steps = steps;
	G.gx = 0.0f;
	G.gy = -10.0f;
	G.substeps = 4;
	G.restitutionThreshold = 1.0f;
	G.maximumLinearSpeed = 400.0f;
	G.contactHertz = 30.0f;
	G.contactDampingRatio = 10.0f;
	G.jointHertz = 60.0f;
	G.jointDampingRatio = 2.0f;
	G.contactPush = 3.0f;
	G.enableSleep = 1;
	G.enableContinuous = 1;
}

static void add_sample( int step )
{
	if ( step < 1 || step > G.steps )
	{
		return;
	}
	for ( int i = 0; i < G.nsamples; ++i )
	{
		if ( G.samples[i] == step )
		{
			return;
		}
	}
	G.samples[G.nsamples++] = step;
}

static void add_manifold_step( int step )
{
	if ( step < 1 || step > G.steps )
	{
		return;
	}
	for ( int i = 0; i < G.nmanifolds; ++i )
	{
		if ( G.manifolds[i] == step )
		{
			return;
		}
	}
	G.manifolds[G.nmanifolds++] = step;
}

static int cmp_int( const void* a, const void* b )
{
	int x = *(const int*)a, y = *(const int*)b;
	return ( x > y ) - ( x < y );
}

// The standard sample steps: 1, 2, 3, 5, 10, 20, 30, 45, 60, 90, 120 and the final step; manifolds at every one of them.
static void std_samples( void )
{
	static const int s[] = { 1, 2, 3, 5, 10, 20, 30, 45, 60, 90, 120 };
	for ( int i = 0; i < (int)( sizeof( s ) / sizeof( s[0] ) ); ++i )
	{
		add_sample( s[i] );
		add_manifold_step( s[i] );
	}
	add_sample( G.steps );
	add_manifold_step( G.steps );
}

static void finish_samples( void )
{
	// Box2D has no body-level event switch, only the shape ones; the body bits are derived from the shapes so that a recording reads the same
	// whether an engine gates events on the body, on the shape, or on both.
	for ( int i = 0; i < G.nshapes; ++i )
	{
		if ( G.shapes[i].flags & SF_CONTACT_EVENTS )
		{
			G.bodies[G.shapes[i].body].flags |= BF_CONTACT_EVENTS;
		}
		if ( G.shapes[i].flags & SF_SENSOR_EVENTS )
		{
			G.bodies[G.shapes[i].body].flags |= BF_SENSOR_EVENTS;
		}
	}
	qsort( G.samples, G.nsamples, sizeof( int ), cmp_int );
	qsort( G.manifolds, G.nmanifolds, sizeof( int ), cmp_int );
}

static int new_body( int type, float x, float y, float angle )
{
	SBody* b = &G.bodies[G.nbodies];
	b->type = type;
	b->flags = BF_AWAKE;
	b->px = x;
	b->py = y;
	b->c = cosf( angle );
	b->s = sinf( angle );
	b->gravityScale = 1.0f;
	b->sleepThreshold = 0.05f;
	return G.nbodies++;
}

static SBody* B( int id )
{
	return &G.bodies[id];
}

static int new_shape( int body, int kind, float density )
{
	SShape* s = &G.shapes[G.nshapes];
	s->body = body;
	s->kind = kind;
	s->density = density;
	s->friction = 0.6f;
	s->categories = 1;
	s->mask = UINT64_MAX;
	s->chain = -1;
	s->link = -1;
	return G.nshapes++;
}

static SShape* S( int id )
{
	return &G.shapes[id];
}

static int add_circle( int body, float cx, float cy, float radius, float density )
{
	int id = new_shape( body, SK_CIRCLE, density );
	SShape* s = S( id );
	s->radius = radius;
	s->npoints = 1;
	s->points[0] = (b2Vec2){ cx, cy };
	return id;
}

static int add_capsule( int body, float x1, float y1, float x2, float y2, float radius, float density )
{
	int id = new_shape( body, SK_CAPSULE, density );
	SShape* s = S( id );
	s->radius = radius;
	s->npoints = 2;
	s->points[0] = (b2Vec2){ x1, y1 };
	s->points[1] = (b2Vec2){ x2, y2 };
	return id;
}

static int add_segment( int body, float x1, float y1, float x2, float y2 )
{
	int id = new_shape( body, SK_SEGMENT, 0.0f );
	SShape* s = S( id );
	s->npoints = 2;
	s->points[0] = (b2Vec2){ x1, y1 };
	s->points[1] = (b2Vec2){ x2, y2 };
	return id;
}

static int add_polygon( int body, const b2Vec2* pts, int n, float radius, float density )
{
	int id = new_shape( body, SK_POLYGON, density );
	SShape* s = S( id );
	s->count = n;
	s->radius = radius;
	s->npoints = n;
	for ( int i = 0; i < n; ++i )
	{
		s->points[i] = pts[i];
	}
	return id;
}

// A box as the engine builds it (Collider2D.Box): the corners in the order (-hx,-hy) (hx,-hy) (hx,hy) (-hx,hy), rotated by angle and moved to centre.
static int add_box_at( int body, float hx, float hy, float cx, float cy, float angle, float radius, float density )
{
	float c = cosf( angle ), s = sinf( angle );
	b2Vec2 corners[4] = { { -hx, -hy }, { hx, -hy }, { hx, hy }, { -hx, hy } };
	b2Vec2 pts[4];
	for ( int i = 0; i < 4; ++i )
	{
		pts[i] = (b2Vec2){ c * corners[i].x - s * corners[i].y + cx, s * corners[i].x + c * corners[i].y + cy };
	}
	return add_polygon( body, pts, 4, radius, density );
}

static int add_box( int body, float hx, float hy, float density )
{
	return add_box_at( body, hx, hy, 0.0f, 0.0f, 0.0f, 0.0f, density );
}

// A chain through the points; adds one chain segment shape per link. Returns the id of the first link.
static int add_chain( int body, const b2Vec2* pts, int n, int loop, float friction, float restitution )
{
	int chain = G.nchains++;
	SChain* ch = &G.chains[chain];
	ch->n = n;
	ch->loop = loop;
	for ( int i = 0; i < n; ++i )
	{
		ch->points[i] = pts[i];
	}

	int links = loop ? n : n - 3;
	int first = G.nshapes;
	for ( int i = 0; i < links; ++i )
	{
		int id = new_shape( body, SK_CHAIN, 0.0f );
		SShape* s = S( id );
		s->npoints = 4;
		s->friction = friction;
		s->restitution = restitution;
		s->chain = chain;
		s->link = i;
		if ( loop )
		{
			s->points[0] = pts[( i + n - 1 ) % n];
			s->points[1] = pts[i];
			s->points[2] = pts[( i + 1 ) % n];
			s->points[3] = pts[( i + 2 ) % n];
		}
		else
		{
			s->points[0] = pts[i];
			s->points[1] = pts[i + 1];
			s->points[2] = pts[i + 2];
			s->points[3] = pts[i + 3];
		}
	}
	return first;
}

static SJoint* new_joint( int kind, int flags, int a, int b )
{
	SJoint* j = &G.joints[G.njoints++];
	memset( j, 0, sizeof( *j ) );
	j->kind = kind;
	j->flags = flags;
	j->bodyA = a;
	j->bodyB = b;
	j->axisA = (b2Vec2){ 1.0f, 0.0f };
	j->lower = 0.0f;
	j->upper = ( kind == JK_DISTANCE ) ? 100000.0f : 0.0f;
	return j;
}

static uint32_t s_rng = 1;

static void rng_seed( uint32_t seed )
{
	s_rng = seed;
}

static uint32_t rng_next( void )
{
	// xorshift32
	uint32_t x = s_rng;
	x ^= x << 13;
	x ^= x >> 17;
	x ^= x << 5;
	s_rng = x;
	return x;
}

static float rng_range( float lo, float hi )
{
	float t = (float)( rng_next() >> 8 ) * ( 1.0f / 16777216.0f );
	return lo + t * ( hi - lo );
}

static int add_ground( float halfWidth )
{
	int g = new_body( BT_STATIC, 0.0f, -0.5f, 0.0f );
	add_box( g, halfWidth, 0.5f, 1.0f );
	return g;
}

// ----------------------------------------------------------------------------------------------------------------------------------------------------
// Scenes
// ----------------------------------------------------------------------------------------------------------------------------------------------------

static void scene_falling_box( void )
{
	begin_scene( "falling-box", 150 );
	add_ground( 20.0f );
	int b = new_body( BT_DYNAMIC, 0.0f, 4.0f, 0.3f );
	add_box( b, 0.5f, 0.5f, 1.0f );
	std_samples();
	add_sample( 40 );
	add_manifold_step( 40 );
	add_sample( 50 );
	add_manifold_step( 50 );
}

static void scene_ball_bounce( void )
{
	begin_scene( "ball-bounce", 180 );
	int g = add_ground( 20.0f );
	int gs = G.nshapes - 1;
	B( g )->flags |= BF_CONTACT_EVENTS;
	S( gs )->flags |= SF_CONTACT_EVENTS;
	for ( int i = 0; i < 3; ++i )
	{
		int b = new_body( BT_DYNAMIC, -4.0f + 4.0f * i, 5.0f + 2.0f * i, 0.0f );
		B( b )->flags |= BF_CONTACT_EVENTS;
		int s = add_circle( b, 0.0f, 0.0f, 0.5f, 1.0f );
		S( s )->restitution = 0.8f - 0.2f * i;
		S( s )->flags |= SF_CONTACT_EVENTS;
	}
	std_samples();
	for ( int s = 36; s <= 120; s += 6 )
	{
		add_sample( s );
	}
	for ( int s = 36; s <= 120; s += 12 )
	{
		add_manifold_step( s );
	}
}

static void scene_stack( void )
{
	begin_scene( "stack", 120 );
	add_ground( 20.0f );
	for ( int i = 0; i < 10; ++i )
	{
		float x = ( i % 3 == 0 ) ? 0.02f : ( ( i % 3 == 1 ) ? -0.03f : 0.0f );
		int b = new_body( BT_DYNAMIC, x, 0.5f + 1.02f * i + 0.01f, 0.0f );
		add_box( b, 0.5f, 0.5f, 1.0f );
	}
	std_samples();
}

static void scene_pyramid( void )
{
	begin_scene( "pyramid", 120 );
	add_ground( 30.0f );
	const int rows = 6;
	for ( int i = 0; i < rows; ++i )
	{
		int n = rows - i;
		for ( int j = 0; j < n; ++j )
		{
			float x = ( j - 0.5f * ( n - 1 ) ) * 1.02f;
			float y = 0.5f + i * 1.01f + 0.005f;
			int b = new_body( BT_DYNAMIC, x, y, 0.0f );
			add_box( b, 0.5f, 0.5f, 1.0f );
		}
	}
	std_samples();
}

static void scene_rolling( void )
{
	begin_scene( "rolling", 180 );
	const float angle = -0.35f;
	int ramp = new_body( BT_STATIC, 0.0f, 0.0f, angle );
	int rs = add_box( ramp, 20.0f, 0.5f, 1.0f );
	S( rs )->friction = 0.8f;
	float t = tanf( 0.35f ), ic = 1.0f / cosf( 0.35f );
	// circle, rolling resistance
	{
		float x = -14.0f, r = 0.5f;
		int b = new_body( BT_DYNAMIC, x, -t * x + 0.5f * ic + r * ic + 0.02f, 0.0f );
		int s = add_circle( b, 0.0f, 0.0f, r, 1.0f );
		S( s )->friction = 0.7f;
		S( s )->rolling = 0.05f;
	}
	// circle, no rolling resistance
	{
		float x = -10.0f, r = 0.5f;
		int b = new_body( BT_DYNAMIC, x, -t * x + 0.5f * ic + r * ic + 0.02f, 0.0f );
		int s = add_circle( b, 0.0f, 0.0f, r, 1.0f );
		S( s )->friction = 0.7f;
	}
	// capsule along the ramp, rolling resistance
	{
		float x = -6.0f, r = 0.3f;
		int b = new_body( BT_DYNAMIC, x, -t * x + 0.5f * ic + r * ic + 0.02f, 0.0f );
		int s = add_capsule( b, -0.5f, 0.0f, 0.5f, 0.0f, r, 1.0f );
		S( s )->friction = 0.7f;
		S( s )->rolling = 0.03f;
	}
	// rounded polygon (a rounded box with a hull computed from a point cloud)
	{
		float x = -2.0f, r = 0.1f;
		int b = new_body( BT_DYNAMIC, x, -t * x + 0.5f * ic + 0.3f * ic + r * ic + 0.02f, angle );
		int s = add_box_at( b, 0.4f, 0.3f, 0.0f, 0.0f, 0.0f, r, 1.0f );
		S( s )->friction = 0.5f;
		S( s )->rolling = 0.02f;
	}
	// a pentagon cloud with interior points
	{
		float x = 2.0f;
		int b = new_body( BT_DYNAMIC, x, -t * x + 0.5f * ic + 0.6f * ic + 0.02f, angle );
		b2Vec2 pts[7] = { { 0.5f, 0.0f }, { 0.15f, 0.47f }, { -0.4f, 0.29f }, { -0.4f, -0.29f }, { 0.15f, -0.47f }, { 0.0f, 0.0f }, { 0.1f, 0.1f } };
		int s = add_polygon( b, pts, 7, 0.0f, 1.0f );
		S( s )->friction = 0.6f;
	}
	std_samples();
	add_sample( 150 );
	add_manifold_step( 150 );
}

static void scene_mixed_shapes( void )
{
	begin_scene( "mixed-shapes", 180 );
	add_ground( 16.0f );
	// walls and a shelf of static shapes: a segment shelf, a segment wall, a rotated box
	int walls = new_body( BT_STATIC, 0.0f, 0.0f, 0.0f );
	add_segment( walls, -9.0f, 0.0f, -9.0f, 14.0f );
	add_box_at( walls, 0.5f, 7.0f, 9.5f, 7.0f, 0.0f, 0.0f, 1.0f );
	add_segment( walls, -7.0f, 6.0f, -1.0f, 3.0f );
	int slab = new_body( BT_STATIC, 4.0f, 3.0f, -0.4f );
	add_box( slab, 2.0f, 0.2f, 1.0f );

	int b = new_body( BT_DYNAMIC, -6.0f, 9.0f, 0.2f );
	add_circle( b, 0.0f, 0.0f, 0.5f, 1.0f );
	b = new_body( BT_DYNAMIC, -4.0f, 11.0f, 0.4f );
	add_capsule( b, -0.5f, 0.0f, 0.5f, 0.0f, 0.3f, 1.0f );
	b = new_body( BT_DYNAMIC, -2.0f, 9.0f, 0.1f );
	add_box( b, 0.5f, 0.35f, 1.0f );
	b = new_body( BT_DYNAMIC, 0.0f, 12.0f, 0.0f );
	{
		b2Vec2 tri[3] = { { -0.5f, -0.3f }, { 0.6f, -0.3f }, { 0.0f, 0.6f } };
		add_polygon( b, tri, 3, 0.0f, 1.0f );
	}
	b = new_body( BT_DYNAMIC, 2.0f, 10.0f, 0.3f );
	{
		b2Vec2 pent[8];
		for ( int i = 0; i < 5; ++i )
		{
			float a = 2.0f * PI_F * i / 5.0f;
			pent[i] = (b2Vec2){ 0.55f * cosf( a ), 0.55f * sinf( a ) };
		}
		pent[5] = (b2Vec2){ 0.0f, 0.0f };
		pent[6] = (b2Vec2){ 0.1f, 0.2f };
		pent[7] = (b2Vec2){ -0.2f, 0.1f };
		add_polygon( b, pent, 8, 0.0f, 1.0f );
	}
	b = new_body( BT_DYNAMIC, 5.0f, 12.0f, -0.2f );
	add_box_at( b, 0.4f, 0.4f, 0.0f, 0.0f, 0.0f, 0.15f, 1.0f );
	// compound: a bar, a ball on its end and a capsule across the middle
	b = new_body( BT_DYNAMIC, 7.0f, 9.0f, 0.5f );
	add_box_at( b, 1.0f, 0.15f, 0.0f, 0.0f, 0.0f, 0.0f, 1.0f );
	add_circle( b, 0.9f, 0.0f, 0.35f, 2.0f );
	add_capsule( b, 0.0f, -0.4f, 0.0f, 0.4f, 0.1f, 0.5f );
	// a heavy box and a light box with differing materials
	b = new_body( BT_DYNAMIC, 1.0f, 16.0f, 0.7f );
	{
		int s = add_box( b, 0.6f, 0.6f, 5.0f );
		S( s )->friction = 0.2f;
		S( s )->restitution = 0.3f;
	}
	b = new_body( BT_DYNAMIC, -5.0f, 14.0f, 0.0f );
	{
		int s = add_circle( b, 0.0f, 0.0f, 0.3f, 0.2f );
		S( s )->restitution = 0.5f;
	}
	std_samples();
	add_sample( 150 );
	add_manifold_step( 150 );
}

static void scene_chain_ground( void )
{
	begin_scene( "chain-ground", 180 );
	int ground = new_body( BT_STATIC, 0.0f, 0.0f, 0.0f );
	// An open chain travelling right to left, so that it collides on the upper side; the first and last edges do not collide.
	b2Vec2 pts[14] = { { 18.0f, 2.0f },  { 16.0f, 0.0f },  { 12.0f, 0.0f },  { 9.0f, 0.4f },   { 6.0f, 0.4f },   { 3.0f, 0.1f }, { 0.0f, 0.1f },
					   { -3.0f, 0.5f },  { -5.0f, 0.5f },  { -7.0f, 0.2f },  { -10.0f, 0.2f }, { -13.0f, 0.0f }, { -16.0f, 0.0f }, { -18.0f, 2.0f } };
	add_chain( ground, pts, 14, 0, 0.6f, 0.0f );
	// a loop chain travelling clockwise: a container with the interior on the right-hand side
	int bowl = new_body( BT_STATIC, 40.0f, 0.0f, 0.0f );
	b2Vec2 loop[12];
	for ( int i = 0; i < 12; ++i )
	{
		float a = -2.0f * PI_F * i / 12.0f + 0.2f;
		loop[i] = (b2Vec2){ 5.0f * cosf( a ), 6.0f + 5.0f * sinf( a ) };
	}
	add_chain( bowl, loop, 12, 1, 0.5f, 0.1f );
	for ( int i = 0; i < 4; ++i )
	{
		int b = new_body( BT_DYNAMIC, 14.0f - 3.0f * i, 1.4f + 0.3f * i, 0.0f );
		B( b )->vx = -5.0f - i;
		add_box( b, 0.4f, 0.3f, 1.0f );
	}
	for ( int i = 0; i < 3; ++i )
	{
		int b = new_body( BT_DYNAMIC, 2.0f - 4.0f * i, 2.5f, 0.0f );
		B( b )->vx = -3.0f;
		add_circle( b, 0.0f, 0.0f, 0.35f, 1.0f );
	}
	for ( int i = 0; i < 5; ++i )
	{
		int b = new_body( BT_DYNAMIC, 37.0f + 1.5f * i, 8.0f + 1.2f * i, 0.3f * i );
		if ( i % 2 == 0 )
		{
			add_circle( b, 0.0f, 0.0f, 0.4f, 1.0f );
		}
		else
		{
			add_box( b, 0.35f, 0.35f, 1.0f );
		}
	}
	std_samples();
	add_sample( 150 );
	add_manifold_step( 150 );
}

static void scene_kinematic( void )
{
	begin_scene( "kinematic", 180 );
	add_ground( 30.0f );
	int p = new_body( BT_KINEMATIC, -8.0f, 1.0f, 0.0f );
	B( p )->vx = 2.0f;
	add_box( p, 2.0f, 0.25f, 1.0f );
	int c = new_body( BT_DYNAMIC, -8.5f, 1.7f, 0.0f );
	add_box( c, 0.4f, 0.4f, 1.0f );
	int c2 = new_body( BT_DYNAMIC, -7.5f, 1.55f, 0.0f );
	add_circle( c2, 0.0f, 0.0f, 0.3f, 1.0f );
	int spin = new_body( BT_KINEMATIC, 6.0f, 4.0f, 0.0f );
	B( spin )->w = 1.5f;
	add_box( spin, 2.5f, 0.15f, 1.0f );
	for ( int i = 0; i < 4; ++i )
	{
		int b = new_body( BT_DYNAMIC, 4.5f + 0.9f * i, 6.0f + 0.7f * i, 0.0f );
		add_circle( b, 0.0f, 0.0f, 0.3f, 1.0f );
	}
	// a kinematic body moving up through a resting box, lifting it
	int lift = new_body( BT_KINEMATIC, 14.0f, 0.2f, 0.0f );
	B( lift )->vy = 1.0f;
	add_box( lift, 1.0f, 0.2f, 1.0f );
	int top = new_body( BT_DYNAMIC, 14.0f, 0.9f, 0.0f );
	add_box( top, 0.5f, 0.5f, 1.0f );
	std_samples();
	add_sample( 150 );
	add_manifold_step( 150 );
}

static void scene_damping_gravity( void )
{
	begin_scene( "damping-gravity", 150 );
	add_ground( 40.0f );
	// free flyers, high above the ground, with different gravity scales and damping
	float scales[5] = { 1.0f, 0.5f, 2.0f, -1.0f, 0.0f };
	for ( int i = 0; i < 5; ++i )
	{
		int b = new_body( BT_DYNAMIC, -20.0f + 3.0f * i, 20.0f, 0.1f * i );
		B( b )->vx = 4.0f;
		B( b )->vy = 8.0f;
		B( b )->w = 1.0f + i;
		B( b )->gravityScale = scales[i];
		add_box( b, 0.4f, 0.3f, 1.0f );
	}
	for ( int i = 0; i < 4; ++i )
	{
		int b = new_body( BT_DYNAMIC, -2.0f + 3.0f * i, 20.0f, 0.0f );
		B( b )->vx = 6.0f;
		B( b )->vy = 6.0f;
		B( b )->w = 4.0f;
		B( b )->linearDamping = 0.25f * i;
		B( b )->angularDamping = 0.5f * i;
		add_circle( b, 0.0f, 0.0f, 0.4f, 1.0f );
	}
	// a damped body sliding on the ground, and a fixed-rotation twin
	int d = new_body( BT_DYNAMIC, -10.0f, 0.5f, 0.0f );
	B( d )->vx = 8.0f;
	B( d )->linearDamping = 0.5f;
	add_box( d, 0.5f, 0.5f, 1.0f );
	int f = new_body( BT_DYNAMIC, -10.0f, 2.5f, 0.0f );
	B( f )->vx = 8.0f;
	B( f )->w = 6.0f;
	B( f )->flags |= BF_FIXED_ROTATION;
	add_box( f, 0.5f, 0.5f, 1.0f );
	// a tilted fixed-rotation box falls and stays tilted
	int t = new_body( BT_DYNAMIC, 4.0f, 3.0f, 0.5f );
	B( t )->flags |= BF_FIXED_ROTATION;
	add_box( t, 0.5f, 0.5f, 1.0f );
	// fast spinners: clamped without AllowFastRotation, unclamped with it
	int w1 = new_body( BT_DYNAMIC, 10.0f, 6.0f, 0.0f );
	B( w1 )->w = 400.0f;
	add_circle( w1, 0.0f, 0.0f, 0.5f, 1.0f );
	int w2 = new_body( BT_DYNAMIC, 13.0f, 6.0f, 0.0f );
	B( w2 )->w = 400.0f;
	B( w2 )->flags |= BF_ALLOW_FAST_ROTATION;
	add_circle( w2, 0.0f, 0.0f, 0.5f, 1.0f );
	// a body that never sleeps, resting
	int ns = new_body( BT_DYNAMIC, 16.0f, 0.5f, 0.0f );
	B( ns )->flags |= BF_DISABLE_SLEEP;
	add_box( ns, 0.5f, 0.5f, 1.0f );
	std_samples();
	add_sample( 100 );
	add_manifold_step( 100 );
}

static void scene_filtering( void )
{
	begin_scene( "filtering", 120 );
	int g = add_ground( 30.0f );
	(void)g;
	// A: category 2, collides with everything
	int a = new_body( BT_DYNAMIC, -12.0f, 0.5f, 0.0f );
	int s = add_box( a, 0.5f, 0.5f, 1.0f );
	S( s )->categories = 2;
	S( s )->mask = 0xFFFF;
	// B: its mask excludes the ground's category, so it falls through the ground
	int b = new_body( BT_DYNAMIC, -9.0f, 3.0f, 0.0f );
	s = add_box( b, 0.5f, 0.5f, 1.0f );
	S( s )->categories = 4;
	S( s )->mask = 0xFFFE;
	// C and D overlap exactly and never collide (shared negative group) but both rest on the ground
	int c = new_body( BT_DYNAMIC, -5.0f, 0.5f, 0.0f );
	s = add_box( c, 0.5f, 0.5f, 1.0f );
	S( s )->group = -1;
	int d = new_body( BT_DYNAMIC, -4.8f, 0.8f, 0.0f );
	s = add_box( d, 0.5f, 0.5f, 1.0f );
	S( s )->group = -1;
	// shelf and F share a positive group: they collide although both masks are empty
	int shelf = new_body( BT_STATIC, 0.0f, 4.0f, 0.0f );
	s = add_box( shelf, 2.0f, 0.2f, 1.0f );
	S( s )->group = 2;
	S( s )->mask = 0;
	int f = new_body( BT_DYNAMIC, 0.0f, 7.0f, 0.0f );
	s = add_box( f, 0.4f, 0.4f, 1.0f );
	S( s )->group = 2;
	S( s )->mask = 0;
	// G overlaps A at the start; G's mask excludes A's category, so they pass through each other, but G rests on the ground
	int gg = new_body( BT_DYNAMIC, -11.8f, 0.8f, 0.0f );
	s = add_box( gg, 0.5f, 0.5f, 1.0f );
	S( s )->categories = 8;
	S( s )->mask = 1;
	// H: same category 1 as the ground and group 3 against I with group -3 (different groups fall back to the masks)
	int h = new_body( BT_DYNAMIC, 6.0f, 0.5f, 0.0f );
	s = add_circle( h, 0.0f, 0.0f, 0.5f, 1.0f );
	S( s )->group = 3;
	int i = new_body( BT_DYNAMIC, 6.2f, 1.6f, 0.0f );
	s = add_circle( i, 0.0f, 0.0f, 0.5f, 1.0f );
	S( s )->group = -3;
	std_samples();
}

static void scene_sleeping( void )
{
	begin_scene( "sleeping", 220 );
	add_ground( 20.0f );
	for ( int i = 0; i < 3; ++i )
	{
		int b = new_body( BT_DYNAMIC, 0.0f, 0.5f + 1.01f * i + 0.01f, 0.0f );
		add_box( b, 0.5f, 0.5f, 1.0f );
	}
	// a lone ball that rolls to a stop
	int r = new_body( BT_DYNAMIC, -8.0f, 0.5f, 0.0f );
	B( r )->vx = 3.0f;
	int rs = add_circle( r, 0.0f, 0.0f, 0.5f, 1.0f );
	S( rs )->rolling = 0.1f;
	// a body that starts asleep
	int z = new_body( BT_DYNAMIC, 8.0f, 0.5f, 0.0f );
	B( z )->flags &= ~BF_AWAKE;
	add_box( z, 0.5f, 0.5f, 1.0f );
	// the ball that wakes the stack: arrives about step 100
	int ball = new_body( BT_DYNAMIC, 0.2f, 17.0f, 0.0f );
	add_circle( ball, 0.0f, 0.0f, 0.4f, 2.0f );
	// a body that is asleep until the ball bounces into it (it sits to the right of the stack)
	int w = new_body( BT_DYNAMIC, 2.2f, 0.5f, 0.0f );
	B( w )->flags &= ~BF_AWAKE;
	add_box( w, 0.5f, 0.5f, 1.0f );
	std_samples();
	for ( int s = 100; s <= 220; s += 10 )
	{
		add_sample( s );
	}
	add_manifold_step( 100 );
	add_manifold_step( 110 );
	add_manifold_step( 130 );
	add_manifold_step( 150 );
}

static void scene_bullet( void )
{
	begin_scene( "bullet", 40 );
	int wall = new_body( BT_STATIC, 10.0f, 5.0f, 0.0f );
	add_box( wall, 0.05f, 5.0f, 1.0f );
	add_ground( 30.0f );
	// bullet against a thin dynamic plate
	int plate1 = new_body( BT_DYNAMIC, 6.0f, 1.0f, 0.0f );
	B( plate1 )->gravityScale = 0.0f;
	add_box( plate1, 0.05f, 0.5f, 1.0f );
	int bullet = new_body( BT_DYNAMIC, 0.0f, 1.0f, 0.0f );
	B( bullet )->vx = 250.0f;
	B( bullet )->gravityScale = 0.0f;
	B( bullet )->flags |= BF_BULLET;
	add_circle( bullet, 0.0f, 0.0f, 0.1f, 1.0f );
	// the same without the bullet flag: tunnels through the dynamic plate, then stops at the static wall
	int plate2 = new_body( BT_DYNAMIC, 6.0f, 7.0f, 0.0f );
	B( plate2 )->gravityScale = 0.0f;
	add_box( plate2, 0.05f, 0.5f, 1.0f );
	int fast = new_body( BT_DYNAMIC, 0.0f, 7.0f, 0.0f );
	B( fast )->vx = 250.0f;
	B( fast )->gravityScale = 0.0f;
	add_circle( fast, 0.0f, 0.0f, 0.1f, 1.0f );
	// fast box against the static wall
	int box = new_body( BT_DYNAMIC, 0.0f, 4.0f, 0.0f );
	B( box )->vx = 300.0f;
	B( box )->gravityScale = 0.0f;
	add_box( box, 0.2f, 0.2f, 1.0f );
	// fast, rotating capsule against the wall
	int cap = new_body( BT_DYNAMIC, 0.0f, 9.0f, 0.3f );
	B( cap )->vx = 200.0f;
	B( cap )->w = 10.0f;
	B( cap )->gravityScale = 0.0f;
	add_capsule( cap, -0.3f, 0.0f, 0.3f, 0.0f, 0.1f, 1.0f );
	for ( int s = 1; s <= 40; ++s )
	{
		if ( s <= 12 || s % 4 == 0 )
		{
			add_sample( s );
			add_manifold_step( s );
		}
	}
}

static void scene_sensor_events( void )
{
	begin_scene( "sensor-events", 240 );
	int g = add_ground( 24.0f );
	B( g )->flags |= BF_CONTACT_EVENTS;
	S( G.nshapes - 1 )->flags |= SF_CONTACT_EVENTS;
	// the zone: a static sensor
	int zone = new_body( BT_STATIC, 0.0f, 3.5f, 0.0f );
	int zs = add_box( zone, 6.0f, 1.5f, 1.0f );
	S( zs )->flags |= SF_SENSOR | SF_SENSOR_EVENTS;
	// three balls fall through the zone and land on the ground
	for ( int i = 0; i < 3; ++i )
	{
		int b = new_body( BT_DYNAMIC, -2.0f + 2.0f * i, 7.0f + 2.0f * i, 0.0f );
		B( b )->flags |= BF_CONTACT_EVENTS | BF_SENSOR_EVENTS;
		int s = add_circle( b, 0.0f, 0.0f, 0.3f, 1.0f );
		S( s )->flags |= SF_CONTACT_EVENTS | SF_SENSOR_EVENTS;
	}
	// a shelf inside the zone (a static shape the sensor detects), and a ball that lands on it and falls asleep inside the zone
	int shelf = new_body( BT_STATIC, 4.5f, 2.5f, 0.0f );
	int ss = add_box( shelf, 1.0f, 0.25f, 1.0f );
	S( ss )->flags |= SF_SENSOR_EVENTS | SF_CONTACT_EVENTS;
	B( shelf )->flags |= BF_CONTACT_EVENTS | BF_SENSOR_EVENTS;
	int sleeper = new_body( BT_DYNAMIC, 4.5f, 4.6f, 0.0f );
	B( sleeper )->flags |= BF_CONTACT_EVENTS | BF_SENSOR_EVENTS;
	int sl = add_circle( sleeper, 0.0f, 0.0f, 0.3f, 1.0f );
	S( sl )->flags |= SF_CONTACT_EVENTS | SF_SENSOR_EVENTS;
	// a post (static, sensor events on) and a kinematic body carrying a sensor that sweeps past the post and a resting ball
	int post = new_body( BT_STATIC, -6.0f, 0.5f, 0.0f );
	int ps = add_box( post, 0.3f, 0.5f, 1.0f );
	S( ps )->flags |= SF_SENSOR_EVENTS;
	int rest = new_body( BT_DYNAMIC, -12.5f, 0.3f, 0.0f );
	B( rest )->flags |= BF_SENSOR_EVENTS;
	int rs = add_circle( rest, 0.0f, 0.0f, 0.3f, 1.0f );
	S( rs )->flags |= SF_SENSOR_EVENTS;
	int sweep = new_body( BT_KINEMATIC, -12.0f, 0.8f, 0.0f );
	B( sweep )->vx = 3.0f;
	B( sweep )->flags |= BF_SENSOR_EVENTS;
	int sw = add_circle( sweep, 0.0f, 0.0f, 1.0f, 1.0f );
	S( sw )->flags |= SF_SENSOR | SF_SENSOR_EVENTS;
	// a box with a solid shape and a sensor shape of its own (the sensor must not see its own body), falling past the zone onto the ground
	int comp = new_body( BT_DYNAMIC, -4.0f, 12.0f, 0.0f );
	B( comp )->flags |= BF_CONTACT_EVENTS | BF_SENSOR_EVENTS;
	int cs = add_box( comp, 0.4f, 0.4f, 1.0f );
	S( cs )->flags |= SF_CONTACT_EVENTS | SF_SENSOR_EVENTS;
	int cz = add_circle( comp, 0.0f, 0.0f, 1.2f, 0.0f );
	S( cz )->flags |= SF_SENSOR | SF_SENSOR_EVENTS;
	std_samples();
	for ( int s = 150; s <= 240; s += 30 )
	{
		add_sample( s );
	}
	for ( int s = 40; s <= 240; s += 20 )
	{
		add_sample( s );
	}
}

static int pendulum_bar( float x, float y, float hx )
{
	int b = new_body( BT_DYNAMIC, x, y, 0.0f );
	add_box( b, hx, 0.1f, 1.0f );
	return b;
}

static void scene_joint_revolute( void )
{
	begin_scene( "joint-revolute", 180 );
	int anchor = new_body( BT_STATIC, 0.0f, 10.0f, 0.0f );
	// 0: free pendulum, hinged at the left end of a horizontal bar
	{
		int bar = pendulum_bar( -9.0f, 10.0f, 1.0f );
		SJoint* j = new_joint( JK_REVOLUTE, 0, anchor, bar );
		j->anchorA = (b2Vec2){ -10.0f, 0.0f };
		j->anchorB = (b2Vec2){ -1.0f, 0.0f };
	}
	// 1: with a limit
	{
		int bar = pendulum_bar( -4.0f, 10.0f, 1.0f );
		SJoint* j = new_joint( JK_REVOLUTE, JF_LIMIT, anchor, bar );
		j->anchorA = (b2Vec2){ -5.0f, 0.0f };
		j->anchorB = (b2Vec2){ -1.0f, 0.0f };
		j->lower = -0.6f;
		j->upper = 0.2f;
	}
	// 2: with a motor
	{
		int bar = pendulum_bar( 1.0f, 10.0f, 1.0f );
		SJoint* j = new_joint( JK_REVOLUTE, JF_MOTOR, anchor, bar );
		j->anchorA = (b2Vec2){ 0.0f, 0.0f };
		j->anchorB = (b2Vec2){ -1.0f, 0.0f };
		j->motorSpeed = 2.0f;
		j->maxMotorForce = 20.0f;
	}
	// 3: with a spring, and a limit
	{
		int bar = pendulum_bar( 6.0f, 10.0f, 1.0f );
		SJoint* j = new_joint( JK_REVOLUTE, JF_SPRING | JF_LIMIT, anchor, bar );
		j->anchorA = (b2Vec2){ 5.0f, 0.0f };
		j->anchorB = (b2Vec2){ -1.0f, 0.0f };
		j->hertz = 2.0f;
		j->dampingRatio = 0.3f;
		j->lower = -1.0f;
		j->upper = 1.0f;
	}
	// 4: a chain of three bars with a reference angle on the first link; the bodies collide with each other when joined with collideConnected
	{
		int prev = anchor;
		float px = 10.0f;
		for ( int i = 0; i < 3; ++i )
		{
			int bar = pendulum_bar( px + 1.0f, 10.0f, 1.0f );
			SJoint* j = new_joint( JK_REVOLUTE, i == 2 ? JF_COLLIDE : 0, prev, bar );
			j->anchorA = ( i == 0 ) ? (b2Vec2){ 10.0f, 0.0f } : (b2Vec2){ 1.0f, 0.0f };
			j->anchorB = (b2Vec2){ -1.0f, 0.0f };
			j->referenceAngle = ( i == 0 ) ? 0.1f : 0.0f;
			prev = bar;
			px += 2.0f;
		}
	}
	add_ground( 40.0f );
	std_samples();
	add_sample( 150 );
}

static void scene_joint_prismatic( void )
{
	begin_scene( "joint-prismatic", 180 );
	int anchor = new_body( BT_STATIC, 0.0f, 10.0f, 0.0f );
	// 0: vertical slider with a limit
	{
		int b = new_body( BT_DYNAMIC, -8.0f, 8.0f, 0.0f );
		add_box( b, 0.5f, 0.5f, 1.0f );
		SJoint* j = new_joint( JK_PRISMATIC, JF_LIMIT, anchor, b );
		j->anchorA = (b2Vec2){ -8.0f, -2.0f };
		j->anchorB = (b2Vec2){ 0.0f, 0.0f };
		j->axisA = (b2Vec2){ 0.0f, 1.0f };
		j->lower = -3.0f;
		j->upper = 1.0f;
	}
	// 1: inclined slider with a motor
	{
		int b = new_body( BT_DYNAMIC, -3.0f, 8.0f, 0.0f );
		add_box( b, 0.5f, 0.3f, 1.0f );
		SJoint* j = new_joint( JK_PRISMATIC, JF_MOTOR | JF_LIMIT, anchor, b );
		j->anchorA = (b2Vec2){ -3.0f, -2.0f };
		j->anchorB = (b2Vec2){ 0.0f, 0.0f };
		float inv = 1.0f / sqrtf( 2.0f );
		j->axisA = (b2Vec2){ inv, inv };
		j->motorSpeed = 2.0f;
		j->maxMotorForce = 100.0f;
		j->lower = -4.0f;
		j->upper = 4.0f;
	}
	// 2: vertical slider with a spring and a limit
	{
		int b = new_body( BT_DYNAMIC, 3.0f, 8.0f, 0.0f );
		add_box( b, 0.5f, 0.5f, 1.0f );
		SJoint* j = new_joint( JK_PRISMATIC, JF_SPRING | JF_LIMIT, anchor, b );
		j->anchorA = (b2Vec2){ 3.0f, -2.0f };
		j->anchorB = (b2Vec2){ 0.0f, 0.0f };
		j->axisA = (b2Vec2){ 0.0f, 1.0f };
		j->hertz = 1.5f;
		j->dampingRatio = 0.3f;
		j->lower = -3.0f;
		j->upper = 2.0f;
	}
	// 3: horizontal slider between two dynamic bodies, with a reference angle
	{
		int a = new_body( BT_DYNAMIC, 8.0f, 6.0f, 0.2f );
		add_box( a, 0.5f, 0.5f, 1.0f );
		int b = new_body( BT_DYNAMIC, 10.0f, 5.0f, 0.2f );
		add_box( b, 0.4f, 0.4f, 1.0f );
		B( b )->vx = 2.0f;
		SJoint* j = new_joint( JK_PRISMATIC, JF_LIMIT | JF_COLLIDE, a, b );
		j->anchorA = (b2Vec2){ 0.0f, 0.0f };
		j->anchorB = (b2Vec2){ -2.0f, 0.0f };
		j->axisA = (b2Vec2){ 1.0f, 0.0f };
		j->referenceAngle = 0.0f;
		j->lower = -1.0f;
		j->upper = 3.0f;
	}
	add_ground( 40.0f );
	std_samples();
	add_sample( 150 );
}

static void scene_joint_distance( void )
{
	begin_scene( "joint-distance", 180 );
	int anchor = new_body( BT_STATIC, 0.0f, 12.0f, 0.0f );
	// 0: rigid rod
	{
		int b = new_body( BT_DYNAMIC, -8.0f, 12.0f, 0.0f );
		add_circle( b, 0.0f, 0.0f, 0.4f, 1.0f );
		SJoint* j = new_joint( JK_DISTANCE, 0, anchor, b );
		j->anchorA = (b2Vec2){ -8.0f, 0.0f };
		j->length = 3.0f;
		j->upper = 100000.0f;
		B( b )->px = -8.0f + 2.0f;
		B( b )->py = 12.0f + 2.236f;
	}
	// 1: spring with limits
	{
		int b = new_body( BT_DYNAMIC, -3.0f, 8.0f, 0.0f );
		add_box( b, 0.4f, 0.4f, 1.0f );
		SJoint* j = new_joint( JK_DISTANCE, JF_SPRING | JF_LIMIT, anchor, b );
		j->anchorA = (b2Vec2){ -3.0f, 0.0f };
		j->length = 2.5f;
		j->lower = 1.5f;
		j->upper = 4.0f;
		j->hertz = 3.0f;
		j->dampingRatio = 0.2f;
	}
	// 2: rope (spring with zero stiffness and limits)
	{
		int b = new_body( BT_DYNAMIC, 3.0f, 12.0f, 0.0f );
		B( b )->vx = 4.0f;
		add_circle( b, 0.0f, 0.0f, 0.4f, 1.0f );
		SJoint* j = new_joint( JK_DISTANCE, JF_SPRING | JF_LIMIT, anchor, b );
		j->anchorA = (b2Vec2){ 3.0f, 0.0f };
		j->length = 1.0f;
		j->lower = 1.0f;
		j->upper = 3.0f;
		j->hertz = 0.0f;
	}
	// 3: spring with a motor
	{
		int b = new_body( BT_DYNAMIC, 8.0f, 9.0f, 0.0f );
		add_box( b, 0.4f, 0.4f, 1.0f );
		SJoint* j = new_joint( JK_DISTANCE, JF_SPRING | JF_MOTOR | JF_LIMIT, anchor, b );
		j->anchorA = (b2Vec2){ 8.0f, 0.0f };
		j->anchorB = (b2Vec2){ 0.0f, 0.2f };
		j->length = 3.0f;
		j->lower = 1.0f;
		j->upper = 5.0f;
		j->hertz = 2.0f;
		j->dampingRatio = 0.5f;
		j->motorSpeed = -1.0f;
		j->maxMotorForce = 30.0f;
	}
	// 4: a rigid rod between two dynamic bodies, one of them thrown
	{
		int a = new_body( BT_DYNAMIC, 12.0f, 6.0f, 0.0f );
		add_circle( a, 0.0f, 0.0f, 0.4f, 1.0f );
		int b = new_body( BT_DYNAMIC, 14.0f, 6.0f, 0.0f );
		B( b )->vy = 6.0f;
		add_circle( b, 0.0f, 0.0f, 0.4f, 1.0f );
		SJoint* j = new_joint( JK_DISTANCE, JF_COLLIDE, a, b );
		j->length = 2.0f;
	}
	add_ground( 40.0f );
	std_samples();
	add_sample( 150 );
}

static void scene_joint_weld( void )
{
	begin_scene( "joint-weld", 180 );
	int wall = new_body( BT_STATIC, 0.0f, 6.0f, 0.0f );
	add_box( wall, 0.5f, 5.0f, 1.0f );
	// 0: a rigid beam of five segments welded to the wall
	{
		int prev = wall;
		for ( int i = 0; i < 5; ++i )
		{
			int b = new_body( BT_DYNAMIC, 1.5f + 1.0f * i, 10.0f, 0.0f );
			add_box( b, 0.5f, 0.15f, 1.0f );
			SJoint* j = new_joint( JK_WELD, 0, prev, b );
			j->anchorA = ( i == 0 ) ? (b2Vec2){ 0.5f, 4.0f } : (b2Vec2){ 0.5f, 0.0f };
			j->anchorB = (b2Vec2){ -0.5f, 0.0f };
			prev = b;
		}
	}
	// 1: a soft beam
	int wall2 = new_body( BT_STATIC, 14.0f, 6.0f, 0.0f );
	add_box( wall2, 0.5f, 5.0f, 1.0f );
	{
		int prev = wall2;
		for ( int i = 0; i < 5; ++i )
		{
			int b = new_body( BT_DYNAMIC, 15.5f + 1.0f * i, 10.0f, 0.0f );
			add_box( b, 0.5f, 0.15f, 1.0f );
			SJoint* j = new_joint( JK_WELD, 0, prev, b );
			j->anchorA = ( i == 0 ) ? (b2Vec2){ 0.5f, 4.0f } : (b2Vec2){ 0.5f, 0.0f };
			j->anchorB = (b2Vec2){ -0.5f, 0.0f };
			j->hertz = 6.0f;
			j->dampingRatio = 0.7f;
			j->angularHertz = 4.0f;
			j->angularDampingRatio = 0.5f;
			prev = b;
		}
	}
	// 2: two free bodies welded with a reference angle, one thrown
	{
		int a = new_body( BT_DYNAMIC, 8.0f, 3.0f, 0.0f );
		add_box( a, 0.5f, 0.5f, 1.0f );
		int b = new_body( BT_DYNAMIC, 9.2f, 3.0f, 0.3f );
		B( b )->vy = 3.0f;
		add_box( b, 0.4f, 0.4f, 1.0f );
		SJoint* j = new_joint( JK_WELD, 0, a, b );
		j->anchorA = (b2Vec2){ 0.6f, 0.0f };
		j->anchorB = (b2Vec2){ -0.6f, 0.0f };
		j->referenceAngle = 0.3f;
		j->hertz = 8.0f;
		j->dampingRatio = 1.0f;
	}
	add_ground( 40.0f );
	std_samples();
	add_sample( 150 );
}

static void scene_joint_mouse( void )
{
	begin_scene( "joint-mouse", 180 );
	int ground = add_ground( 40.0f );
	// 0: a box dragged up to a target
	{
		int b = new_body( BT_DYNAMIC, -6.0f, 0.5f, 0.0f );
		add_box( b, 0.5f, 0.5f, 1.0f );
		SJoint* j = new_joint( JK_MOUSE, 0, ground, b );
		j->target = (b2Vec2){ -3.0f, 5.0f };
		j->hertz = 5.0f;
		j->dampingRatio = 0.7f;
		j->maxForce = 500.0f;
	}
	// 1: a heavy circle dragged with a force limit too low to lift it fast
	{
		int b = new_body( BT_DYNAMIC, 2.0f, 0.5f, 0.0f );
		int s = add_circle( b, 0.0f, 0.0f, 0.5f, 8.0f );
		(void)s;
		SJoint* j = new_joint( JK_MOUSE, 0, ground, b );
		j->target = (b2Vec2){ 6.0f, 6.0f };
		j->hertz = 3.0f;
		j->dampingRatio = 1.0f;
		j->maxForce = 150.0f;
	}
	// 2: a stiff drag of a capsule
	{
		int b = new_body( BT_DYNAMIC, 10.0f, 0.5f, 0.0f );
		add_capsule( b, -0.5f, 0.0f, 0.5f, 0.0f, 0.3f, 1.0f );
		SJoint* j = new_joint( JK_MOUSE, 0, ground, b );
		j->target = (b2Vec2){ 12.0f, 3.0f };
		j->hertz = 10.0f;
		j->dampingRatio = 0.9f;
		j->maxForce = 1000.0f;
	}
	std_samples();
	add_sample( 150 );
}

static void scene_joint_motor( void )
{
	begin_scene( "joint-motor", 180 );
	int anchor = new_body( BT_STATIC, 0.0f, 8.0f, 0.0f );
	// 0: a body driven to an offset and angle
	{
		int b = new_body( BT_DYNAMIC, -6.0f, 8.0f, 0.0f );
		add_box( b, 0.5f, 0.5f, 1.0f );
		SJoint* j = new_joint( JK_MOTOR, 0, anchor, b );
		j->linearOffset = (b2Vec2){ -4.0f, 2.0f };
		j->angularOffset = 0.6f;
		j->maxForce = 200.0f;
		j->maxTorque = 50.0f;
		j->correctionFactor = 0.3f;
	}
	// 1: a weak motor that cannot hold the body against gravity
	{
		int b = new_body( BT_DYNAMIC, 0.0f, 8.0f, 0.0f );
		add_circle( b, 0.0f, 0.0f, 0.5f, 1.0f );
		SJoint* j = new_joint( JK_MOTOR, 0, anchor, b );
		j->linearOffset = (b2Vec2){ 0.0f, 0.0f };
		j->angularOffset = 0.0f;
		j->maxForce = 3.0f;
		j->maxTorque = 1.0f;
		j->correctionFactor = 1.0f;
	}
	// 2: two dynamic bodies, the motor holds the second at an offset in the first's frame
	{
		int a = new_body( BT_DYNAMIC, 6.0f, 8.0f, 0.4f );
		B( a )->gravityScale = 0.0f;
		B( a )->vx = 1.0f;
		add_box( a, 0.5f, 0.5f, 1.0f );
		int b = new_body( BT_DYNAMIC, 8.0f, 8.0f, 0.0f );
		B( b )->gravityScale = 0.0f;
		add_box( b, 0.4f, 0.4f, 1.0f );
		SJoint* j = new_joint( JK_MOTOR, JF_COLLIDE, a, b );
		j->linearOffset = (b2Vec2){ 2.0f, 0.5f };
		j->angularOffset = -0.3f;
		j->maxForce = 60.0f;
		j->maxTorque = 20.0f;
		j->correctionFactor = 0.5f;
	}
	add_ground( 40.0f );
	std_samples();
	add_sample( 150 );
}

static void scene_pile( void )
{
	begin_scene( "pile", 150 );
	rng_seed( 0x2468ACE1u );
	add_ground( 14.0f );
	int walls = new_body( BT_STATIC, 0.0f, 0.0f, 0.0f );
	add_box_at( walls, 0.5f, 30.0f, -12.5f, 30.0f, 0.0f, 0.0f, 1.0f );
	add_box_at( walls, 0.5f, 30.0f, 12.5f, 30.0f, 0.0f, 0.0f, 1.0f );
	int count = 0;
	for ( int row = 0; row < 15 && count < 200; ++row )
	{
		for ( int col = 0; col < 14 && count < 200; ++col )
		{
			float x = -10.4f + 1.6f * col + rng_range( -0.1f, 0.1f );
			float y = 1.5f + 1.5f * row + rng_range( -0.1f, 0.1f );
			float angle = rng_range( 0.0f, 2.0f * PI_F );
			int kind = (int)( rng_next() % 6 );
			int b = new_body( BT_DYNAMIC, x, y, angle );
			int s = -1;
			switch ( kind )
			{
				case 0:
					s = add_circle( b, 0.0f, 0.0f, rng_range( 0.2f, 0.45f ), 1.0f );
					break;
				case 1:
					s = add_box( b, rng_range( 0.2f, 0.45f ), rng_range( 0.2f, 0.45f ), 1.0f );
					break;
				case 2:
				{
					float l = rng_range( 0.2f, 0.4f );
					s = add_capsule( b, -l, 0.0f, l, 0.0f, rng_range( 0.15f, 0.3f ), 1.0f );
					break;
				}
				case 3:
				{
					b2Vec2 pts[8];
					int n = 6 + (int)( rng_next() % 3 );
					for ( int i = 0; i < n; ++i )
					{
						float a = rng_range( 0.0f, 2.0f * PI_F );
						float r = rng_range( 0.2f, 0.5f );
						pts[i] = (b2Vec2){ r * cosf( a ), r * sinf( a ) };
					}
					s = add_polygon( b, pts, n, 0.0f, 1.0f );
					break;
				}
				case 4:
					s = add_box_at( b, rng_range( 0.15f, 0.3f ), rng_range( 0.15f, 0.3f ), 0.0f, 0.0f, 0.0f, 0.1f, 1.0f );
					break;
				default:
				{
					b2Vec2 pts[3];
					float a0 = rng_range( 0.0f, 2.0f * PI_F );
					for ( int i = 0; i < 3; ++i )
					{
						float a = a0 + 2.0f * PI_F * i / 3.0f + rng_range( -0.3f, 0.3f );
						float r = rng_range( 0.3f, 0.5f );
						pts[i] = (b2Vec2){ r * cosf( a ), r * sinf( a ) };
					}
					s = add_polygon( b, pts, 3, 0.0f, 1.0f );
					break;
				}
			}
			S( s )->friction = rng_range( 0.2f, 0.8f );
			S( s )->restitution = ( rng_next() % 4 == 0 ) ? 0.3f : 0.0f;
			count++;
		}
	}
	static const int s[] = { 1, 2, 3, 10, 30, 60, 90, 150 };
	for ( int i = 0; i < (int)( sizeof( s ) / sizeof( s[0] ) ); ++i )
	{
		add_sample( s[i] );
	}
	add_manifold_step( 1 );
	add_manifold_step( 60 );
	add_manifold_step( 150 );
}

typedef struct
{
	const char* name;
	void ( *build )( void );
} SceneEntry;

static const SceneEntry s_scenes[] = {
	{ "falling-box", scene_falling_box },
	{ "ball-bounce", scene_ball_bounce },
	{ "stack", scene_stack },
	{ "pyramid", scene_pyramid },
	{ "rolling", scene_rolling },
	{ "mixed-shapes", scene_mixed_shapes },
	{ "chain-ground", scene_chain_ground },
	{ "kinematic", scene_kinematic },
	{ "damping-gravity", scene_damping_gravity },
	{ "filtering", scene_filtering },
	{ "sleeping", scene_sleeping },
	{ "bullet", scene_bullet },
	{ "sensor-events", scene_sensor_events },
	{ "joint-revolute", scene_joint_revolute },
	{ "joint-prismatic", scene_joint_prismatic },
	{ "joint-distance", scene_joint_distance },
	{ "joint-weld", scene_joint_weld },
	{ "joint-mouse", scene_joint_mouse },
	{ "joint-motor", scene_joint_motor },
	{ "pile", scene_pile },
};

// ----------------------------------------------------------------------------------------------------------------------------------------------------
// Output
// ----------------------------------------------------------------------------------------------------------------------------------------------------

static FILE* s_out;

static void pf( float v )
{
	if ( !isfinite( v ) )
	{
		fprintf( stderr, "non-finite float in scene %s\n", G.name );
		exit( 3 );
	}
	fprintf( s_out, " %.9g", (double)v );
}

static void pi( int v )
{
	fprintf( s_out, " %d", v );
}

static void write_header( void )
{
	fprintf( s_out, "# DotNetGE Physics2D step recording, produced by eng/oracles/box2d/dump_step.c. Do not edit by hand; see eng/oracles/box2d/README.md.\n" );
	fprintf( s_out, "format 1\noracle %s\nscene %s\n", ORACLE_TEXT, G.name );
	fprintf( s_out, "dt" );
	pf( G.dt );
	fprintf( s_out, "\nsteps %d\nsettings", G.steps );
	pf( G.gx );
	pf( G.gy );
	pi( G.substeps );
	pf( G.restitutionThreshold );
	pf( G.maximumLinearSpeed );
	pf( G.contactHertz );
	pf( G.contactDampingRatio );
	pf( G.jointHertz );
	pf( G.jointDampingRatio );
	pf( G.contactPush );
	pi( G.enableSleep );
	pi( G.enableContinuous );
	fprintf( s_out, "\nsamples" );
	for ( int i = 0; i < G.nsamples; ++i )
	{
		pi( G.samples[i] );
	}
	fprintf( s_out, "\nmanifolds" );
	for ( int i = 0; i < G.nmanifolds; ++i )
	{
		pi( G.manifolds[i] );
	}
	fprintf( s_out, "\nbodies %d\n", G.nbodies );
	for ( int i = 0; i < G.nbodies; ++i )
	{
		const SBody* b = &G.bodies[i];
		fprintf( s_out, "body" );
		pi( b->type );
		pi( b->flags );
		pf( b->px );
		pf( b->py );
		pf( b->c );
		pf( b->s );
		pf( b->vx );
		pf( b->vy );
		pf( b->w );
		pf( b->linearDamping );
		pf( b->angularDamping );
		pf( b->gravityScale );
		pf( b->sleepThreshold );
		fprintf( s_out, "\n" );
	}
	fprintf( s_out, "shapes %d\n", G.nshapes );
	for ( int i = 0; i < G.nshapes; ++i )
	{
		const SShape* s = &G.shapes[i];
		fprintf( s_out, "shape" );
		pi( s->body );
		pi( s->kind );
		pi( s->flags );
		pi( s->count );
		pf( s->radius );
		pf( s->density );
		pf( s->friction );
		pf( s->restitution );
		pf( s->rolling );
		fprintf( s_out, " %llu %llu", (unsigned long long)s->categories, (unsigned long long)s->mask );
		pi( s->group );
		pi( s->npoints );
		for ( int k = 0; k < s->npoints; ++k )
		{
			pf( s->points[k].x );
			pf( s->points[k].y );
		}
		fprintf( s_out, "\n" );
	}
	fprintf( s_out, "joints %d\n", G.njoints );
	for ( int i = 0; i < G.njoints; ++i )
	{
		const SJoint* j = &G.joints[i];
		fprintf( s_out, "joint" );
		pi( j->kind );
		pi( j->flags );
		pi( j->bodyA );
		pi( j->bodyB );
		pf( j->anchorA.x );
		pf( j->anchorA.y );
		pf( j->anchorB.x );
		pf( j->anchorB.y );
		pf( j->axisA.x );
		pf( j->axisA.y );
		pf( j->referenceAngle );
		pf( j->length );
		pf( j->lower );
		pf( j->upper );
		pf( j->hertz );
		pf( j->dampingRatio );
		pf( j->angularHertz );
		pf( j->angularDampingRatio );
		pf( j->motorSpeed );
		pf( j->maxMotorForce );
		pf( j->target.x );
		pf( j->target.y );
		pf( j->maxForce );
		pf( j->linearOffset.x );
		pf( j->linearOffset.y );
		pf( j->angularOffset );
		pf( j->maxTorque );
		pf( j->correctionFactor );
		fprintf( s_out, "\n" );
	}
}

typedef struct
{
	int a, b;
	b2Manifold m;
} ContactRec;

static int cmp_contact( const void* pa, const void* pb )
{
	const ContactRec* x = pa;
	const ContactRec* y = pb;
	if ( x->a != y->a )
	{
		return x->a < y->a ? -1 : 1;
	}
	if ( x->b != y->b )
	{
		return x->b < y->b ? -1 : 1;
	}
	return 0;
}

static int in_list( const int* list, int n, int v )
{
	for ( int i = 0; i < n; ++i )
	{
		if ( list[i] == v )
		{
			return 1;
		}
	}
	return 0;
}

static void write_contacts( int step, const b2BodyId* bodies )
{
	ContactRec* recs = malloc( sizeof( ContactRec ) * 16384 );
	int count = 0;
	for ( int i = 0; i < G.nbodies; ++i )
	{
		int cap = b2Body_GetContactCapacity( bodies[i] );
		if ( cap == 0 )
		{
			continue;
		}
		b2ContactData* data = malloc( sizeof( b2ContactData ) * cap );
		int n = b2Body_GetContactData( bodies[i], data, cap );
		for ( int k = 0; k < n; ++k )
		{
			if ( data[k].manifold.pointCount == 0 )
			{
				continue;
			}
			if ( count >= 16384 )
			{
				fprintf( stderr, "too many contacts\n" );
				exit( 4 );
			}
			recs[count].a = data[k].shapeIdA.index1 - 1;
			recs[count].b = data[k].shapeIdB.index1 - 1;
			recs[count].m = data[k].manifold;
			count++;
		}
		free( data );
	}
	qsort( recs, count, sizeof( ContactRec ), cmp_contact );
	// a contact is reached from both of its bodies: keep one of each pair
	int unique = 0;
	for ( int i = 0; i < count; ++i )
	{
		if ( unique > 0 && recs[unique - 1].a == recs[i].a && recs[unique - 1].b == recs[i].b )
		{
			continue;
		}
		recs[unique++] = recs[i];
	}
	fprintf( s_out, "contacts %d %d\n", step, unique );
	for ( int i = 0; i < unique; ++i )
	{
		const b2Manifold* m = &recs[i].m;
		fprintf( s_out, "c %d %d %d", recs[i].a, recs[i].b, m->pointCount );
		pf( m->normal.x );
		pf( m->normal.y );
		for ( int k = 0; k < m->pointCount; ++k )
		{
			pf( m->points[k].point.x );
			pf( m->points[k].point.y );
			pf( m->points[k].separation );
			pf( m->points[k].normalImpulse );
		}
		fprintf( s_out, "\n" );
	}
	free( recs );
}

static b2ShapeId create_chain_shape_ids[MAX_SHAPES];

static void run_scene( const char* dir )
{
	finish_samples();
	char path[1024];
	snprintf( path, sizeof( path ), "%s/step-%s.txt", dir, G.name );
	s_out = fopen( path, "wb" );
	if ( s_out == NULL )
	{
		fprintf( stderr, "cannot write %s\n", path );
		exit( 2 );
	}
	write_header();

	b2WorldDef wd = b2DefaultWorldDef();
	wd.gravity = (b2Vec2){ G.gx, G.gy };
	wd.restitutionThreshold = G.restitutionThreshold;
	wd.maximumLinearSpeed = G.maximumLinearSpeed;
	wd.contactHertz = G.contactHertz;
	wd.contactDampingRatio = G.contactDampingRatio;
	wd.maxContactPushSpeed = G.contactPush;
	wd.enableSleep = G.enableSleep != 0;
	wd.enableContinuous = G.enableContinuous != 0;
	b2WorldId world = b2CreateWorld( &wd );

	b2BodyId* bodies = calloc( G.nbodies + 1, sizeof( b2BodyId ) );
	for ( int i = 0; i < G.nbodies; ++i )
	{
		const SBody* sb = &G.bodies[i];
		b2BodyDef bd = b2DefaultBodyDef();
		bd.type = (b2BodyType)sb->type;
		bd.position = (b2Vec2){ sb->px, sb->py };
		bd.rotation = (b2Rot){ sb->c, sb->s };
		bd.linearVelocity = (b2Vec2){ sb->vx, sb->vy };
		bd.angularVelocity = sb->w;
		bd.linearDamping = sb->linearDamping;
		bd.angularDamping = sb->angularDamping;
		bd.gravityScale = sb->gravityScale;
		bd.sleepThreshold = sb->sleepThreshold;
		bd.enableSleep = ( sb->flags & BF_DISABLE_SLEEP ) == 0;
		bd.isAwake = ( sb->flags & BF_AWAKE ) != 0;
		bd.fixedRotation = ( sb->flags & BF_FIXED_ROTATION ) != 0;
		bd.isBullet = ( sb->flags & BF_BULLET ) != 0;
		bd.allowFastRotation = ( sb->flags & BF_ALLOW_FAST_ROTATION ) != 0;
		bd.isEnabled = ( sb->flags & BF_DISABLED ) == 0;
		bodies[i] = b2CreateBody( world, &bd );
		if ( bodies[i].index1 != i + 1 )
		{
			fprintf( stderr, "body id mismatch\n" );
			exit( 5 );
		}
	}

	int shapeCount = 0;
	for ( int i = 0; i < G.nshapes; ++i )
	{
		const SShape* ss = &G.shapes[i];
		b2ShapeDef sd = b2DefaultShapeDef();
		sd.density = ss->density;
		sd.material.friction = ss->friction;
		sd.material.restitution = ss->restitution;
		sd.material.rollingResistance = ss->rolling;
		sd.filter.categoryBits = ss->categories;
		sd.filter.maskBits = ss->mask;
		sd.filter.groupIndex = ss->group;
		sd.isSensor = ( ss->flags & SF_SENSOR ) != 0;
		sd.enableContactEvents = ( ss->flags & SF_CONTACT_EVENTS ) != 0;
		sd.enableSensorEvents = ( ss->flags & SF_SENSOR_EVENTS ) != 0;
		b2BodyId body = bodies[ss->body];
		b2ShapeId id = { 0 };
		switch ( ss->kind )
		{
			case SK_CIRCLE:
			{
				b2Circle c = { ss->points[0], ss->radius };
				id = b2CreateCircleShape( body, &sd, &c );
				break;
			}
			case SK_CAPSULE:
			{
				b2Capsule c = { ss->points[0], ss->points[1], ss->radius };
				id = b2CreateCapsuleShape( body, &sd, &c );
				break;
			}
			case SK_POLYGON:
			{
				b2Hull hull = b2ComputeHull( ss->points, ss->count );
				if ( hull.count == 0 )
				{
					fprintf( stderr, "degenerate hull in scene %s shape %d\n", G.name, i );
					exit( 6 );
				}
				b2Polygon poly = b2MakePolygon( &hull, ss->radius );
				id = b2CreatePolygonShape( body, &sd, &poly );
				break;
			}
			case SK_SEGMENT:
			{
				b2Segment seg = { ss->points[0], ss->points[1] };
				id = b2CreateSegmentShape( body, &sd, &seg );
				break;
			}
			case SK_CHAIN:
			{
				if ( ss->link != 0 )
				{
					shapeCount++;
					continue;
				}
				const SChain* ch = &G.chains[ss->chain];
				b2SurfaceMaterial mat = b2DefaultSurfaceMaterial();
				mat.friction = ss->friction;
				mat.restitution = ss->restitution;
				mat.rollingResistance = ss->rolling;
				b2ChainDef cd = b2DefaultChainDef();
				cd.points = ch->points;
				cd.count = ch->n;
				cd.materials = &mat;
				cd.materialCount = 1;
				cd.filter = sd.filter;
				cd.isLoop = ch->loop != 0;
				cd.enableSensorEvents = sd.enableSensorEvents;
				b2ChainId chain = b2CreateChain( body, &cd );
				int links = ch->loop ? ch->n : ch->n - 3;
				b2ShapeId ids[64];
				int got = b2Chain_GetSegments( chain, ids, 64 );
				if ( got != links )
				{
					fprintf( stderr, "chain link count mismatch\n" );
					exit( 7 );
				}
				for ( int k = 0; k < links; ++k )
				{
					if ( ids[k].index1 != shapeCount + k + 1 )
					{
						fprintf( stderr, "chain shape id mismatch\n" );
						exit( 7 );
					}
				}
				shapeCount++;
				continue;
			}
		}
		if ( id.index1 != shapeCount + 1 )
		{
			fprintf( stderr, "shape id mismatch in scene %s: %d vs %d\n", G.name, id.index1, shapeCount + 1 );
			exit( 5 );
		}
		shapeCount++;
	}

	for ( int i = 0; i < G.njoints; ++i )
	{
		const SJoint* sj = &G.joints[i];
		b2JointId id = { 0 };
		b2BodyId a = bodies[sj->bodyA], b = bodies[sj->bodyB];
		bool collide = ( sj->flags & JF_COLLIDE ) != 0;
		switch ( sj->kind )
		{
			case JK_REVOLUTE:
			{
				b2RevoluteJointDef d = b2DefaultRevoluteJointDef();
				d.bodyIdA = a;
				d.bodyIdB = b;
				d.localAnchorA = sj->anchorA;
				d.localAnchorB = sj->anchorB;
				d.referenceAngle = sj->referenceAngle;
				d.enableSpring = ( sj->flags & JF_SPRING ) != 0;
				d.hertz = sj->hertz;
				d.dampingRatio = sj->dampingRatio;
				d.enableLimit = ( sj->flags & JF_LIMIT ) != 0;
				d.lowerAngle = sj->lower;
				d.upperAngle = sj->upper;
				d.enableMotor = ( sj->flags & JF_MOTOR ) != 0;
				d.maxMotorTorque = sj->maxMotorForce;
				d.motorSpeed = sj->motorSpeed;
				d.collideConnected = collide;
				id = b2CreateRevoluteJoint( world, &d );
				break;
			}
			case JK_PRISMATIC:
			{
				b2PrismaticJointDef d = b2DefaultPrismaticJointDef();
				d.bodyIdA = a;
				d.bodyIdB = b;
				d.localAnchorA = sj->anchorA;
				d.localAnchorB = sj->anchorB;
				d.localAxisA = sj->axisA;
				d.referenceAngle = sj->referenceAngle;
				d.enableSpring = ( sj->flags & JF_SPRING ) != 0;
				d.hertz = sj->hertz;
				d.dampingRatio = sj->dampingRatio;
				d.enableLimit = ( sj->flags & JF_LIMIT ) != 0;
				d.lowerTranslation = sj->lower;
				d.upperTranslation = sj->upper;
				d.enableMotor = ( sj->flags & JF_MOTOR ) != 0;
				d.maxMotorForce = sj->maxMotorForce;
				d.motorSpeed = sj->motorSpeed;
				d.collideConnected = collide;
				id = b2CreatePrismaticJoint( world, &d );
				break;
			}
			case JK_DISTANCE:
			{
				b2DistanceJointDef d = b2DefaultDistanceJointDef();
				d.bodyIdA = a;
				d.bodyIdB = b;
				d.localAnchorA = sj->anchorA;
				d.localAnchorB = sj->anchorB;
				d.length = sj->length;
				d.enableSpring = ( sj->flags & JF_SPRING ) != 0;
				d.hertz = sj->hertz;
				d.dampingRatio = sj->dampingRatio;
				d.enableLimit = ( sj->flags & JF_LIMIT ) != 0;
				d.minLength = sj->lower;
				d.maxLength = sj->upper;
				d.enableMotor = ( sj->flags & JF_MOTOR ) != 0;
				d.maxMotorForce = sj->maxMotorForce;
				d.motorSpeed = sj->motorSpeed;
				d.collideConnected = collide;
				id = b2CreateDistanceJoint( world, &d );
				break;
			}
			case JK_WELD:
			{
				b2WeldJointDef d = b2DefaultWeldJointDef();
				d.bodyIdA = a;
				d.bodyIdB = b;
				d.localAnchorA = sj->anchorA;
				d.localAnchorB = sj->anchorB;
				d.referenceAngle = sj->referenceAngle;
				d.linearHertz = sj->hertz;
				d.linearDampingRatio = sj->dampingRatio;
				d.angularHertz = sj->angularHertz;
				d.angularDampingRatio = sj->angularDampingRatio;
				d.collideConnected = collide;
				id = b2CreateWeldJoint( world, &d );
				break;
			}
			case JK_MOUSE:
			{
				b2MouseJointDef d = b2DefaultMouseJointDef();
				d.bodyIdA = a;
				d.bodyIdB = b;
				d.target = sj->target;
				d.hertz = sj->hertz;
				d.dampingRatio = sj->dampingRatio;
				d.maxForce = sj->maxForce;
				d.collideConnected = collide;
				id = b2CreateMouseJoint( world, &d );
				break;
			}
			case JK_MOTOR:
			{
				b2MotorJointDef d = b2DefaultMotorJointDef();
				d.bodyIdA = a;
				d.bodyIdB = b;
				d.linearOffset = sj->linearOffset;
				d.angularOffset = sj->angularOffset;
				d.maxForce = sj->maxForce;
				d.maxTorque = sj->maxTorque;
				d.correctionFactor = sj->correctionFactor;
				d.collideConnected = collide;
				id = b2CreateMotorJoint( world, &d );
				break;
			}
		}
		if ( id.index1 != i + 1 )
		{
			fprintf( stderr, "joint id mismatch\n" );
			exit( 5 );
		}
		b2Joint_SetConstraintTuning( id, G.jointHertz, G.jointDampingRatio );
	}

	char* awake = malloc( G.nbodies + 1 );
	for ( int step = 1; step <= G.steps; ++step )
	{
		b2World_Step( world, G.dt, G.substeps );

		b2ContactEvents ce = b2World_GetContactEvents( world );
		for ( int i = 0; i < ce.beginCount; ++i )
		{
			fprintf( s_out, "event %d cb %d %d\n", step, ce.beginEvents[i].shapeIdA.index1 - 1, ce.beginEvents[i].shapeIdB.index1 - 1 );
		}
		for ( int i = 0; i < ce.endCount; ++i )
		{
			fprintf( s_out, "event %d ce %d %d\n", step, ce.endEvents[i].shapeIdA.index1 - 1, ce.endEvents[i].shapeIdB.index1 - 1 );
		}
		b2SensorEvents se = b2World_GetSensorEvents( world );
		for ( int i = 0; i < se.beginCount; ++i )
		{
			fprintf( s_out, "event %d sb %d %d\n", step, se.beginEvents[i].sensorShapeId.index1 - 1, se.beginEvents[i].visitorShapeId.index1 - 1 );
		}
		for ( int i = 0; i < se.endCount; ++i )
		{
			fprintf( s_out, "event %d se %d %d\n", step, se.endEvents[i].sensorShapeId.index1 - 1, se.endEvents[i].visitorShapeId.index1 - 1 );
		}

		for ( int i = 0; i < G.nbodies; ++i )
		{
			awake[i] = b2Body_IsAwake( bodies[i] ) ? '1' : '0';
		}
		awake[G.nbodies] = 0;
		fprintf( s_out, "awake %d %s\n", step, awake );

		if ( in_list( G.samples, G.nsamples, step ) )
		{
			fprintf( s_out, "state %d\n", step );
			for ( int i = 0; i < G.nbodies; ++i )
			{
				b2Vec2 p = b2Body_GetPosition( bodies[i] );
				b2Rot q = b2Body_GetRotation( bodies[i] );
				b2Vec2 v = b2Body_GetLinearVelocity( bodies[i] );
				float w = b2Body_GetAngularVelocity( bodies[i] );
				fprintf( s_out, "b %d", i );
				pf( p.x );
				pf( p.y );
				pf( q.c );
				pf( q.s );
				pf( v.x );
				pf( v.y );
				pf( w );
				fprintf( s_out, " %c\n", awake[i] );
			}
		}
		if ( in_list( G.manifolds, G.nmanifolds, step ) )
		{
			write_contacts( step, bodies );
		}
	}
	fprintf( s_out, "end\n" );
	fclose( s_out );
	free( awake );
	free( bodies );
	b2DestroyWorld( world );
	fprintf( stdout, "wrote %s (%d bodies, %d shapes, %d joints, %d steps)\n", path, G.nbodies, G.nshapes, G.njoints, G.steps );
}

int main( int argc, char** argv )
{
	if ( argc < 2 )
	{
		fprintf( stderr, "usage: dump_step <output-directory> [scene-name...]\n" );
		return 1;
	}
	int sceneCount = (int)( sizeof( s_scenes ) / sizeof( s_scenes[0] ) );
	for ( int i = 0; i < sceneCount; ++i )
	{
		int wanted = argc == 2;
		for ( int k = 2; k < argc; ++k )
		{
			if ( strcmp( argv[k], s_scenes[i].name ) == 0 )
			{
				wanted = 1;
			}
		}
		if ( !wanted )
		{
			continue;
		}
		s_scenes[i].build();
		run_scene( argv[1] );
	}
	return 0;
}
