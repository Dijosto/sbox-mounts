using Sandbox;
using System;
using System.Collections.Generic;

namespace UnrealEngine4;

/// <summary>
/// A beam emitter of a particle system: strands drawn from one place to another, each bent at a few points
/// thrown off its line, each living a while and coloured through its life, a new one made as often as the
/// emitter makes them.
/// </summary>
[Title( "Unreal Beam" ), Category( "Unreal" ), Icon( "bolt" )]
public sealed class Beam : Component
{
	/// <summary>Where a strand starts and ends, from this object: each somewhere in a box of its own.</summary>
	[Property] public BBox From { get; set; }
	[Property] public BBox To { get; set; }

	/// <summary>How many strands are made a second, how many at once as the emitter starts, and how many there may be.</summary>
	[Property] public float Rate { get; set; }
	[Property] public int Burst { get; set; }
	[Property] public int Most { get; set; } = 1;

	/// <summary>The least and the most a strand lives, in seconds.</summary>
	[Property] public Vector2 Lifetime { get; set; } = 1;

	/// <summary>How long the emitter waits, how long it runs, and whether it starts over when it has.</summary>
	[Property] public float Delay { get; set; }
	[Property] public float Duration { get; set; } = 1;
	[Property] public bool Loop { get; set; } = true;

	/// <summary>The fewest and the most points a strand is bent at, and how far each may be thrown off the line.</summary>
	[Property] public Vector2 Bends { get; set; }
	[Property] public Vector3 SwayLow { get; set; }
	[Property] public Vector3 SwayHigh { get; set; }

	/// <summary>Whether a strand curves through its bends, or turns at each.</summary>
	[Property] public bool Smooth { get; set; }

	/// <summary>A strand's width along its length, its colour through its life, and how many times brighter than that it is.</summary>
	[Property] public Curve Width { get; set; } = 4;
	[Property] public Gradient Tint { get; set; } = global::Color.White;
	[Property] public float Brightness { get; set; } = 1;

	/// <summary>The picture along a strand: how many times over its length, or once every so far where that is set.</summary>
	[Property] public Texture Texture { get; set; }
	[Property] public bool Additive { get; set; }
	[Property] public float Tiles { get; set; } = 1;
	[Property] public float TileLength { get; set; }

	sealed class Strand
	{
		public LineRenderer Line;
		public List<Vector3> Bent = [];
		public float Born, Life;
	}

	readonly List<Strand> strands = [];
	Material material;
	float clock, owed;
	int round;

	protected override void OnEnabled()
	{
		clock = 0;
		owed = 0;
		round = -1;
		material = Material.Load( "materials/default/default_line.vmat" )?.CreateCopy();
		if ( material is not null && Texture.IsValid() ) material.Set( "g_tColor", Texture );
	}

	protected override void OnDisabled()
	{
		foreach ( var strand in strands )
			if ( strand.Line.IsValid() ) strand.Line.GameObject.Destroy();
		strands.Clear();
		material = null;
	}

	protected override void OnUpdate()
	{
		clock += Time.Delta;
		float time = clock - Delay;
		if ( time >= 0 && (Loop || time < Duration) )
		{
			// The strands made at once are made each time the emitter starts over.
			int now = Loop ? (int)(time / MathF.Max( Duration, 0.01f )) : 0;
			if ( now != round )
			{
				round = now;
				owed += Burst;
			}
			owed += Rate * Time.Delta;
			while ( owed >= 1 )
			{
				owed -= 1;
				Make();
			}
		}

		var place = WorldTransform;
		foreach ( var strand in strands )
		{
			if ( !strand.Line.IsValid() || !strand.Line.Enabled ) continue;
			float age = (clock - strand.Born) / strand.Life;
			if ( age >= 1 )
			{
				strand.Line.Enabled = false;
				continue;
			}
			var color = Tint.Evaluate( age );
			strand.Line.Color = new Color( color.r * Brightness, color.g * Brightness, color.b * Brightness, color.a );
			strand.Line.VectorPoints.Clear();
			foreach ( var point in strand.Bent ) strand.Line.VectorPoints.Add( place.PointToWorld( point ) );
		}
	}

	/// <summary>
	/// Makes a strand, in the place of one that is over or as one more while there may be more.
	/// </summary>
	void Make()
	{
		var strand = strands.Find( s => s.Line.IsValid() && !s.Line.Enabled );
		if ( strand is null )
		{
			if ( strands.Count >= Math.Max( Most, 1 ) ) return;
			var go = new GameObject( GameObject, true, "Strand" ) { Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked };
			var line = go.AddComponent<LineRenderer>();
			line.UseVectorPoints = true;
			line.VectorPoints = [];
			line.Face = SceneLineObject.FaceMode.Camera;
			line.Width = Width;
			line.Opaque = false;
			line.Additive = Additive;
			line.CastShadows = false;
			line.Lighting = false;
			line.SplineInterpolation = Smooth ? 6 : 1;
			line.Texturing = TrailTextureConfig.Default with { Material = material, WorldSpace = TileLength > 0, UnitsPerTexture = TileLength, Scale = Tiles };
			strands.Add( strand = new Strand { Line = line } );
		}

		strand.Born = clock;
		strand.Life = MathF.Max( Game.Random.Float( Lifetime.x, Lifetime.y ), 0.01f );
		strand.Bent.Clear();
		var from = From.RandomPointInside;
		var to = To.RandomPointInside;
		strand.Bent.Add( from );
		int bends = Game.Random.Int( (int)MathF.Min( Bends.x, Bends.y ), (int)MathF.Max( Bends.x, Bends.y ) );
		for ( int i = 1; i <= bends; i++ )
		{
			var sway = new Vector3( Game.Random.Float( SwayLow.x, SwayHigh.x ), Game.Random.Float( SwayLow.y, SwayHigh.y ), Game.Random.Float( SwayLow.z, SwayHigh.z ) );
			strand.Bent.Add( Vector3.Lerp( from, to, i / (float)(bends + 1) ) + sway );
		}
		strand.Bent.Add( to );
		strand.Line.Enabled = true;
	}
}
