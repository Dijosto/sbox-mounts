using Sandbox;
using System;
using System.Collections.Generic;

namespace Unity.Base;

/// <summary>
/// Draws an effect's particles with one of the game's own shaders, as Unity's renderer does: each particle a quad
/// (or the renderer's mesh) in that shader's material, tinted with the particle's colour, showing its frame of a
/// sheet, and handing the shader the numbers Unity packs behind its UV.
/// </summary>
[Title( "Unity Shaded Particles" )]
[Category( "Effects" )]
[Icon( "auto_awesome" )]
public sealed class UnityShadedParticles : ParticleController
{
	/// <summary>
	/// Which way a particle faces: the camera, its own turn (in the world, or in this object), stretched along
	/// where it goes, or a mesh turned by its own turn.
	/// </summary>
	public enum Facings
	{
		Camera,
		Particle,
		Object,
		Stretched,
		Mesh,
		ObjectMesh
	}

	/// <summary>
	/// What each particle is: a quad a unit across, facing forward, or a mesh; drawn in the game's material. Models
	/// made in code don't survive the prefab an effect is saved as, so the effect names its shape and the mount keeps
	/// the shapes it made by name.
	/// </summary>
	[Property] public string ShapeName { get; set; }

	static readonly Dictionary<string, Model> shapes = [];
	static readonly HashSet<Model> warmed = [];

	/// <summary>
	/// Keeps a shape made in code under its name, for effects to find it by.
	/// </summary>
	internal static void Keep( string name, Model shape )
	{
		lock ( shapes ) shapes[name] = shape;
	}

	internal Model Shape
	{
		get
		{
			lock ( shapes ) return ShapeName is not null && shapes.TryGetValue( ShapeName, out var shape ) ? shape : null;
		}
	}
	[Property] public Facings Facing { get; set; }

	/// <summary>
	/// The frames across and down a sheet the material's picture is, and whether each particle plays along one row
	/// (the one its sequence picks) rather than through every frame.
	/// </summary>
	[Property] public int TilesX { get; set; } = 1;
	[Property] public int TilesY { get; set; } = 1;
	[Property] public bool SingleRow { get; set; }

	/// <summary>
	/// A stretched particle's length: its size times the one, plus its speed times the other (seconds).
	/// </summary>
	[Property] public float LengthScale { get; set; } = 1;
	[Property] public float VelocityScale { get; set; }

	/// <summary>
	/// What each of the four numbers after the UV is, as <see cref="Streams"/> names them.
	/// </summary>
	[Property] public int[] Packed { get; set; } = new int[4];

	/// <summary>
	/// The particle's custom numbers along its life, four for each of its two sets; and a set's colour instead,
	/// where it has one.
	/// </summary>
	[Property] public ParticleFloat[] Custom { get; set; } = new ParticleFloat[8];
	[Property] public ParticleGradient[] CustomColours { get; set; } = new ParticleGradient[2];
	[Property] public bool[] CustomIsColour { get; set; } = new bool[2];

	/// <summary>
	/// What a packed number is: nothing; one of the custom numbers (1 to 8, the first set's four and the second's);
	/// how far through its life the particle is; or one over the life it started with.
	/// </summary>
	public static class Streams
	{
		public const int Nothing = 0, Custom = 1, AgePercent = 9, InvStartLifetime = 10;
	}

	protected override void OnEnabled()
	{
		base.OnEnabled();

		// A shape's first object registers its materials with the engine, which particles' threads mustn't race to do.
		if ( Shape is { } shape && Scene?.SceneWorld is { } world )
		{
			lock ( warmed )
			{
				if ( warmed.Add( shape ) ) new SceneObject( world, shape ).Delete();
			}
		}

		// A burst at the effect's start makes its particles before this is enabled to hear of them.
		if ( ParticleEffect is null ) return;
		foreach ( var p in ParticleEffect.Particles ) p.AddListener( new ShadedParticle( this ), this );
		foreach ( var p in ParticleEffect.DelayedParticles ) p.AddListener( new ShadedParticle( this ), this );
	}

	protected override void OnParticleCreated( Particle p )
	{
		p.AddListener( new ShadedParticle( this ), this );
	}

	/// <summary>
	/// The numbers Unity packs behind the particle's UV, for its shader.
	/// </summary>
	internal Vector4 StreamsOf( Particle p )
	{
		var packed = Vector4.Zero;
		for ( int i = 0; i < 4 && i < Packed.Length; i++ ) packed[i] = Number( p, Packed[i] );
		return packed;
	}

	float Number( Particle p, int source )
	{
		if ( source >= Streams.Custom && source < Streams.AgePercent )
		{
			int set = (source - Streams.Custom) / 4, part = (source - Streams.Custom) % 4;
			if ( set < CustomIsColour.Length && CustomIsColour[set] && set < CustomColours.Length )
			{
				var colour = CustomColours[set].Evaluate( p, 4211 + set );
				return part switch { 0 => colour.r, 1 => colour.g, 2 => colour.b, _ => colour.a };
			}
			return source - Streams.Custom < Custom.Length ? Custom[source - Streams.Custom].Evaluate( p, 3307 + source ) : 0;
		}
		if ( source == Streams.AgePercent ) return p.LifeDelta;
		if ( source == Streams.InvStartLifetime ) return p.DeathTime > p.BornTime ? 1 / (p.DeathTime - p.BornTime) : 0;
		return 0;
	}

	/// <summary>
	/// The part of the sheet the particle shows, as Unity's UV scale less one and offset: its frame, counted from the
	/// top left. Less one, so that nothing set is the whole picture.
	/// </summary>
	internal Vector4 SheetOf( Particle p )
	{
		int across = Math.Max( TilesX, 1 ), down = Math.Max( TilesY, 1 );
		if ( across * down <= 1 ) return Vector4.Zero;

		// As the engine's sprites read a sequence: where along it the particle is, snapped to the frame that holds it.
		float time = p.SequenceTime.y + p.SequenceTime.z;
		if ( p.SequenceTime.x > 0 ) time += p.SequenceTime.x;
		int frames = SingleRow ? across : across * down;
		int frame = Math.Clamp( (int)MathF.Floor( (time - MathF.Floor( time )) * frames ), 0, frames - 1 );
		int column = frame % across, row = SingleRow ? Math.Clamp( p.Sequence, 0, down - 1 ) : frame / across;
		return new Vector4( 1f / across - 1, 1f / down - 1, column / (float)across, 1 - (row + 1) / (float)down );
	}

	/// <summary>
	/// Where and how the particle is drawn this frame.
	/// </summary>
	internal Transform Placed( Particle p )
	{
		switch ( Facing )
		{
			case Facings.Mesh:
				return new Transform( p.Position, p.Angles.ToRotation(), p.Size );
			case Facings.ObjectMesh:
				return new Transform( p.Position, WorldRotation * p.Angles.ToRotation(), p.Size );
			case Facings.Particle:
				return new Transform( p.Position, p.Angles.ToRotation(), new Vector3( 1, p.Size.x, p.Size.y ) );
			case Facings.Object:
				return new Transform( p.Position, WorldRotation * p.Angles.ToRotation(), new Vector3( 1, p.Size.x, p.Size.y ) );
		}

		var camera = Scene.Camera;
		var eye = camera.IsValid() ? camera.WorldRotation : Rotation.Identity;
		if ( Facing == Facings.Stretched && p.Velocity.LengthSquared > 0 )
		{
			// Long along where it goes, turned about that line to face the camera as near as it can.
			var along = p.Velocity.Normal;
			var toEye = camera.IsValid() ? camera.WorldPosition - p.Position : -eye.Forward;
			var facing = (toEye - along * Vector3.Dot( toEye, along )).Normal;
			if ( facing.LengthSquared < 0.5f ) facing = -eye.Forward;
			float length = p.Size.x * LengthScale + p.Velocity.Length * VelocityScale;
			return new Transform( p.Position, Rotation.LookAt( facing, along ), new Vector3( 1, p.Size.x, length ) );
		}

		// Square to the camera, turned about the line it is seen along.
		var faced = Rotation.LookAt( -eye.Forward, eye.Up ) * Rotation.FromRoll( p.Angles.roll );
		return new Transform( p.Position, faced, new Vector3( 1, p.Size.x, p.Size.y ) );
	}

	/// <summary>
	/// The particle's colour as the game's shaders read a vertex colour: in linear light.
	/// </summary>
	internal static Color Tint( Particle p )
	{
		var color = p.Color;
		return new Color( Linear( color.r ), Linear( color.g ), Linear( color.b ), color.a * p.Alpha );
	}

	static float Linear( float c ) => c <= 0.04045f ? c / 12.92f : MathF.Pow( (c + 0.055f) / 1.055f, 2.4f );
}

/// <summary>
/// One particle's object: made when the particle shows, placed and coloured as it moves, gone with it.
/// </summary>
file sealed class ShadedParticle : Particle.BaseListener
{
	readonly UnityShadedParticles renderer;
	SceneObject drawn;

	public ShadedParticle( UnityShadedParticles renderer ) => this.renderer = renderer;

	public override void OnEnabled( Particle p )
	{
		if ( renderer.Shape is not { } shape ) return;
		drawn = new SceneObject( renderer.Scene.SceneWorld, shape );
		drawn.Tags.SetFrom( renderer.GameObject.Tags );
		drawn.Flags.CastShadows = false;
	}

	public override void OnDisabled( Particle p )
	{
		if ( drawn.IsValid() ) drawn.Delete();
	}

	public override void OnUpdate( Particle p, float dt )
	{
		if ( !drawn.IsValid() ) return;
		drawn.Transform = renderer.Placed( p );
		drawn.ColorTint = UnityShadedParticles.Tint( p );
		drawn.Attributes.Set( "UnityParticleStreams", renderer.StreamsOf( p ) );
		drawn.Attributes.Set( "UnityParticleSheet", renderer.SheetOf( p ) );
	}
}
