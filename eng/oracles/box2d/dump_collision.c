// Oracle harness for the Physics2D collision layer.
//
// Links against a Box2D v3.1.1 static library (tag v3.1.1, commit 8c661469c9507d3ad6fbd2fea3f1aa71669c2fe3) and
// writes the recordings under tests/recordings/box2d/. Each recording holds the INPUTS and the Box2D OUTPUTS of a
// deterministic corpus; the managed Cases in tests/DotNetGE.Physics2D.Cases replay the inputs through the C# port
// and compare. See eng/oracles/box2d/README.md for how to build and run this.
//
// Usage: dump_collision <output-directory>
//
// Corpus: every random choice comes from the fixed-seed 64-bit LCG below (Knuth MMIX constants), so a rerun on the
// same Box2D build reproduces the recordings byte for byte. Floats are printed with %.9g, which round-trips a
// binary32 exactly. Files are written in binary mode, so line endings are LF on every platform.

#include "box2d/box2d.h"
#include "box2d/collision.h"
#include "box2d/math_functions.h"

#include <float.h>
#include <math.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

// Declared in Box2D's internal src/shape.h (not part of the public API); defined in geometry.c and linked from box2d.lib.
b2PlaneResult b2CollideMoverAndCircle( const b2Circle* shape, const b2Capsule* mover );
b2PlaneResult b2CollideMoverAndCapsule( const b2Capsule* shape, const b2Capsule* mover );
b2PlaneResult b2CollideMoverAndPolygon( const b2Polygon* shape, const b2Capsule* mover );
b2PlaneResult b2CollideMoverAndSegment( const b2Segment* shape, const b2Capsule* mover );
// Declared in the internal src/aabb.h.
b2CastOutput b2AABB_RayCast( b2AABB a, b2Vec2 p1, b2Vec2 p2 );

// ---------------------------------------------------------------------------------------------------------------
// Deterministic corpus generator

static uint64_t g_rng;

static void seed_rng( uint64_t seed )
{
	g_rng = seed;
}

static uint32_t rnd32( void )
{
	g_rng = g_rng * 6364136223846793005ULL + 1442695040888963407ULL;
	return (uint32_t)( g_rng >> 32 );
}

// uniform in [0, 1) with 24 bits
static float rndf( void )
{
	return (float)( rnd32() >> 8 ) * ( 1.0f / 16777216.0f );
}

static float rr( float lo, float hi )
{
	return lo + ( hi - lo ) * rndf();
}

static int ri( int n )
{
	return (int)( rnd32() % (uint32_t)n );
}

static b2Vec2 rvec( float lo, float hi )
{
	b2Vec2 v;
	v.x = rr( lo, hi );
	v.y = rr( lo, hi );
	return v;
}

static b2Rot rrot( void )
{
	return b2MakeRot( rr( -B2_PI, B2_PI ) );
}

// ---------------------------------------------------------------------------------------------------------------
// Output helpers

static FILE* out;

static FILE* open_out( const char* dir, const char* name )
{
	char path[1024];
	snprintf( path, sizeof( path ), "%s/%s", dir, name );
	FILE* f = fopen( path, "wb" );
	if ( f == NULL )
	{
		fprintf( stderr, "cannot open %s\n", path );
		exit( 1 );
	}
	return f;
}

static void pf( float v )
{
	if ( v != v )
	{
		fputs( " nan", out );
	}
	else if ( v > FLT_MAX )
	{
		fputs( " inf", out );
	}
	else if ( v < -FLT_MAX )
	{
		fputs( " -inf", out );
	}
	else
	{
		fprintf( out, " %.9g", (double)v );
	}
}

static void pi_( int v )
{
	fprintf( out, " %d", v );
}

static void pu( uint64_t v )
{
	fprintf( out, " %llu", (unsigned long long)v );
}

static void pv( b2Vec2 v )
{
	pf( v.x );
	pf( v.y );
}

static void prot( b2Rot q )
{
	pf( q.c );
	pf( q.s );
}

static void pxf( b2Transform t )
{
	pv( t.p );
	prot( t.q );
}

static void paabb( b2AABB a )
{
	pv( a.lowerBound );
	pv( a.upperBound );
}

static void tag( const char* s )
{
	fputs( s, out );
}

static void nl( void )
{
	fputc( '\n', out );
}

static void ppoly( const b2Polygon* p )
{
	pi_( p->count );
	pf( p->radius );
	pv( p->centroid );
	for ( int i = 0; i < p->count; ++i )
	{
		pv( p->vertices[i] );
	}
	for ( int i = 0; i < p->count; ++i )
	{
		pv( p->normals[i] );
	}
}

static void pproxy( const b2ShapeProxy* p )
{
	pi_( p->count );
	pf( p->radius );
	for ( int i = 0; i < p->count; ++i )
	{
		pv( p->points[i] );
	}
}

static void pcast( const b2CastOutput* c )
{
	pi_( c->hit ? 1 : 0 );
	pv( c->normal );
	pv( c->point );
	pf( c->fraction );
	pi_( c->iterations );
}

static void pcache( const b2SimplexCache* c )
{
	pi_( c->count );
	for ( int i = 0; i < 3; ++i )
	{
		pi_( c->indexA[i] );
	}
	for ( int i = 0; i < 3; ++i )
	{
		pi_( c->indexB[i] );
	}
}

static void pmanifold( const b2Manifold* m )
{
	pi_( m->pointCount );
	pv( m->normal );
	for ( int i = 0; i < m->pointCount; ++i )
	{
		const b2ManifoldPoint* p = m->points + i;
		pv( p->point );
		pv( p->anchorA );
		pv( p->anchorB );
		pf( p->separation );
		pi_( p->id );
	}
}

// ---------------------------------------------------------------------------------------------------------------
// Shape generators

enum
{
	K_CIRCLE,
	K_CAPSULE,
	K_SEGMENT,
	K_POLYGON,
	K_CHAIN,
	K_COUNT
};

typedef struct Shape
{
	int kind;
	b2Circle c;
	b2Capsule k;
	b2Segment s;
	b2Polygon p;
	b2ChainSegment h;
} Shape;

#define NSH 24

static Shape g_tab[K_COUNT][NSH];

static b2Polygon gen_polygon( void )
{
	for ( ;; )
	{
		int kind = ri( 9 );
		if ( kind < 4 )
		{
			int n = 3 + ri( 6 );
			float rad = rr( 0.3f, 1.5f );
			b2Vec2 pts[8];
			for ( int i = 0; i < n; ++i )
			{
				float a = rr( -B2_PI, B2_PI );
				float r = sqrtf( rndf() ) * rad;
				pts[i] = ( b2Vec2 ){ r * cosf( a ), r * sinf( a ) };
			}
			b2Hull h = b2ComputeHull( pts, n );
			if ( h.count == 0 )
			{
				continue;
			}
			float radius = ri( 3 ) == 0 ? rr( 0.02f, 0.3f ) : 0.0f;
			return b2MakePolygon( &h, radius );
		}
		else if ( kind == 4 )
		{
			return b2MakeBox( rr( 0.1f, 1.2f ), rr( 0.1f, 1.2f ) );
		}
		else if ( kind == 5 )
		{
			return b2MakeRoundedBox( rr( 0.1f, 1.2f ), rr( 0.1f, 1.2f ), rr( 0.02f, 0.3f ) );
		}
		else if ( kind == 6 )
		{
			return b2MakeOffsetBox( rr( 0.1f, 1.2f ), rr( 0.1f, 1.2f ), rvec( -0.5f, 0.5f ), rrot() );
		}
		else if ( kind == 7 )
		{
			return b2MakeOffsetRoundedBox( rr( 0.1f, 1.2f ), rr( 0.1f, 1.2f ), rvec( -0.5f, 0.5f ), rrot(), rr( 0.02f, 0.3f ) );
		}
		else
		{
			return b2MakeSquare( rr( 0.1f, 1.0f ) );
		}
	}
}

static Shape gen_shape( int kind )
{
	Shape s;
	memset( &s, 0, sizeof( s ) );
	s.kind = kind;
	switch ( kind )
	{
		case K_CIRCLE:
			s.c.center = rvec( -0.5f, 0.5f );
			s.c.radius = ri( 10 ) == 0 ? 0.0f : rr( 0.05f, 1.0f );
			break;

		case K_CAPSULE:
		{
			float a = rr( -B2_PI, B2_PI );
			float len = ri( 12 ) == 0 ? rr( 0.0f, 0.01f ) : rr( 0.1f, 2.0f );
			s.k.center1 = rvec( -0.5f, 0.5f );
			s.k.center2 = ( b2Vec2 ){ s.k.center1.x + len * cosf( a ), s.k.center1.y + len * sinf( a ) };
			s.k.radius = rr( 0.05f, 0.8f );
		}
		break;

		case K_SEGMENT:
		{
			float a = rr( -B2_PI, B2_PI );
			float len = rr( 0.2f, 3.0f );
			s.s.point1 = rvec( -1.0f, 1.0f );
			s.s.point2 = ( b2Vec2 ){ s.s.point1.x + len * cosf( a ), s.s.point1.y + len * sinf( a ) };
		}
		break;

		case K_POLYGON:
			s.p = gen_polygon();
			break;

		case K_CHAIN:
		{
			float a = rr( -B2_PI, B2_PI );
			float len = rr( 0.5f, 3.0f );
			b2Vec2 p1 = rvec( -1.0f, 1.0f );
			b2Vec2 p2 = { p1.x + len * cosf( a ), p1.y + len * sinf( a ) };
			float a1 = ri( 4 ) == 0 ? a : a + rr( -1.2f, 1.2f );
			float a2 = ri( 4 ) == 0 ? a : a + rr( -1.2f, 1.2f );
			float l1 = rr( 0.5f, 2.0f );
			float l2 = rr( 0.5f, 2.0f );
			s.h.ghost1 = ( b2Vec2 ){ p1.x - l1 * cosf( a1 ), p1.y - l1 * sinf( a1 ) };
			s.h.segment.point1 = p1;
			s.h.segment.point2 = p2;
			s.h.ghost2 = ( b2Vec2 ){ p2.x + l2 * cosf( a2 ), p2.y + l2 * sinf( a2 ) };
			s.h.chainId = 0;
		}
		break;
	}
	return s;
}

static b2AABB shape_aabb( const Shape* s )
{
	switch ( s->kind )
	{
		case K_CIRCLE:
			return b2ComputeCircleAABB( &s->c, b2Transform_identity );
		case K_CAPSULE:
			return b2ComputeCapsuleAABB( &s->k, b2Transform_identity );
		case K_SEGMENT:
			return b2ComputeSegmentAABB( &s->s, b2Transform_identity );
		case K_POLYGON:
			return b2ComputePolygonAABB( &s->p, b2Transform_identity );
		default:
			return b2ComputeSegmentAABB( &s->h.segment, b2Transform_identity );
	}
}

static void print_shape( int id, const Shape* s )
{
	switch ( s->kind )
	{
		case K_CIRCLE:
			tag( "circle" );
			pi_( id );
			pv( s->c.center );
			pf( s->c.radius );
			break;
		case K_CAPSULE:
			tag( "capsule" );
			pi_( id );
			pv( s->k.center1 );
			pv( s->k.center2 );
			pf( s->k.radius );
			break;
		case K_SEGMENT:
			tag( "segment" );
			pi_( id );
			pv( s->s.point1 );
			pv( s->s.point2 );
			break;
		case K_POLYGON:
			tag( "polygon" );
			pi_( id );
			ppoly( &s->p );
			break;
		default:
			tag( "chain" );
			pi_( id );
			pv( s->h.ghost1 );
			pv( s->h.segment.point1 );
			pv( s->h.segment.point2 );
			pv( s->h.ghost2 );
			pi_( s->h.chainId );
			break;
	}
	nl();
}

static void gen_tables( const int* kinds, int kindCount )
{
	for ( int ki = 0; ki < kindCount; ++ki )
	{
		int kind = kinds[ki];
		for ( int i = 0; i < NSH; ++i )
		{
			g_tab[kind][i] = gen_shape( kind );
			print_shape( i, &g_tab[kind][i] );
		}
	}
}

static b2Capsule capsule_of( const Shape* s )
{
	return s->k;
}

static b2ShapeProxy proxy_of( const Shape* s )
{
	switch ( s->kind )
	{
		case K_CIRCLE:
			return b2MakeProxy( &s->c.center, 1, s->c.radius );
		case K_CAPSULE:
		{
			b2Vec2 pts[2] = { s->k.center1, s->k.center2 };
			return b2MakeProxy( pts, 2, s->k.radius );
		}
		case K_SEGMENT:
		{
			b2Vec2 pts[2] = { s->s.point1, s->s.point2 };
			return b2MakeProxy( pts, 2, 0.0f );
		}
		case K_POLYGON:
			return b2MakeProxy( s->p.vertices, s->p.count, s->p.radius );
		default:
		{
			b2Vec2 pts[2] = { s->h.segment.point1, s->h.segment.point2 };
			return b2MakeProxy( pts, 2, 0.0f );
		}
	}
}

// A generic cloud proxy: point, capsule, triangle, box, random cloud.
static b2ShapeProxy gen_proxy( void )
{
	int kind = ri( 6 );
	b2Vec2 pts[8];
	int n = 1;
	float radius = ri( 3 ) == 0 ? 0.0f : rr( 0.02f, 0.6f );
	if ( kind == 0 )
	{
		pts[0] = rvec( -0.5f, 0.5f );
	}
	else if ( kind == 1 )
	{
		pts[0] = rvec( -1.0f, 1.0f );
		pts[1] = rvec( -1.0f, 1.0f );
		n = 2;
	}
	else if ( kind == 2 )
	{
		n = 3;
		for ( int i = 0; i < 3; ++i )
		{
			pts[i] = rvec( -1.0f, 1.0f );
		}
	}
	else if ( kind == 3 )
	{
		b2Polygon box = b2MakeOffsetBox( rr( 0.1f, 1.2f ), rr( 0.1f, 1.2f ), rvec( -0.3f, 0.3f ), rrot() );
		n = box.count;
		for ( int i = 0; i < n; ++i )
		{
			pts[i] = box.vertices[i];
		}
	}
	else
	{
		n = 3 + ri( 6 );
		b2Vec2 raw[8];
		for ( int i = 0; i < n; ++i )
		{
			raw[i] = rvec( -1.0f, 1.0f );
		}
		b2Hull h = b2ComputeHull( raw, n );
		if ( h.count > 0 )
		{
			n = h.count;
			for ( int i = 0; i < n; ++i )
			{
				pts[i] = h.points[i];
			}
		}
		else
		{
			for ( int i = 0; i < n; ++i )
			{
				pts[i] = raw[i];
			}
		}
	}
	return b2MakeProxy( pts, n, radius );
}

// ---------------------------------------------------------------------------------------------------------------
// Pose generator for pairs

static const float k_gaps[6] = { -0.01f, 0.0f, 0.004f, 0.01f, 0.02f, 0.03f };

static void gen_pose( int cls, b2AABB a, b2AABB b, b2Transform* xa, b2Transform* xb )
{
	xa->p = rvec( -1.0f, 1.0f );
	xa->q = rrot();
	switch ( cls )
	{
		case 0: // random, far to overlapping
			xb->p = rvec( -1.5f, 1.5f );
			xb->q = rrot();
			break;

		case 1: // deep overlap
			xb->p = ( b2Vec2 ){ xa->p.x + rr( -0.3f, 0.3f ), xa->p.y + rr( -0.3f, 0.3f ) };
			xb->q = rrot();
			break;

		case 2: // axis aligned, parallel faces, gap list
		case 3: // same with small relative rotation
		{
			xa->q = b2Rot_identity;
			xb->q = cls == 2 ? b2Rot_identity : b2MakeRot( rr( -0.1f, 0.1f ) );
			float gap = k_gaps[ri( 6 )];
			if ( ri( 2 ) == 0 )
			{
				float sep = ( a.upperBound.x - b.lowerBound.x ) + gap;
				xb->p = ( b2Vec2 ){ xa->p.x + sep, xa->p.y + rr( -0.5f, 0.5f ) };
			}
			else
			{
				float sep = ( a.upperBound.y - b.lowerBound.y ) + gap;
				xb->p = ( b2Vec2 ){ xa->p.x + rr( -0.5f, 0.5f ), xa->p.y + sep };
			}
		}
		break;

		case 4: // large world coordinates
		{
			b2Vec2 base = rvec( -1000.0f, 1000.0f );
			xa->p = base;
			xb->p = ( b2Vec2 ){ base.x + rr( -2.0f, 2.0f ), base.y + rr( -2.0f, 2.0f ) };
			xb->q = rrot();
		}
		break;

		case 5: // identical poses
			*xb = *xa;
			break;

		case 6: // multiples of 45 degrees
			xa->q = b2MakeRot( (float)( ri( 9 ) - 4 ) * 0.25f * B2_PI );
			xb->q = b2MakeRot( (float)( ri( 9 ) - 4 ) * 0.25f * B2_PI );
			xb->p = ( b2Vec2 ){ xa->p.x + rr( -1.2f, 1.2f ), xa->p.y + rr( -1.2f, 1.2f ) };
			break;

		default: // A at the origin, B at a moderate distance
			xa->p = b2Vec2_zero;
			xa->q = b2Rot_identity;
			{
				float ang = rr( -B2_PI, B2_PI );
				float d = rr( 0.2f, 1.6f );
				xb->p = ( b2Vec2 ){ d * cosf( ang ), d * sinf( ang ) };
			}
			xb->q = rrot();
			break;
	}
}

// ---------------------------------------------------------------------------------------------------------------
// Manifold pair dispatch

static b2Manifold collide_pair( const Shape* a, b2Transform xa, const Shape* b, b2Transform xb, b2SimplexCache* cache )
{
	switch ( a->kind )
	{
		case K_CIRCLE:
			return b2CollideCircles( &a->c, xa, &b->c, xb );
		case K_CAPSULE:
			if ( b->kind == K_CIRCLE )
			{
				return b2CollideCapsuleAndCircle( &a->k, xa, &b->c, xb );
			}
			return b2CollideCapsules( &a->k, xa, &b->k, xb );
		case K_SEGMENT:
			if ( b->kind == K_CIRCLE )
			{
				return b2CollideSegmentAndCircle( &a->s, xa, &b->c, xb );
			}
			if ( b->kind == K_CAPSULE )
			{
				return b2CollideSegmentAndCapsule( &a->s, xa, &b->k, xb );
			}
			return b2CollideSegmentAndPolygon( &a->s, xa, &b->p, xb );
		case K_POLYGON:
			if ( b->kind == K_CIRCLE )
			{
				return b2CollidePolygonAndCircle( &a->p, xa, &b->c, xb );
			}
			if ( b->kind == K_CAPSULE )
			{
				return b2CollidePolygonAndCapsule( &a->p, xa, &b->k, xb );
			}
			return b2CollidePolygons( &a->p, xa, &b->p, xb );
		default:
			if ( b->kind == K_CIRCLE )
			{
				return b2CollideChainSegmentAndCircle( &a->h, xa, &b->c, xb );
			}
			if ( b->kind == K_CAPSULE )
			{
				return b2CollideChainSegmentAndCapsule( &a->h, xa, &b->k, xb, cache );
			}
			return b2CollideChainSegmentAndPolygon( &a->h, xa, &b->p, xb, cache );
	}
}

static void run_pair( const char* name, int kindA, int kindB, int count )
{
	for ( int i = 0; i < count; ++i )
	{
		int ia = ri( NSH );
		int ib = ri( NSH );
		const Shape* a = &g_tab[kindA][ia];
		const Shape* b = &g_tab[kindB][ib];
		b2Transform xa, xb;
		gen_pose( i % 8, shape_aabb( a ), shape_aabb( b ), &xa, &xb );
		if ( ( kindA == K_SEGMENT || kindA == K_CHAIN ) && ( i % 8 ) < 4 )
		{
			// land B near the segment, on either side, so most records actually touch
			b2Vec2 p1 = kindA == K_SEGMENT ? a->s.point1 : a->h.segment.point1;
			b2Vec2 p2 = kindA == K_SEGMENT ? a->s.point2 : a->h.segment.point2;
			b2Vec2 e = b2Normalize( b2Sub( p2, p1 ) );
			b2Vec2 nrm = b2RightPerp( e );
			float t = rndf();
			float off = kindA == K_CHAIN ? rr( -0.15f, 0.7f ) : rr( -0.8f, 0.8f );
			b2Vec2 local = { p1.x + t * ( p2.x - p1.x ) + off * nrm.x, p1.y + t * ( p2.y - p1.y ) + off * nrm.y };
			xb.p = b2TransformPoint( xa, local );
		}

		b2SimplexCache cache = { 0 };
		b2Manifold m = collide_pair( a, xa, b, xb, &cache );

		tag( name );
		pi_( ia );
		pxf( xa );
		pi_( ib );
		pxf( xb );
		tag( " >" );
		pmanifold( &m );
		if ( kindA == K_CHAIN && kindB != K_CIRCLE )
		{
			// the cache is in/out: record it cold, then run again warm with the returned cache
			tag( " |" );
			pcache( &cache );
			b2SimplexCache warm = cache;
			b2Manifold m2 = collide_pair( a, xa, b, xb, &warm );
			tag( " >" );
			pmanifold( &m2 );
			tag( " |" );
			pcache( &warm );
		}
		nl();
	}
}

static void write_manifold_circles( const char* dir )
{
	out = open_out( dir, "manifold-circles.txt" );
	seed_rng( 0x2001 );
	tag( "# Box2D v3.1.1 manifold recording: circle second shape. Records: <name> idA xfA idB xfB > manifold\n" );
	tag( "# xf = px py c s ; manifold = pointCount nx ny then per point: point anchorA anchorB separation id\n" );
	int kinds[] = { K_CIRCLE, K_CAPSULE, K_SEGMENT, K_POLYGON, K_CHAIN };
	gen_tables( kinds, 5 );
	run_pair( "circles", K_CIRCLE, K_CIRCLE, 240 );
	run_pair( "capsule-circle", K_CAPSULE, K_CIRCLE, 240 );
	run_pair( "polygon-circle", K_POLYGON, K_CIRCLE, 240 );
	run_pair( "segment-circle", K_SEGMENT, K_CIRCLE, 240 );
	run_pair( "chain-circle", K_CHAIN, K_CIRCLE, 240 );
	fclose( out );
}

static void write_manifold_capsules( const char* dir )
{
	out = open_out( dir, "manifold-capsules.txt" );
	seed_rng( 0x2002 );
	tag( "# Box2D v3.1.1 manifold recording: capsule second shape. Chain records add: | cacheOut > manifoldWarm | cacheWarm\n" );
	tag( "# cache = count indexA[3] indexB[3]\n" );
	int kinds[] = { K_CAPSULE, K_SEGMENT, K_POLYGON, K_CHAIN };
	gen_tables( kinds, 4 );
	run_pair( "capsules", K_CAPSULE, K_CAPSULE, 400 );
	run_pair( "segment-capsule", K_SEGMENT, K_CAPSULE, 320 );
	run_pair( "polygon-capsule", K_POLYGON, K_CAPSULE, 400 );
	run_pair( "chain-capsule", K_CHAIN, K_CAPSULE, 320 );
	fclose( out );
}

static void write_manifold_polygons( const char* dir )
{
	out = open_out( dir, "manifold-polygons.txt" );
	seed_rng( 0x2003 );
	tag( "# Box2D v3.1.1 manifold recording: polygon second shape. Chain records add: | cacheOut > manifoldWarm | cacheWarm\n" );
	int kinds[] = { K_SEGMENT, K_POLYGON, K_CHAIN };
	gen_tables( kinds, 3 );
	run_pair( "polygons", K_POLYGON, K_POLYGON, 800 );
	run_pair( "segment-polygon", K_SEGMENT, K_POLYGON, 320 );
	run_pair( "chain-polygon", K_CHAIN, K_POLYGON, 320 );
	fclose( out );
}

// ---------------------------------------------------------------------------------------------------------------
// math.txt

static void write_math( const char* dir )
{
	out = open_out( dir, "math.txt" );
	seed_rng( 0x1001 );
	tag( "# Box2D v3.1.1 math recording. Records: <name> inputs > outputs\n" );

	// atan2
	{
		float special[] = { 0.0f, 1.0f, -1.0f, 1e-6f, -1e-6f, 1e6f, -1e6f, 0.5f, -0.5f };
		int ns = (int)( sizeof( special ) / sizeof( special[0] ) );
		for ( int i = 0; i < ns; ++i )
		{
			for ( int j = 0; j < ns; ++j )
			{
				tag( "atan2" );
				pf( special[i] );
				pf( special[j] );
				tag( " >" );
				pf( b2Atan2( special[i], special[j] ) );
				nl();
			}
		}
		for ( int i = 0; i < 1200; ++i )
		{
			float scale = ( i % 3 == 0 ) ? 100.0f : ( i % 3 == 1 ? 1.0f : 0.01f );
			float y = rr( -1.0f, 1.0f ) * scale;
			float x = rr( -1.0f, 1.0f ) * scale;
			tag( "atan2" );
			pf( y );
			pf( x );
			tag( " >" );
			pf( b2Atan2( y, x ) );
			nl();
		}
	}

	// cos/sin and make rot
	{
		float special[] = { 0.0f, B2_PI, -B2_PI, 0.5f * B2_PI, -0.5f * B2_PI, 0.25f * B2_PI, 2.0f * B2_PI, -2.0f * B2_PI, 100.0f, -100.0f };
		for ( int i = 0; i < 450 + 10; ++i )
		{
			float r = i < 10 ? special[i] : rr( -20.0f, 20.0f );
			b2CosSin cs = b2ComputeCosSin( r );
			tag( "cossin" );
			pf( r );
			tag( " >" );
			pf( cs.cosine );
			pf( cs.sine );
			nl();
			b2Rot q = b2MakeRot( r );
			tag( "makerot" );
			pf( r );
			tag( " >" );
			prot( q );
			nl();
			tag( "unwind" );
			pf( r );
			tag( " >" );
			pf( b2UnwindAngle( r ) );
			nl();
		}
	}

	// rotations
	for ( int i = 0; i < 220; ++i )
	{
		b2Rot a = rrot();
		b2Rot b = rrot();
		float da = rr( -0.5f, 0.5f );
		float t = rr( 0.0f, 1.0f );
		float h = rr( 0.001f, 0.1f );

		tag( "relangle" );
		prot( b );
		prot( a );
		tag( " >" );
		pf( b2RelativeAngle( b, a ) );
		nl();

		tag( "integrate" );
		prot( a );
		pf( da );
		tag( " >" );
		prot( b2IntegrateRotation( a, da ) );
		nl();

		tag( "nlerp" );
		prot( a );
		prot( b );
		pf( t );
		tag( " >" );
		prot( b2NLerp( a, b, t ) );
		nl();

		tag( "angvel" );
		prot( a );
		prot( b );
		pf( 1.0f / h );
		tag( " >" );
		pf( b2ComputeAngularVelocity( a, b, 1.0f / h ) );
		nl();

		tag( "mulrot" );
		prot( a );
		prot( b );
		tag( " >" );
		prot( b2MulRot( a, b ) );
		nl();

		tag( "invmulrot" );
		prot( a );
		prot( b );
		tag( " >" );
		prot( b2InvMulRot( a, b ) );
		nl();

		b2Rot raw = { a.c * rr( 0.5f, 2.0f ), a.s * rr( 0.5f, 2.0f ) };
		tag( "normalizerot" );
		prot( raw );
		tag( " >" );
		prot( b2NormalizeRot( raw ) );
		nl();
	}

	// rotation between unit vectors
	for ( int i = 0; i < 400; ++i )
	{
		float a1 = rr( -B2_PI, B2_PI );
		float a2 = i % 5 == 0 ? a1 + rr( -0.01f, 0.01f ) : rr( -B2_PI, B2_PI );
		b2Vec2 v1 = { cosf( a1 ), sinf( a1 ) };
		b2Vec2 v2 = { cosf( a2 ), sinf( a2 ) };
		v1 = b2Normalize( v1 );
		v2 = b2Normalize( v2 );
		tag( "rotbetween" );
		pv( v1 );
		pv( v2 );
		tag( " >" );
		prot( b2ComputeRotationBetweenUnitVectors( v1, v2 ) );
		nl();
	}

	// vector and transform helpers
	for ( int i = 0; i < 160; ++i )
	{
		b2Vec2 v = rvec( -10.0f, 10.0f );
		b2Vec2 w = rvec( -10.0f, 10.0f );
		b2Transform a = { rvec( -50.0f, 50.0f ), rrot() };
		b2Transform b = { rvec( -50.0f, 50.0f ), rrot() };

		tag( "normalize" );
		pv( v );
		tag( " >" );
		pv( b2Normalize( v ) );
		nl();

		float len;
		b2Vec2 n = b2GetLengthAndNormalize( &len, v );
		tag( "lengthnormalize" );
		pv( v );
		tag( " >" );
		pf( len );
		pv( n );
		nl();

		tag( "mulxf" );
		pxf( a );
		pxf( b );
		tag( " >" );
		pxf( b2MulTransforms( a, b ) );
		nl();

		tag( "invmulxf" );
		pxf( a );
		pxf( b );
		tag( " >" );
		pxf( b2InvMulTransforms( a, b ) );
		nl();

		tag( "xfpoint" );
		pxf( a );
		pv( v );
		tag( " >" );
		pv( b2TransformPoint( a, v ) );
		nl();

		tag( "invxfpoint" );
		pxf( a );
		pv( v );
		tag( " >" );
		pv( b2InvTransformPoint( a, v ) );
		nl();

		tag( "lerp" );
		pv( v );
		pv( w );
		pf( 0.37f );
		tag( " >" );
		pv( b2Lerp( v, w, 0.37f ) );
		nl();
	}

	fclose( out );
}

// ---------------------------------------------------------------------------------------------------------------
// geometry.txt

static void write_geometry( const char* dir )
{
	out = open_out( dir, "geometry.txt" );
	seed_rng( 0x3001 );
	tag( "# Box2D v3.1.1 geometry recording. Shape tables first, then records: <name> inputs > outputs\n" );
	tag( "# cast output = hit nx ny px py fraction iterations ; polygon = count radius cx cy vertices normals\n" );
	int kinds[] = { K_CIRCLE, K_CAPSULE, K_SEGMENT, K_POLYGON };
	gen_tables( kinds, 4 );

	// mass and aabb
	for ( int kind = K_CIRCLE; kind <= K_POLYGON; ++kind )
	{
		for ( int i = 0; i < NSH; ++i )
		{
			const Shape* s = &g_tab[kind][i];
			float density = ( i % 4 == 0 ) ? 1.0f : rr( 0.1f, 5.0f );
			b2Transform xf = { rvec( -20.0f, 20.0f ), rrot() };
			if ( i % 5 == 0 )
			{
				xf = b2Transform_identity;
			}
			if ( kind != K_SEGMENT )
			{
				b2MassData md;
				const char* name;
				if ( kind == K_CIRCLE )
				{
					md = b2ComputeCircleMass( &s->c, density );
					name = "mass-circle";
				}
				else if ( kind == K_CAPSULE )
				{
					md = b2ComputeCapsuleMass( &s->k, density );
					name = "mass-capsule";
				}
				else
				{
					md = b2ComputePolygonMass( &s->p, density );
					name = "mass-polygon";
				}
				tag( name );
				pi_( i );
				pf( density );
				tag( " >" );
				pf( md.mass );
				pv( md.center );
				pf( md.rotationalInertia );
				nl();
			}

			b2AABB bb;
			const char* aname;
			if ( kind == K_CIRCLE )
			{
				bb = b2ComputeCircleAABB( &s->c, xf );
				aname = "aabb-circle";
			}
			else if ( kind == K_CAPSULE )
			{
				bb = b2ComputeCapsuleAABB( &s->k, xf );
				aname = "aabb-capsule";
			}
			else if ( kind == K_SEGMENT )
			{
				bb = b2ComputeSegmentAABB( &s->s, xf );
				aname = "aabb-segment";
			}
			else
			{
				bb = b2ComputePolygonAABB( &s->p, xf );
				aname = "aabb-polygon";
			}
			tag( aname );
			pi_( i );
			pxf( xf );
			tag( " >" );
			paabb( bb );
			nl();
		}
	}

	// point in shape
	for ( int kind = K_CIRCLE; kind <= K_POLYGON; ++kind )
	{
		if ( kind == K_SEGMENT )
		{
			continue;
		}
		for ( int n = 0; n < 240; ++n )
		{
			int i = ri( NSH );
			const Shape* s = &g_tab[kind][i];
			b2Vec2 p = rvec( -2.0f, 2.0f );
			bool inside;
			const char* name;
			if ( kind == K_CIRCLE )
			{
				inside = b2PointInCircle( p, &s->c );
				name = "pointin-circle";
			}
			else if ( kind == K_CAPSULE )
			{
				inside = b2PointInCapsule( p, &s->k );
				name = "pointin-capsule";
			}
			else
			{
				inside = b2PointInPolygon( p, &s->p );
				name = "pointin-polygon";
			}
			tag( name );
			pi_( i );
			pv( p );
			tag( " >" );
			pi_( inside ? 1 : 0 );
			nl();
		}
	}

	// ray casts
	for ( int kind = K_CIRCLE; kind <= K_POLYGON; ++kind )
	{
		for ( int n = 0; n < 300; ++n )
		{
			int i = ri( NSH );
			const Shape* s = &g_tab[kind][i];
			b2RayCastInput in;
			in.origin = ( n % 10 == 0 ) ? rvec( -0.3f, 0.3f ) : rvec( -3.0f, 3.0f );
			b2Vec2 target = rvec( -1.0f, 1.0f );
			in.translation = ( b2Vec2 ){ target.x - in.origin.x, target.y - in.origin.y };
			if ( n % 7 == 0 )
			{
				in.translation = ( b2Vec2 ){ 1.0f * ( ri( 2 ) ? 1.0f : -1.0f ) * rr( 1.0f, 5.0f ), 0.0f };
			}
			in.maxFraction = ( n % 4 == 0 ) ? rr( 0.2f, 1.5f ) : 1.0f;

			b2CastOutput co;
			const char* name;
			int oneSided = 0;
			if ( kind == K_CIRCLE )
			{
				co = b2RayCastCircle( &in, &s->c );
				name = "ray-circle";
			}
			else if ( kind == K_CAPSULE )
			{
				co = b2RayCastCapsule( &in, &s->k );
				name = "ray-capsule";
			}
			else if ( kind == K_SEGMENT )
			{
				oneSided = ri( 2 );
				co = b2RayCastSegment( &in, &s->s, oneSided != 0 );
				name = "ray-segment";
			}
			else
			{
				co = b2RayCastPolygon( &in, &s->p );
				name = "ray-polygon";
			}
			tag( name );
			pi_( i );
			if ( kind == K_SEGMENT )
			{
				pi_( oneSided );
			}
			pv( in.origin );
			pv( in.translation );
			pf( in.maxFraction );
			tag( " >" );
			pcast( &co );
			nl();
		}
	}

	// shape casts
	for ( int kind = K_CIRCLE; kind <= K_POLYGON; ++kind )
	{
		for ( int n = 0; n < 240; ++n )
		{
			int i = ri( NSH );
			const Shape* s = &g_tab[kind][i];
			b2ShapeCastInput in;
			memset( &in, 0, sizeof( in ) );
			in.proxy = gen_proxy();
			// move the proxy away from the shape then translate back toward it
			b2Vec2 off = rvec( -3.0f, 3.0f );
			for ( int j = 0; j < in.proxy.count; ++j )
			{
				in.proxy.points[j] = b2Add( in.proxy.points[j], off );
			}
			b2Vec2 target = rvec( -1.0f, 1.0f );
			in.translation = ( b2Vec2 ){ target.x - off.x, target.y - off.y };
			in.maxFraction = ( n % 4 == 0 ) ? rr( 0.2f, 1.2f ) : 1.0f;
			in.canEncroach = ri( 2 ) != 0;

			b2CastOutput co;
			const char* name;
			if ( kind == K_CIRCLE )
			{
				co = b2ShapeCastCircle( &in, &s->c );
				name = "shapecast-circle";
			}
			else if ( kind == K_CAPSULE )
			{
				co = b2ShapeCastCapsule( &in, &s->k );
				name = "shapecast-capsule";
			}
			else if ( kind == K_SEGMENT )
			{
				co = b2ShapeCastSegment( &in, &s->s );
				name = "shapecast-segment";
			}
			else
			{
				co = b2ShapeCastPolygon( &in, &s->p );
				name = "shapecast-polygon";
			}
			tag( name );
			pi_( i );
			pproxy( &in.proxy );
			pv( in.translation );
			pf( in.maxFraction );
			pi_( in.canEncroach ? 1 : 0 );
			tag( " >" );
			pcast( &co );
			nl();
		}
	}

	// polygon construction
	for ( int n = 0; n < 40; ++n )
	{
		float hw = rr( 0.05f, 2.0f );
		float hh = rr( 0.05f, 2.0f );
		float radius = rr( 0.01f, 0.5f );
		b2Vec2 c = rvec( -2.0f, 2.0f );
		b2Rot q = rrot();

		b2Polygon p = b2MakeSquare( hw );
		tag( "makesquare" );
		pf( hw );
		tag( " >" );
		ppoly( &p );
		nl();

		p = b2MakeBox( hw, hh );
		tag( "makebox" );
		pf( hw );
		pf( hh );
		tag( " >" );
		ppoly( &p );
		nl();

		p = b2MakeRoundedBox( hw, hh, radius );
		tag( "makeroundedbox" );
		pf( hw );
		pf( hh );
		pf( radius );
		tag( " >" );
		ppoly( &p );
		nl();

		p = b2MakeOffsetBox( hw, hh, c, q );
		tag( "makeoffsetbox" );
		pf( hw );
		pf( hh );
		pv( c );
		prot( q );
		tag( " >" );
		ppoly( &p );
		nl();

		p = b2MakeOffsetRoundedBox( hw, hh, c, q, radius );
		tag( "makeoffsetroundedbox" );
		pf( hw );
		pf( hh );
		pv( c );
		prot( q );
		pf( radius );
		tag( " >" );
		ppoly( &p );
		nl();

		b2Transform xf = { rvec( -10.0f, 10.0f ), rrot() };
		int id = ri( NSH );
		b2Polygon t = b2TransformPolygon( xf, &g_tab[K_POLYGON][id].p );
		tag( "transformpolygon" );
		pxf( xf );
		pi_( id );
		tag( " >" );
		ppoly( &t );
		nl();
	}

	// aabb ray cast
	for ( int n = 0; n < 300; ++n )
	{
		b2AABB bb;
		bb.lowerBound = rvec( -2.0f, 0.0f );
		bb.upperBound = ( b2Vec2 ){ bb.lowerBound.x + rr( 0.1f, 3.0f ), bb.lowerBound.y + rr( 0.1f, 3.0f ) };
		b2Vec2 p1 = rvec( -4.0f, 4.0f );
		b2Vec2 p2 = rvec( -4.0f, 4.0f );
		if ( n % 6 == 0 )
		{
			p2.y = p1.y;
		}
		if ( n % 9 == 0 )
		{
			p2.x = p1.x;
		}
		b2CastOutput co = b2AABB_RayCast( bb, p1, p2 );
		tag( "aabbray" );
		paabb( bb );
		pv( p1 );
		pv( p2 );
		tag( " >" );
		pcast( &co );
		nl();
	}

	// mover collide planes
	for ( int kind = K_CIRCLE; kind <= K_POLYGON; ++kind )
	{
		for ( int n = 0; n < 200; ++n )
		{
			int i = ri( NSH );
			const Shape* s = &g_tab[kind][i];
			b2Capsule mover;
			mover.center1 = rvec( -1.5f, 1.5f );
			mover.center2 = ( b2Vec2 ){ mover.center1.x + rr( -0.2f, 0.2f ), mover.center1.y + rr( 0.3f, 1.2f ) };
			mover.radius = rr( 0.1f, 0.5f );
			b2PlaneResult pr;
			const char* name;
			if ( kind == K_CIRCLE )
			{
				pr = b2CollideMoverAndCircle( &s->c, &mover );
				name = "mover-circle";
			}
			else if ( kind == K_CAPSULE )
			{
				pr = b2CollideMoverAndCapsule( &s->k, &mover );
				name = "mover-capsule";
			}
			else if ( kind == K_SEGMENT )
			{
				pr = b2CollideMoverAndSegment( &s->s, &mover );
				name = "mover-segment";
			}
			else
			{
				pr = b2CollideMoverAndPolygon( &s->p, &mover );
				name = "mover-polygon";
			}
			tag( name );
			pi_( i );
			pv( mover.center1 );
			pv( mover.center2 );
			pf( mover.radius );
			tag( " >" );
			pi_( pr.hit ? 1 : 0 );
			pv( pr.plane.normal );
			pf( pr.plane.offset );
			pv( pr.point );
			nl();
		}
	}

	fclose( out );
}

// ---------------------------------------------------------------------------------------------------------------
// hull.txt

static void write_hull( const char* dir )
{
	out = open_out( dir, "hull.txt" );
	seed_rng( 0x4001 );
	tag( "# Box2D v3.1.1 hull recording. hull: n points > count points valid [> polygon polygonOffset polygonOffsetRounded]\n" );
	tag( "# the optional polygons are b2MakePolygon(hull, radius), b2MakeOffsetPolygon(hull, pos, rot), b2MakeOffsetRoundedPolygon(hull, pos, rot, radius), inputs after the hull\n" );

	for ( int n = 0; n < 520; ++n )
	{
		int cls = n % 9;
		b2Vec2 pts[24];
		int count = 0;
		switch ( cls )
		{
			case 0: // plain random cloud
				count = 3 + ri( 6 );
				for ( int i = 0; i < count; ++i )
				{
					pts[i] = rvec( -1.0f, 1.0f );
				}
				break;

			case 1: // too many points
				count = 9 + ri( 8 );
				for ( int i = 0; i < count; ++i )
				{
					pts[i] = rvec( -1.0f, 1.0f );
				}
				break;

			case 2: // collinear
			{
				count = 3 + ri( 4 );
				b2Vec2 o = rvec( -1.0f, 1.0f );
				b2Vec2 d = rvec( -1.0f, 1.0f );
				for ( int i = 0; i < count; ++i )
				{
					float t = rr( -1.0f, 1.0f );
					pts[i] = ( b2Vec2 ){ o.x + t * d.x, o.y + t * d.y };
				}
			}
			break;

			case 3: // duplicates and near duplicates
			{
				count = 4 + ri( 5 );
				for ( int i = 0; i < count; ++i )
				{
					if ( i >= 2 && ri( 2 ) == 0 )
					{
						pts[i] = ( b2Vec2 ){ pts[i - 2].x + rr( -0.002f, 0.002f ), pts[i - 2].y + rr( -0.002f, 0.002f ) };
					}
					else
					{
						pts[i] = rvec( -1.0f, 1.0f );
					}
				}
			}
			break;

			case 4: // small grid with collinear edge points
			{
				int w = 2 + ri( 2 );
				int h = 2;
				count = 0;
				for ( int y = 0; y < h; ++y )
				{
					for ( int x = 0; x < w; ++x )
					{
						pts[count++] = ( b2Vec2 ){ (float)x * 0.5f, (float)y * 0.5f };
					}
				}
			}
			break;

			case 5: // one or two points
				count = 1 + ri( 2 );
				for ( int i = 0; i < count; ++i )
				{
					pts[i] = rvec( -1.0f, 1.0f );
				}
				break;

			case 6: // points on a circle, all extreme
			{
				count = 3 + ri( 6 );
				float r = rr( 0.3f, 2.0f );
				float a0 = rr( -B2_PI, B2_PI );
				for ( int i = 0; i < count; ++i )
				{
					float a = a0 + 2.0f * B2_PI * (float)i / (float)count;
					pts[i] = ( b2Vec2 ){ r * cosf( a ), r * sinf( a ) };
				}
			}
			break;

			case 7: // tiny cluster, closer than the linear slop
				count = 3 + ri( 4 );
				for ( int i = 0; i < count; ++i )
				{
					pts[i] = rvec( -0.002f, 0.002f );
				}
				break;

			default: // large coordinates
				count = 3 + ri( 6 );
				for ( int i = 0; i < count; ++i )
				{
					pts[i] = rvec( -1000.0f, 1000.0f );
				}
				break;
		}

		b2Hull h = b2ComputeHull( pts, count );
		tag( "hull" );
		pi_( count );
		for ( int i = 0; i < count; ++i )
		{
			pv( pts[i] );
		}
		tag( " >" );
		pi_( h.count );
		for ( int i = 0; i < h.count; ++i )
		{
			pv( h.points[i] );
		}
		pi_( b2ValidateHull( &h ) ? 1 : 0 );
		if ( h.count >= 3 && n % 4 == 0 )
		{
			float radius = rr( 0.01f, 0.3f );
			b2Vec2 pos = rvec( -2.0f, 2.0f );
			b2Rot rot = rrot();
			b2Polygon p0 = b2MakePolygon( &h, radius );
			b2Polygon p1 = b2MakeOffsetPolygon( &h, pos, rot );
			b2Polygon p2 = b2MakeOffsetRoundedPolygon( &h, pos, rot, radius );
			tag( " >" );
			pf( radius );
			pv( pos );
			prot( rot );
			ppoly( &p0 );
			ppoly( &p1 );
			ppoly( &p2 );
		}
		nl();
	}

	fclose( out );
}

// ---------------------------------------------------------------------------------------------------------------
// distance.txt: segment distance, shape distance, shape cast pair, time of impact

static b2Sweep gen_sweep( int mode )
{
	b2Sweep s;
	s.localCenter = rvec( -0.3f, 0.3f );
	s.c1 = rvec( -2.0f, 2.0f );
	float a1 = rr( -B2_PI, B2_PI );
	s.q1 = b2MakeRot( a1 );
	switch ( mode )
	{
		case 0: // static
			s.c2 = s.c1;
			s.q2 = s.q1;
			break;
		case 1: // translating
			s.c2 = ( b2Vec2 ){ s.c1.x + rr( -8.0f, 8.0f ), s.c1.y + rr( -8.0f, 8.0f ) };
			s.q2 = s.q1;
			break;
		case 2: // rotating and translating
			s.c2 = ( b2Vec2 ){ s.c1.x + rr( -4.0f, 4.0f ), s.c1.y + rr( -4.0f, 4.0f ) };
			s.q2 = b2MakeRot( a1 + rr( -1.5f, 1.5f ) );
			break;
		default: // rotating only
			s.c2 = s.c1;
			s.q2 = b2MakeRot( a1 + rr( -1.5f, 1.5f ) );
			break;
	}
	return s;
}

static void psweep( const b2Sweep* s )
{
	pv( s->localCenter );
	pv( s->c1 );
	pv( s->c2 );
	prot( s->q1 );
	prot( s->q2 );
}

static void write_distance( const char* dir )
{
	out = open_out( dir, "distance.txt" );
	seed_rng( 0x5001 );
	tag( "# Box2D v3.1.1 distance recording. Records: <name> inputs > outputs\n" );
	tag( "# proxy = count radius points ; cache = count indexA[3] indexB[3]\n" );

	// segment distance
	for ( int n = 0; n < 1000; ++n )
	{
		b2Vec2 p1 = rvec( -2.0f, 2.0f );
		b2Vec2 q1 = rvec( -2.0f, 2.0f );
		b2Vec2 p2 = rvec( -2.0f, 2.0f );
		b2Vec2 q2 = rvec( -2.0f, 2.0f );
		switch ( n % 8 )
		{
			case 1: // first segment degenerate
				q1 = p1;
				break;
			case 2: // second segment degenerate
				q2 = p2;
				break;
			case 3: // both degenerate
				q1 = p1;
				q2 = p2;
				break;
			case 4: // parallel
				q2 =( b2Vec2 ){ p2.x + ( q1.x - p1.x ), p2.y + ( q1.y - p1.y ) };
				break;
			case 5: // collinear
				p2 = ( b2Vec2 ){ p1.x + 2.0f * ( q1.x - p1.x ), p1.y + 2.0f * ( q1.y - p1.y ) };
				q2 = ( b2Vec2 ){ p1.x + 3.0f * ( q1.x - p1.x ), p1.y + 3.0f * ( q1.y - p1.y ) };
				break;
			case 6: // crossing
				p2 = ( b2Vec2 ){ 0.5f * ( p1.x + q1.x ) + 0.5f * ( q1.y - p1.y ), 0.5f * ( p1.y + q1.y ) - 0.5f * ( q1.x - p1.x ) };
				q2 = ( b2Vec2 ){ 0.5f * ( p1.x + q1.x ) - 0.5f * ( q1.y - p1.y ), 0.5f * ( p1.y + q1.y ) + 0.5f * ( q1.x - p1.x ) };
				break;
			default:
				break;
		}
		b2SegmentDistanceResult r = b2SegmentDistance( p1, q1, p2, q2 );
		tag( "segdist" );
		pv( p1 );
		pv( q1 );
		pv( p2 );
		pv( q2 );
		tag( " >" );
		pv( r.closest1 );
		pv( r.closest2 );
		pf( r.fraction1 );
		pf( r.fraction2 );
		pf( r.distanceSquared );
		nl();
	}

	// make proxy with offset
	for ( int n = 0; n < 60; ++n )
	{
		b2Polygon p = gen_polygon();
		b2Vec2 pos = rvec( -3.0f, 3.0f );
		b2Rot rot = rrot();
		b2ShapeProxy sp = b2MakeOffsetProxy( p.vertices, p.count, p.radius, pos, rot );
		tag( "makeoffsetproxy" );
		pi_( p.count );
		pf( p.radius );
		for ( int i = 0; i < p.count; ++i )
		{
			pv( p.vertices[i] );
		}
		pv( pos );
		prot( rot );
		tag( " >" );
		pproxy( &sp );
		nl();
	}

	fclose( out );
	out = open_out( dir, "shapedist.txt" );
	tag( "# Box2D v3.1.1 shape distance recording: shapedist useRadii proxyA proxyB xfA xfB cacheIn > pointA pointB normal distance iterations simplexCount cacheOut. Each scene is recorded cold then warm (cache and pose carried over).\n" );
	// shape distance, cold then warm
	for ( int n = 0; n < 350; ++n )
	{
		b2DistanceInput in;
		memset( &in, 0, sizeof( in ) );
		in.proxyA = gen_proxy();
		in.proxyB = gen_proxy();
		in.transformA.p = rvec( -1.0f, 1.0f );
		in.transformA.q = ( n % 5 == 0 ) ? b2Rot_identity : rrot();
		float dists[] = { 0.05f, 0.3f, 1.0f, 3.0f, 10.0f, 0.0f };
		float d = dists[n % 6];
		float ang = rr( -B2_PI, B2_PI );
		in.transformB.p = ( b2Vec2 ){ in.transformA.p.x + d * cosf( ang ), in.transformA.p.y + d * sinf( ang ) };
		in.transformB.q = ( n % 7 == 0 ) ? b2Rot_identity : rrot();
		in.useRadii = ri( 2 ) != 0;

		b2SimplexCache cache = { 0 };
		for ( int pass = 0; pass < 2; ++pass )
		{
			b2SimplexCache cacheIn = cache;
			b2DistanceOutput o = b2ShapeDistance( &in, &cache, NULL, 0 );
			tag( "shapedist" );
			pi_( in.useRadii ? 1 : 0 );
			pproxy( &in.proxyA );
			pproxy( &in.proxyB );
			pxf( in.transformA );
			pxf( in.transformB );
			pcache( &cacheIn );
			tag( " >" );
			pv( o.pointA );
			pv( o.pointB );
			pv( o.normal );
			pf( o.distance );
			pi_( o.iterations );
			pi_( o.simplexCount );
			pcache( &cache );
			nl();
			// perturb B for the warm start
			in.transformB.p = ( b2Vec2 ){ in.transformB.p.x + rr( -0.05f, 0.05f ), in.transformB.p.y + rr( -0.05f, 0.05f ) };
			in.transformB.q = b2IntegrateRotation( in.transformB.q, rr( -0.05f, 0.05f ) );
		}
	}

	fclose( out );
	out = open_out( dir, "shapecast.txt" );
	tag( "# Box2D v3.1.1 pair shape cast and sweep transform recording.\n" );
	// shape cast pair
	for ( int n = 0; n < 500; ++n )
	{
		b2ShapeCastPairInput in;
		memset( &in, 0, sizeof( in ) );
		in.proxyA = gen_proxy();
		in.proxyB = gen_proxy();
		in.transformA.p = rvec( -1.0f, 1.0f );
		in.transformA.q = ( n % 5 == 0 ) ? b2Rot_identity : rrot();
		float ang = rr( -B2_PI, B2_PI );
		float d = rr( 0.0f, 5.0f );
		in.transformB.p = ( b2Vec2 ){ in.transformA.p.x + d * cosf( ang ), in.transformA.p.y + d * sinf( ang ) };
		in.transformB.q = ( n % 7 == 0 ) ? b2Rot_identity : rrot();
		float tl = rr( 0.5f, 8.0f );
		float ta = ( n % 3 == 0 ) ? ang + B2_PI + rr( -0.3f, 0.3f ) : rr( -B2_PI, B2_PI );
		in.translationB = ( b2Vec2 ){ tl * cosf( ta ), tl * sinf( ta ) };
		in.maxFraction = ( n % 4 == 0 ) ? rr( 0.2f, 1.0f ) : 1.0f;
		in.canEncroach = ri( 2 ) != 0;
		b2CastOutput co = b2ShapeCast( &in );
		tag( "shapecastpair" );
		pproxy( &in.proxyA );
		pproxy( &in.proxyB );
		pxf( in.transformA );
		pxf( in.transformB );
		pv( in.translationB );
		pf( in.maxFraction );
		pi_( in.canEncroach ? 1 : 0 );
		tag( " >" );
		pcast( &co );
		nl();
	}

	// sweep transform
	for ( int n = 0; n < 200; ++n )
	{
		b2Sweep s = gen_sweep( n % 4 );
		float t = ( n % 10 == 0 ) ? 0.0f : ( n % 10 == 1 ? 1.0f : rr( 0.0f, 1.0f ) );
		b2Transform xf = b2GetSweepTransform( &s, t );
		tag( "sweepxf" );
		psweep( &s );
		pf( t );
		tag( " >" );
		pxf( xf );
		nl();
	}

	fclose( out );
	out = open_out( dir, "toi.txt" );
	tag( "# Box2D v3.1.1 time of impact recording: toi proxyA proxyB sweepA sweepB maxFraction > state fraction. sweep = localCenter c1 c2 q1 q2. state 0 unknown 1 failed 2 overlapped 3 hit 4 separated.\n" );
	// time of impact
	for ( int n = 0; n < 650; ++n )
	{
		b2TOIInput in;
		memset( &in, 0, sizeof( in ) );
		if ( n % 9 == 0 )
		{
			// thin wall and small fast body: tunnelling check
			b2Polygon wall = b2MakeBox( rr( 0.02f, 0.1f ), rr( 1.0f, 3.0f ) );
			in.proxyA = b2MakeProxy( wall.vertices, wall.count, wall.radius );
			b2Vec2 c = { 0.0f, 0.0f };
			in.proxyB = b2MakeProxy( &c, 1, rr( 0.05f, 0.3f ) );
		}
		else
		{
			in.proxyA = gen_proxy();
			in.proxyB = gen_proxy();
		}
		in.sweepA = gen_sweep( n % 9 == 0 ? 0 : ( n % 3 == 0 ? 0 : ri( 4 ) ) );
		in.sweepB = gen_sweep( n % 9 == 0 ? 1 : ri( 4 ) );
		if ( n % 9 == 0 )
		{
			in.sweepA.localCenter = b2Vec2_zero;
			in.sweepA.c1 = in.sweepA.c2 = b2Vec2_zero;
			in.sweepB.localCenter = b2Vec2_zero;
			in.sweepB.c1 = ( b2Vec2 ){ -6.0f, rr( -1.0f, 1.0f ) };
			in.sweepB.c2 = ( b2Vec2 ){ 6.0f, rr( -1.0f, 1.0f ) };
		}
		in.maxFraction = ( n % 5 == 0 ) ? rr( 0.3f, 1.0f ) : 1.0f;
		b2TOIOutput o = b2TimeOfImpact( &in );
		tag( "toi" );
		pproxy( &in.proxyA );
		pproxy( &in.proxyB );
		psweep( &in.sweepA );
		psweep( &in.sweepB );
		pf( in.maxFraction );
		tag( " >" );
		pi_( (int)o.state );
		pf( o.fraction );
		nl();
	}

	fclose( out );
}

// ---------------------------------------------------------------------------------------------------------------
// mover.txt

static void write_mover( const char* dir )
{
	out = open_out( dir, "mover.txt" );
	seed_rng( 0x6001 );
	tag( "# Box2D v3.1.1 mover recording.\n" );
	tag( "# solve: targetX targetY count (nx ny offset pushLimit clipVelocity)* > tx ty iterations push*\n" );
	tag( "# clip: vx vy count (nx ny offset pushLimit clipVelocity push)* > x y\n" );

	for ( int n = 0; n < 900; ++n )
	{
		int count = n % 12 == 0 ? 0 : 1 + ri( 6 );
		b2CollisionPlane planes[8];
		b2Vec2 target = rvec( -1.0f, 1.0f );
		for ( int i = 0; i < count; ++i )
		{
			float a = rr( -B2_PI, B2_PI );
			if ( n % 5 == 0 && i > 0 )
			{
				// opposing corridor: make plane i roughly opposite plane 0
				a = atan2f( -planes[0].plane.normal.y, -planes[0].plane.normal.x ) + rr( -0.3f, 0.3f );
			}
			planes[i].plane.normal = ( b2Vec2 ){ cosf( a ), sinf( a ) };
			planes[i].plane.offset = rr( -0.3f, 0.3f );
			planes[i].pushLimit = ri( 3 ) == 0 ? rr( 0.01f, 0.2f ) : FLT_MAX;
			planes[i].push = 0.0f;
			planes[i].clipVelocity = ri( 2 ) != 0;
		}
		b2CollisionPlane copy[8];
		memcpy( copy, planes, sizeof( planes ) );

		b2PlaneSolverResult r = b2SolvePlanes( target, planes, count );
		tag( "solve" );
		pv( target );
		pi_( count );
		for ( int i = 0; i < count; ++i )
		{
			pv( copy[i].plane.normal );
			pf( copy[i].plane.offset );
			pf( copy[i].pushLimit );
			pi_( copy[i].clipVelocity ? 1 : 0 );
		}
		tag( " >" );
		pv( r.translation );
		pi_( r.iterationCount );
		for ( int i = 0; i < count; ++i )
		{
			pf( planes[i].push );
		}
		nl();

		// clip a velocity against the solved planes; zero some pushes to exercise the skip
		if ( count > 0 && n % 3 != 2 )
		{
			if ( n % 4 == 1 )
			{
				planes[ri( count )].push = 0.0f;
			}
			b2Vec2 v = rvec( -5.0f, 5.0f );
			b2Vec2 c = b2ClipVector( v, planes, count );
			tag( "clip" );
			pv( v );
			pi_( count );
			for ( int i = 0; i < count; ++i )
			{
				pv( planes[i].plane.normal );
				pf( planes[i].plane.offset );
				pf( planes[i].pushLimit );
				pi_( planes[i].clipVelocity ? 1 : 0 );
				pf( planes[i].push );
			}
			tag( " >" );
			pv( c );
			nl();
		}
	}

	fclose( out );
}

// ---------------------------------------------------------------------------------------------------------------
// tree.txt: dynamic tree scenes

typedef struct QueryCtx
{
	int mode;
	int param;
	int n;
	int ids[4096];
} QueryCtx;

static bool query_cb( int proxyId, uint64_t userData, void* context )
{
	(void)userData;
	QueryCtx* c = (QueryCtx*)context;
	c->ids[c->n++] = proxyId;
	if ( c->mode == 1 )
	{
		return c->n < c->param;
	}
	return true;
}

typedef struct CastCtx
{
	int mode;
	int n;
	int ids[4096];
	float fractions[4096];
} CastCtx;

static float cast_value( int mode, float maxFraction, uint64_t ud )
{
	switch ( mode )
	{
		case 0:
			return maxFraction;
		case 1:
		{
			float k = (float)( ( ud % 8 ) + 1 ) / 8.0f;
			return maxFraction * k;
		}
		case 2:
			if ( ud % 5 == 0 )
			{
				return 0.0f;
			}
			return maxFraction;
		default:
			return -1.0f;
	}
}

static float ray_cb( const b2RayCastInput* input, int proxyId, uint64_t userData, void* context )
{
	CastCtx* c = (CastCtx*)context;
	c->ids[c->n] = proxyId;
	c->fractions[c->n] = input->maxFraction;
	c->n += 1;
	return cast_value( c->mode, input->maxFraction, userData );
}

static float shapecast_cb( const b2ShapeCastInput* input, int proxyId, uint64_t userData, void* context )
{
	CastCtx* c = (CastCtx*)context;
	c->ids[c->n] = proxyId;
	c->fractions[c->n] = input->maxFraction;
	c->n += 1;
	return cast_value( c->mode, input->maxFraction, userData );
}

#define MAXPROXY 600

typedef struct Live
{
	int id;
	b2AABB box;
	bool live;
} Live;

static Live g_live[MAXPROXY];
static int g_liveCount;

static b2AABB rand_box( int profile, int index )
{
	b2AABB b;
	if ( profile == 1 )
	{
		// uniform grid, many ties
		float x = (float)( index % 16 ) * 4.0f - 30.0f;
		float y = (float)( index / 16 ) * 4.0f - 30.0f;
		b.lowerBound = ( b2Vec2 ){ x - 1.0f, y - 1.0f };
		b.upperBound = ( b2Vec2 ){ x + 1.0f, y + 1.0f };
	}
	else if ( profile == 3 )
	{
		// identical boxes
		b.lowerBound = ( b2Vec2 ){ -1.0f, -1.0f };
		b.upperBound = ( b2Vec2 ){ 1.0f, 1.0f };
	}
	else
	{
		b2Vec2 c = rvec( -50.0f, 50.0f );
		float hx = ( profile == 2 && index % 17 == 0 ) ? rr( 10.0f, 30.0f ) : rr( 0.2f, 3.0f );
		float hy = ( profile == 2 && index % 17 == 0 ) ? rr( 10.0f, 30.0f ) : rr( 0.2f, 3.0f );
		b.lowerBound = ( b2Vec2 ){ c.x - hx, c.y - hy };
		b.upperBound = ( b2Vec2 ){ c.x + hx, c.y + hy };
	}
	return b;
}

static void tree_state( b2DynamicTree* tree )
{
	tag( "state" );
	pi_( b2DynamicTree_GetHeight( tree ) );
	pf( b2DynamicTree_GetAreaRatio( tree ) );
	if ( b2DynamicTree_GetProxyCount( tree ) > 0 )
	{
		paabb( b2DynamicTree_GetRootBounds( tree ) );
	}
	else
	{
		paabb( ( b2AABB ){ { 0.0f, 0.0f }, { 0.0f, 0.0f } } );
	}
	pi_( b2DynamicTree_GetProxyCount( tree ) );
	nl();
}

static void tree_queries( b2DynamicTree* tree, int count )
{
	static QueryCtx qc;
	static CastCtx cc;
	for ( int i = 0; i < count; ++i )
	{
		// AABB query
		{
			b2Vec2 c = rvec( -50.0f, 50.0f );
			float hx = rr( 0.5f, 25.0f );
			float hy = rr( 0.5f, 25.0f );
			b2AABB bb = { { c.x - hx, c.y - hy }, { c.x + hx, c.y + hy } };
			uint64_t mask = ( i % 3 == 0 ) ? UINT64_MAX : (uint64_t)( 1 + ri( 15 ) );
			qc.mode = ( i % 4 == 3 ) ? 1 : 0;
			qc.param = 1 + ri( 5 );
			qc.n = 0;
			b2TreeStats st = b2DynamicTree_Query( tree, bb, mask, query_cb, &qc );
			tag( "query" );
			paabb( bb );
			pu( mask );
			pi_( qc.mode );
			pi_( qc.param );
			tag( " >" );
			pi_( st.nodeVisits );
			pi_( st.leafVisits );
			pi_( qc.n );
			for ( int j = 0; j < qc.n; ++j )
			{
				pi_( qc.ids[j] );
			}
			nl();
		}

		// ray cast
		{
			b2RayCastInput in;
			in.origin = rvec( -60.0f, 60.0f );
			b2Vec2 target = rvec( -50.0f, 50.0f );
			in.translation = ( b2Vec2 ){ target.x - in.origin.x, target.y - in.origin.y };
			if ( i % 5 == 0 )
			{
				in.translation.y = 0.0f;
			}
			in.maxFraction = ( i % 4 == 0 ) ? rr( 0.2f, 1.0f ) : 1.0f;
			uint64_t mask = ( i % 3 == 0 ) ? UINT64_MAX : (uint64_t)( 1 + ri( 15 ) );
			cc.mode = i % 4;
			cc.n = 0;
			b2TreeStats st = b2DynamicTree_RayCast( tree, &in, mask, ray_cb, &cc );
			tag( "ray" );
			pv( in.origin );
			pv( in.translation );
			pf( in.maxFraction );
			pu( mask );
			pi_( cc.mode );
			tag( " >" );
			pi_( st.nodeVisits );
			pi_( st.leafVisits );
			pi_( cc.n );
			for ( int j = 0; j < cc.n; ++j )
			{
				pi_( cc.ids[j] );
				pf( cc.fractions[j] );
			}
			nl();
		}

		// shape cast
		{
			b2ShapeCastInput in;
			memset( &in, 0, sizeof( in ) );
			in.proxy = gen_proxy();
			b2Vec2 off = rvec( -50.0f, 50.0f );
			for ( int j = 0; j < in.proxy.count; ++j )
			{
				in.proxy.points[j] = b2Add( in.proxy.points[j], off );
			}
			b2Vec2 target = rvec( -50.0f, 50.0f );
			in.translation = ( b2Vec2 ){ target.x - off.x, target.y - off.y };
			in.maxFraction = ( i % 4 == 0 ) ? rr( 0.2f, 1.0f ) : 1.0f;
			in.canEncroach = ri( 2 ) != 0;
			uint64_t mask = ( i % 3 == 0 ) ? UINT64_MAX : (uint64_t)( 1 + ri( 15 ) );
			cc.mode = i % 4;
			cc.n = 0;
			b2TreeStats st = b2DynamicTree_ShapeCast( tree, &in, mask, shapecast_cb, &cc );
			tag( "shapecast" );
			pproxy( &in.proxy );
			pv( in.translation );
			pf( in.maxFraction );
			pi_( in.canEncroach ? 1 : 0 );
			pu( mask );
			pi_( cc.mode );
			tag( " >" );
			pi_( st.nodeVisits );
			pi_( st.leafVisits );
			pi_( cc.n );
			for ( int j = 0; j < cc.n; ++j )
			{
				pi_( cc.ids[j] );
				pf( cc.fractions[j] );
			}
			nl();
		}
	}
}

static void tree_create( b2DynamicTree* tree, b2AABB box, uint64_t cat, uint64_t ud )
{
	int id = b2DynamicTree_CreateProxy( tree, box, cat, ud );
	tag( "create" );
	paabb( box );
	pu( cat );
	pu( ud );
	tag( " >" );
	pi_( id );
	nl();
	g_live[g_liveCount].id = id;
	g_live[g_liveCount].box = box;
	g_live[g_liveCount].live = true;
	g_liveCount += 1;
}

static int pick_live( void )
{
	for ( int tries = 0; tries < 64; ++tries )
	{
		int k = ri( g_liveCount );
		if ( g_live[k].live )
		{
			return k;
		}
	}
	for ( int k = 0; k < g_liveCount; ++k )
	{
		if ( g_live[k].live )
		{
			return k;
		}
	}
	return -1;
}

static void run_scene( int profile, int createCount, int opCount )
{
	b2DynamicTree tree = b2DynamicTree_Create();
	g_liveCount = 0;
	tag( "scene" );
	pi_( profile );
	pi_( createCount );
	pi_( opCount );
	nl();

	for ( int i = 0; i < createCount; ++i )
	{
		b2AABB box = rand_box( profile, i );
		uint64_t cat = (uint64_t)1 << ri( 4 );
		uint64_t ud = (uint64_t)ri( 10000 );
		tree_create( &tree, box, cat, ud );
	}
	tree_state( &tree );
	tree_queries( &tree, 12 );

	// full rebuild then queries again
	{
		int leaves = b2DynamicTree_Rebuild( &tree, true );
		tag( "rebuild" );
		pi_( 1 );
		tag( " >" );
		pi_( leaves );
		nl();
		tree_state( &tree );
		tree_queries( &tree, 12 );
	}

	for ( int op = 0; op < opCount; ++op )
	{
		int kind = ri( 10 );
		int k = pick_live();
		if ( k < 0 )
		{
			kind = 0;
		}
		if ( kind <= 1 && g_liveCount < MAXPROXY )
		{
			b2AABB box = rand_box( profile == 1 ? 0 : profile, ri( 1000 ) );
			tree_create( &tree, box, (uint64_t)1 << ri( 4 ), (uint64_t)ri( 10000 ) );
		}
		else if ( kind <= 3 )
		{
			// move
			b2AABB box = rand_box( profile == 1 ? 0 : profile, ri( 1000 ) );
			b2DynamicTree_MoveProxy( &tree, g_live[k].id, box );
			g_live[k].box = box;
			tag( "move" );
			pi_( g_live[k].id );
			paabb( box );
			nl();
		}
		else if ( kind <= 5 )
		{
			// enlarge: strictly grows on at least one side
			b2AABB box = g_live[k].box;
			box.lowerBound.x -= rr( 0.1f, 2.0f );
			if ( ri( 2 ) )
			{
				box.upperBound.y += rr( 0.1f, 2.0f );
			}
			b2DynamicTree_EnlargeProxy( &tree, g_live[k].id, box );
			g_live[k].box = box;
			tag( "enlarge" );
			pi_( g_live[k].id );
			paabb( box );
			nl();
		}
		else if ( kind == 6 )
		{
			// destroy
			b2DynamicTree_DestroyProxy( &tree, g_live[k].id );
			g_live[k].live = false;
			tag( "destroy" );
			pi_( g_live[k].id );
			nl();
		}
		else if ( kind == 7 )
		{
			uint64_t cat = (uint64_t)1 << ri( 4 );
			b2DynamicTree_SetCategoryBits( &tree, g_live[k].id, cat );
			tag( "setcat" );
			pi_( g_live[k].id );
			pu( cat );
			nl();
		}
		else if ( kind == 8 )
		{
			int full = ri( 4 ) == 0 ? 1 : 0;
			int leaves = b2DynamicTree_Rebuild( &tree, full != 0 );
			tag( "rebuild" );
			pi_( full );
			tag( " >" );
			pi_( leaves );
			nl();
		}
		else
		{
			tree_state( &tree );
			tree_queries( &tree, 2 );
		}
	}

	tree_state( &tree );
	tree_queries( &tree, 16 );
	b2DynamicTree_Validate( &tree );
	b2DynamicTree_Destroy( &tree );
}

static void write_tree( const char* dir )
{
	out = open_out( dir, "tree.txt" );
	seed_rng( 0x7001 );
	tag( "# Box2D v3.1.1 dynamic tree recording. Scenes of operations replayed in order.\n" );
	tag( "# create aabb cat userData > proxyId ; move id aabb ; enlarge id aabb ; destroy id ; setcat id cat ; rebuild full > leaves\n" );
	tag( "# state > height areaRatio rootBounds proxyCount ; query aabb mask mode param > nodeVisits leafVisits n ids...\n" );
	tag( "# ray origin translation maxFraction mask mode > nodeVisits leafVisits n (id inputMaxFraction)...\n" );
	tag( "# callback modes: query 0 continue, 1 stop once param hits; casts 0 return maxFraction, 1 return maxFraction*((ud%8)+1)/8, 2 return 0 when ud%5==0 else maxFraction, 3 return -1\n" );
	run_scene( 0, 120, 120 );
	run_scene( 1, 200, 100 );
	run_scene( 2, 100, 140 );
	run_scene( 3, 40, 40 );
	run_scene( 0, 300, 60 );
	fclose( out );
}

// ---------------------------------------------------------------------------------------------------------------

int main( int argc, char** argv )
{
	if ( argc < 2 )
	{
		fprintf( stderr, "usage: dump_collision <output-directory>\n" );
		return 1;
	}
	const char* dir = argv[1];
	write_math( dir );
	write_geometry( dir );
	write_hull( dir );
	write_manifold_circles( dir );
	write_manifold_capsules( dir );
	write_manifold_polygons( dir );
	write_distance( dir );
	write_mover( dir );
	write_tree( dir );
	return 0;
}
