using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.Formats;

/// <summary>
/// A curve through keys, each with the slope it is entered and left at. Times run from 0 to 1.
/// </summary>
internal sealed class UnityCurve
{
	public readonly record struct Key( float Time, float Value, float InSlope, float OutSlope );

	public Key[] Keys = [];

	public static UnityCurve Read( UnityStruct data )
	{
		var keys = data?.Array( "m_Curve" ) ?? [];
		var curve = new UnityCurve { Keys = new Key[keys.Length] };
		for ( int i = 0; i < keys.Length; i++ )
		{
			var key = (UnityStruct)keys[i];
			curve.Keys[i] = new( key.Float( "time" ), key.Float( "value" ), key.Float( "inSlope" ), key.Float( "outSlope" ) );
		}
		return curve;
	}

	public float Evaluate( float time )
	{
		if ( Keys.Length == 0 ) return 0;
		if ( time <= Keys[0].Time ) return Keys[0].Value;
		for ( int i = 1; i < Keys.Length; i++ )
		{
			Key from = Keys[i - 1], to = Keys[i];
			if ( time > to.Time ) continue;
			// A key left or entered at an endless slope holds its value until the next.
			if ( float.IsInfinity( from.OutSlope ) || float.IsInfinity( to.InSlope ) ) return from.Value;
			float span = to.Time - from.Time, t = (time - from.Time) / span, rise = to.Value - from.Value;
			float leave = from.OutSlope * span, enter = to.InSlope * span;
			return from.Value + t * (leave + t * (3 * rise - 2 * leave - enter + t * (leave + enter - 2 * rise)));
		}
		return Keys[^1].Value;
	}
}

/// <summary>
/// A number a particle system can vary: a constant, a curve, or anything between two of either.
/// A curve is scaled by the scalar. What it runs over depends on the setting: a particle's life, or the system's duration.
/// </summary>
internal sealed class UnityMinMaxCurve
{
	public enum Modes
	{
		Constant = 0,
		Curve = 1,
		TwoCurves = 2,
		TwoConstants = 3
	}

	public Modes Mode;
	public float Scalar, MinScalar;
	public UnityCurve MaxCurve, MinCurve;

	public bool IsCurve => Mode is Modes.Curve or Modes.TwoCurves;
	public bool IsRandom => Mode is Modes.TwoCurves or Modes.TwoConstants;

	public static UnityMinMaxCurve Read( UnityStruct data ) => new()
	{
		Mode = (Modes)(data?.Int( "minMaxState" ) ?? 0),
		Scalar = data?.Float( "scalar" ) ?? 0,
		MinScalar = data?.Float( "minScalar" ) ?? 0,
		MaxCurve = UnityCurve.Read( data?.Struct( "maxCurve" ) ),
		MinCurve = UnityCurve.Read( data?.Struct( "minCurve" ) )
	};

	/// <summary>
	/// The highest and lowest the value can be at a time.
	/// </summary>
	public float Max( float time ) => IsCurve ? Scalar * MaxCurve.Evaluate( time ) : Scalar;

	public float Min( float time ) => Mode switch
	{
		Modes.TwoCurves => Scalar * MinCurve.Evaluate( time ),
		Modes.TwoConstants => MinScalar,
		_ => Max( time )
	};

	/// <summary>
	/// The middle of what the value can be at a time.
	/// </summary>
	public float Mid( float time ) => (Min( time ) + Max( time )) / 2;

	// A curve's extremes are looked for at this many steps along it.
	const int Steps = 32;

	/// <summary>
	/// The highest the value ever gets.
	/// </summary>
	public float Highest
	{
		get
		{
			if ( !IsCurve ) return MathF.Max( Scalar, Mode == Modes.TwoConstants ? MinScalar : Scalar );
			float highest = float.NegativeInfinity;
			for ( int i = 0; i <= Steps; i++ ) highest = MathF.Max( highest, MathF.Max( Max( i / (float)Steps ), Min( i / (float)Steps ) ) );
			return highest;
		}
	}

	/// <summary>
	/// Whether the value is nothing but zero.
	/// </summary>
	public bool IsZero => !IsCurve ? Scalar == 0 && (Mode == Modes.Constant || MinScalar == 0) : Scalar == 0;
}

/// <summary>
/// A gradient: colours and opacities, each keyed at its own times from 0 to 1.
/// </summary>
internal sealed class UnityGradient
{
	public (float Time, Color Color)[] Colors = [];
	public (float Time, float Alpha)[] Alphas = [];

	// A gradient stores this many keys, used or not, with times as fractions of this.
	const int KeyCount = 8;
	const float TimeScale = 65535;

	public static UnityGradient Read( UnityStruct data )
	{
		var gradient = new UnityGradient();
		if ( data is null ) return gradient;
		gradient.Colors = new (float, Color)[Math.Min( data.Int( "m_NumColorKeys" ), KeyCount )];
		gradient.Alphas = new (float, float)[Math.Min( data.Int( "m_NumAlphaKeys" ), KeyCount )];
		for ( int i = 0; i < gradient.Colors.Length; i++ ) gradient.Colors[i] = (data.Int( $"ctime{i}" ) / TimeScale, data.Rgba( $"key{i}" ).WithAlpha( 1 ));
		for ( int i = 0; i < gradient.Alphas.Length; i++ ) gradient.Alphas[i] = (data.Int( $"atime{i}" ) / TimeScale, data.Rgba( $"key{i}" ).a);
		return gradient;
	}

	public Color Evaluate( float time )
	{
		var color = Color.White;
		for ( int i = 0; i < Colors.Length; i++ )
		{
			if ( i == 0 || time >= Colors[i].Time ) color = Colors[i].Color;
			else
			{
				color = Color.Lerp( Colors[i - 1].Color, Colors[i].Color, (time - Colors[i - 1].Time) / (Colors[i].Time - Colors[i - 1].Time) );
				break;
			}
		}
		float alpha = 1;
		for ( int i = 0; i < Alphas.Length; i++ )
		{
			if ( i == 0 || time >= Alphas[i].Time ) alpha = Alphas[i].Alpha;
			else
			{
				alpha += (Alphas[i].Alpha - alpha) * (time - Alphas[i - 1].Time) / (Alphas[i].Time - Alphas[i - 1].Time);
				break;
			}
		}
		return color.WithAlpha( alpha );
	}
}

/// <summary>
/// A colour a particle system can vary: a constant, a gradient, or anything between two of either.
/// </summary>
internal sealed class UnityMinMaxGradient
{
	public enum Modes
	{
		Color = 0,
		Gradient = 1,
		TwoColors = 2,
		TwoGradients = 3,
		RandomColor = 4
	}

	public Modes Mode;
	public Color MaxColor, MinColor;
	public UnityGradient MaxGradient;

	public static UnityMinMaxGradient Read( UnityStruct data ) => new()
	{
		Mode = (Modes)(data?.Int( "minMaxState" ) ?? 0),
		MaxColor = data?.Rgba( "maxColor" ) ?? Color.White,
		MinColor = data?.Rgba( "minColor" ) ?? Color.White,
		MaxGradient = UnityGradient.Read( data?.Struct( "maxGradient" ) )
	};
}

/// <summary>
/// One particle system and the renderer that draws it, as Unity stores them. Lengths are in Unity's units,
/// angles in radians unless said otherwise, and directions in Unity's space.
/// </summary>
internal sealed class UnityParticles
{
	public enum Spaces
	{
		Local = 0,
		World = 1,
		Custom = 2
	}

	/// <summary>
	/// What a system's particles and shape are scaled by: every transform above it, its own alone, or
	/// its own for the shape and nothing for the particles.
	/// </summary>
	public enum Scaling
	{
		Hierarchy = 0,
		Local = 1,
		Shape = 2
	}

	public float Duration, SimulationSpeed;
	public bool Looping, Prewarm;

	/// <summary>
	/// Whether the system starts by itself when its object comes into being, or waits for a script to play it.
	/// </summary>
	public bool PlaysOnAwake = true;
	public UnityMinMaxCurve StartDelay, StartLifetime, StartSpeed, StartSize, StartSizeY;
	public UnityMinMaxCurve StartRotationX, StartRotationY, StartRotation, GravityModifier;
	public UnityMinMaxGradient StartColor;
	public bool Size3D, Rotation3D;

	/// <summary>
	/// The share of particles that turn the other way.
	/// </summary>
	public float FlipRotation;
	public int MaxParticles;
	public Spaces Space;
	public Scaling ScalingMode;

	public EmissionModule Emission;
	public ShapeModule Shape;
	public VectorModule Velocity, Force, Rotation, Size;
	public UnityMinMaxGradient ColorOverLife;
	public DragModule Drag;
	public SheetModule Sheet;
	public Renderer Drawn;
	public OrbitModule Orbit;
	public NoiseModule Noise;
	public TrailModule Trails;
	public CustomModule Custom;
	public SubEmitter[] SubEmitters = [];

	/// <summary>
	/// The part of the velocity module that turns particles about the system's middle and pushes them from it.
	/// </summary>
	public sealed class OrbitModule
	{
		/// <summary>
		/// How fast a particle goes round each axis, in radians a second, and away from the middle.
		/// </summary>
		public UnityMinMaxCurve X, Y, Z, Radial;
		public Vector3 Offset;
	}

	public sealed class NoiseModule
	{
		/// <summary>
		/// How far the noise moves a particle a second along each axis: one number for all three unless they are separate.
		/// </summary>
		public UnityMinMaxCurve X, Y, Z;
		public bool SeparateAxes;

		/// <summary>
		/// How finely the noise varies across space, how fast it moves through it, and whether a finer noise is as strong.
		/// </summary>
		public float Frequency;
		public UnityMinMaxCurve ScrollSpeed;
		public bool Damping;
	}

	public sealed class TrailModule
	{
		/// <summary>
		/// Whether one ribbon joins the particles, instead of each leaving a trail behind it.
		/// </summary>
		public bool Ribbon;

		/// <summary>
		/// The share of particles that leave a trail, and how long a point of it lasts as a share of its particle's life.
		/// </summary>
		public float Ratio;
		public UnityMinMaxCurve Lifetime;
		public float MinVertexDistance;
		public bool WorldSpace, DieWithParticles, SizeAffectsWidth, SizeAffectsLifetime, InheritParticleColor;
		public UnityMinMaxCurve Width;
		public UnityMinMaxGradient ColorOverLifetime, ColorOverTrail;
		public UnityAsset Material;
	}

	/// <summary>
	/// When a sub-emitter's system makes its particles: as one of this system's is born, hits something or dies.
	/// </summary>
	public enum SubEmitterTypes
	{
		Birth = 0,
		Collision = 1,
		Death = 2,
		Trigger = 3,
		Manual = 4
	}

	public readonly record struct SubEmitter( UnityAsset System, SubEmitterTypes Type, float Probability );

	public sealed class EmissionModule
	{
		public readonly record struct Burst( float Time, UnityMinMaxCurve Count, int Cycles, float Interval );

		public UnityMinMaxCurve RateOverTime, RateOverDistance;
		public Burst[] Bursts = [];
	}

	public enum Shapes
	{
		Sphere = 0,
		SphereShell = 1,
		Hemisphere = 2,
		HemisphereShell = 3,
		Cone = 4,
		Box = 5,
		Mesh = 6,
		ConeShell = 7,
		ConeVolume = 8,
		ConeVolumeShell = 9,
		Circle = 10,
		CircleEdge = 11,
		SingleSidedEdge = 12,
		MeshRenderer = 13,
		SkinnedMeshRenderer = 14,
		BoxShell = 15,
		BoxEdge = 16,
		Donut = 17,
		Rectangle = 18,
		Sprite = 19,
		SpriteRenderer = 20
	}

	public sealed class ShapeModule
	{
		public Shapes Type;

		/// <summary>
		/// A cone's half angle and a circle's arc, in degrees.
		/// </summary>
		public float Angle, Arc;
		public float Radius, RadiusThickness, DonutRadius, Length;
		public Vector3 Position, Scale;

		/// <summary>
		/// The shape's own turn within its system, in degrees about each axis.
		/// </summary>
		public Vector3 Rotation;

		/// <summary>
		/// How far each particle's direction is turned towards a random one, and towards straight out from the middle.
		/// </summary>
		public float RandomDirection, SphericalDirection;
	}

	/// <summary>
	/// A module setting something along each axis. Rotation and size can set one number for all three, kept as Z.
	/// </summary>
	public sealed class VectorModule
	{
		public UnityMinMaxCurve X, Y, Z;
		public bool SeparateAxes, InWorldSpace;
	}

	public sealed class DragModule
	{
		public UnityMinMaxCurve Limit;

		/// <summary>
		/// The share of a particle's speed over the limit that is taken off each step.
		/// </summary>
		public float Dampen;
	}

	public sealed class SheetModule
	{
		/// <summary>
		/// Whether the sheet is a list of sprites instead of a grid.
		/// </summary>
		public bool OfSprites;
		public int TilesX, TilesY;

		/// <summary>
		/// Whether each particle plays one row of the grid, and which: a random one if not fixed.
		/// </summary>
		public bool SingleRow, RandomRow;
		public int Row;
		public float Cycles;
		public UnityMinMaxCurve Frame, StartFrame;
	}

	public enum RenderModes
	{
		Billboard = 0,
		Stretched = 1,
		HorizontalBillboard = 2,
		VerticalBillboard = 3,
		Mesh = 4,
		None = 5
	}

	public enum Alignments
	{
		View = 0,
		World = 1,
		Local = 2,
		Facing = 3,
		Velocity = 4
	}

	public sealed class Renderer
	{
		public RenderModes Mode;
		public Alignments Alignment;
		public UnityAsset Material, Mesh;
		public Vector3 Pivot;
		public float LengthScale, VelocityScale;

		/// <summary>
		/// What the renderer hands its shader for each vertex, in order (Unity's ParticleSystemVertexStream): what
		/// comes after the UV is packed into the texture coordinates behind it.
		/// </summary>
		public int[] Streams = [VertexStreams.Position, VertexStreams.Normal, VertexStreams.Color, VertexStreams.UV];
	}

	/// <summary>
	/// Unity's vertex streams a particle renderer can hand its shader.
	/// </summary>
	public static class VertexStreams
	{
		public const int Position = 0, Normal = 1, Tangent = 2, Color = 3, UV = 4, UV2 = 5, UV3 = 6, UV4 = 7;
		public const int AnimBlend = 8, AnimFrame = 9, Center = 10, VertexID = 11, SizeX = 12, SizeXY = 13, SizeXYZ = 14;
		public const int Rotation = 15, Rotation3D = 16, RotationSpeed = 17, Rotation3DSpeed = 18, Velocity = 19, Speed = 20;
		public const int AgePercent = 21, InvStartLifetime = 22, StableRandomX = 23, VaryingRandomX = 27, Custom1X = 31, Custom2X = 35;
		public const int NoiseSumX = 39, NoiseImpulseX = 43, MeshIndex = 47, ParticleIndex = 48, ColorPackedAsTwoFloats = 49;

		/// <summary>
		/// How many numbers a stream takes up in the texture coordinates.
		/// </summary>
		public static int Width( int stream ) => stream switch
		{
			UV or UV2 or UV3 or UV4 or SizeXY => 2,
			Center or SizeXYZ or Rotation3D or Rotation3DSpeed or Velocity => 3,
			>= StableRandomX and < Custom1X + 8 => (stream - StableRandomX) % 4 + 1,
			>= NoiseSumX and < NoiseImpulseX + 4 => (stream - NoiseSumX) % 4 + 1,
			ColorPackedAsTwoFloats => 2,
			_ => 1
		};
	}

	/// <summary>
	/// The numbers or colours a system gives each particle for its shader to read, two sets of them: each set's
	/// four numbers, read along the particle's life, or its colour.
	/// </summary>
	public sealed class CustomModule
	{
		public bool[] Colour = new bool[2];
		public UnityMinMaxCurve[][] Vectors = [new UnityMinMaxCurve[4], new UnityMinMaxCurve[4]];
		public UnityMinMaxGradient[] Colours = new UnityMinMaxGradient[2];
	}

	/// <summary>
	/// Whether the system ever makes a particle.
	/// </summary>
	public bool Emits => Emission is not null && (!Emission.RateOverTime.IsZero || !Emission.RateOverDistance.IsZero || Emission.Bursts.Length > 0);

	/// <summary>
	/// The longest a particle born of the system lasts, counted from when the system starts.
	/// </summary>
	public float Length => Duration + StartLifetime.Highest + StartDelay.Highest;

	/// <summary>
	/// Reads a particle system and, if its object has one switched on, its renderer. A module that is
	/// switched off is left null.
	/// </summary>
	public static UnityParticles Read( UnityAsset system, UnityAsset renderer )
	{
		var data = system.Read();
		var main = data.Struct( "InitialModule" );
		var particles = new UnityParticles
		{
			Duration = data.Float( "lengthInSec" ),
			SimulationSpeed = data.Float( "simulationSpeed" ),
			Looping = data.Bool( "looping" ),
			Prewarm = data.Bool( "prewarm" ),
			PlaysOnAwake = !data.ContainsKey( "playOnAwake" ) || data.Bool( "playOnAwake" ),
			StartDelay = UnityMinMaxCurve.Read( data.Struct( "startDelay" ) ),
			Space = (Spaces)data.Int( "moveWithTransform" ),
			ScalingMode = (Scaling)data.Int( "scalingMode" ),
			StartLifetime = UnityMinMaxCurve.Read( main.Struct( "startLifetime" ) ),
			StartSpeed = UnityMinMaxCurve.Read( main.Struct( "startSpeed" ) ),
			StartColor = UnityMinMaxGradient.Read( main.Struct( "startColor" ) ),
			StartSize = UnityMinMaxCurve.Read( main.Struct( "startSize" ) ),
			StartSizeY = UnityMinMaxCurve.Read( main.Struct( "startSizeY" ) ),
			StartRotationX = UnityMinMaxCurve.Read( main.Struct( "startRotationX" ) ),
			StartRotationY = UnityMinMaxCurve.Read( main.Struct( "startRotationY" ) ),
			StartRotation = UnityMinMaxCurve.Read( main.Struct( "startRotation" ) ),
			GravityModifier = UnityMinMaxCurve.Read( main.Struct( "gravityModifier" ) ),
			FlipRotation = main.Float( "randomizeRotationDirection" ),
			MaxParticles = main.Int( "maxNumParticles" ),
			Size3D = main.Bool( "size3D" ),
			Rotation3D = main.Bool( "rotation3D" )
		};

		if ( Enabled( data, "EmissionModule" ) is { } emission )
		{
			var bursts = emission.Array( "m_Bursts" );
			particles.Emission = new()
			{
				RateOverTime = UnityMinMaxCurve.Read( emission.Struct( "rateOverTime" ) ),
				RateOverDistance = UnityMinMaxCurve.Read( emission.Struct( "rateOverDistance" ) ),
				Bursts = new EmissionModule.Burst[bursts.Length]
			};
			for ( int i = 0; i < bursts.Length; i++ )
			{
				var burst = (UnityStruct)bursts[i];
				particles.Emission.Bursts[i] = new( burst.Float( "time" ), UnityMinMaxCurve.Read( burst.Struct( "countCurve" ) ),
					burst.Int( "cycleCount" ), burst.Float( "repeatInterval" ) );
			}
		}

		if ( Enabled( data, "ShapeModule" ) is { } shape )
		{
			particles.Shape = new()
			{
				Type = (Shapes)shape.Int( "type" ),
				Angle = shape.Float( "angle" ),
				Arc = shape.Struct( "arc" )?.Float( "value" ) ?? 0,
				Radius = shape.Struct( "radius" )?.Float( "value" ) ?? 0,
				RadiusThickness = shape.Float( "radiusThickness" ),
				DonutRadius = shape.Float( "donutRadius" ),
				Length = shape.Float( "length" ),
				Position = shape.Vec3( "m_Position" ),
				Rotation = shape.Vec3( "m_Rotation" ),
				Scale = shape.Vec3( "m_Scale" ),
				RandomDirection = shape.Float( "randomDirectionAmount" ),
				SphericalDirection = shape.Float( "sphericalDirectionAmount" )
			};
		}

		if ( Enabled( data, "VelocityModule" ) is { } velocity )
		{
			particles.Velocity = ReadVector( velocity, "x", "y", "z" );
			var orbit = new OrbitModule
			{
				X = UnityMinMaxCurve.Read( velocity.Struct( "orbitalX" ) ),
				Y = UnityMinMaxCurve.Read( velocity.Struct( "orbitalY" ) ),
				Z = UnityMinMaxCurve.Read( velocity.Struct( "orbitalZ" ) ),
				Radial = UnityMinMaxCurve.Read( velocity.Struct( "radial" ) ),
				Offset = new( velocity.Struct( "orbitalOffsetX" )?.Float( "scalar" ) ?? 0, velocity.Struct( "orbitalOffsetY" )?.Float( "scalar" ) ?? 0, velocity.Struct( "orbitalOffsetZ" )?.Float( "scalar" ) ?? 0 )
			};
			if ( !orbit.X.IsZero || !orbit.Y.IsZero || !orbit.Z.IsZero || !orbit.Radial.IsZero ) particles.Orbit = orbit;
		}

		if ( Enabled( data, "NoiseModule" ) is { } noise )
		{
			particles.Noise = new()
			{
				X = UnityMinMaxCurve.Read( noise.Struct( "strength" ) ),
				Y = UnityMinMaxCurve.Read( noise.Struct( "strengthY" ) ),
				Z = UnityMinMaxCurve.Read( noise.Struct( "strengthZ" ) ),
				SeparateAxes = noise.Bool( "separateAxes" ),
				Frequency = noise.Float( "frequency" ),
				ScrollSpeed = UnityMinMaxCurve.Read( noise.Struct( "scrollSpeed" ) ),
				Damping = noise.Bool( "damping" )
			};
		}

		if ( Enabled( data, "SubModule" ) is { } sub )
		{
			var listed = new List<SubEmitter>();
			foreach ( UnityStruct entry in sub.Array( "subEmitters" ) )
			{
				var emitter = system.Resolve( entry.Pointer( "emitter" ) );
				if ( emitter.ClassId == ClassId.ParticleSystem ) listed.Add( new( emitter, (SubEmitterTypes)entry.Int( "type" ), entry.Float( "emitProbability" ) ) );
			}
			particles.SubEmitters = [.. listed];
		}
		if ( Enabled( data, "ForceModule" ) is { } force ) particles.Force = ReadVector( force, "x", "y", "z" );
		if ( Enabled( data, "RotationModule" ) is { } rotation ) particles.Rotation = ReadVector( rotation, "x", "y", "curve" );
		if ( Enabled( data, "SizeModule" ) is { } size ) particles.Size = ReadVector( size, "curve", "y", "z" );
		if ( Enabled( data, "ColorModule" ) is { } color ) particles.ColorOverLife = UnityMinMaxGradient.Read( color.Struct( "gradient" ) );

		if ( Enabled( data, "ClampVelocityModule" ) is { } clamp )
		{
			particles.Drag = new()
			{
				Limit = UnityMinMaxCurve.Read( clamp.Struct( "magnitude" ) ),
				Dampen = clamp.Float( "dampen" )
			};
		}

		if ( Enabled( data, "UVModule" ) is { } sheet )
		{
			particles.Sheet = new()
			{
				TilesX = Math.Max( sheet.Int( "tilesX" ), 1 ),
				TilesY = Math.Max( sheet.Int( "tilesY" ), 1 ),
				SingleRow = sheet.Int( "animationType" ) == SingleRowAnimation,
				RandomRow = sheet.Int( "rowMode" ) == RandomRowMode,
				Row = sheet.Int( "rowIndex" ),
				Cycles = sheet.Float( "cycles" ),
				Frame = UnityMinMaxCurve.Read( sheet.Struct( "frameOverTime" ) ),
				StartFrame = UnityMinMaxCurve.Read( sheet.Struct( "startFrame" ) ),
				OfSprites = sheet.Int( "mode" ) == SpriteSheetMode
			};
		}

		if ( renderer.IsValid && renderer.Read() is { } drawn && drawn.Bool( "m_Enabled" ) )
		{
			var materials = drawn.Array( "m_Materials" );
			particles.Drawn = new()
			{
				Mode = (RenderModes)drawn.Int( "m_RenderMode" ),
				Alignment = (Alignments)drawn.Int( "m_RenderAlignment" ),
				Material = materials.Length > 0 ? renderer.Resolve( ((UnityStruct)materials[0]).AsPointer() ) : default,
				Mesh = renderer.Resolve( drawn.Pointer( "m_Mesh" ) ),
				Pivot = drawn.Vec3( "m_Pivot" ),
				LengthScale = drawn.Float( "m_LengthScale" ),
				VelocityScale = drawn.Float( "m_VelocityScale" )
			};
			if ( drawn.Get<object>( "m_VertexStreams" ) is System.Collections.IEnumerable streams and not string )
				particles.Drawn.Streams = streams.Cast<object>().Select( stream => Convert.ToInt32( stream ) ).ToArray();
		}

		if ( Enabled( data, "CustomDataModule" ) is { } custom )
		{
			particles.Custom = new();
			for ( int set = 0; set < 2; set++ )
			{
				particles.Custom.Colour[set] = custom.Int( $"mode{set}" ) == CustomColour;
				particles.Custom.Colours[set] = UnityMinMaxGradient.Read( custom.Struct( $"color{set}" ) );
				for ( int i = 0; i < 4; i++ ) particles.Custom.Vectors[set][i] = UnityMinMaxCurve.Read( custom.Struct( $"vector{set}_{i}" ) );
			}
		}

		// A renderer's second material is the one its system's trails are drawn with.
		if ( Enabled( data, "TrailModule" ) is { } trails && renderer.IsValid && renderer.Read() is { } trailed && trailed.Bool( "m_Enabled" ) )
		{
			var materials = trailed.Array( "m_Materials" );
			particles.Trails = new()
			{
				Ribbon = trails.Int( "mode" ) == RibbonTrails,
				Ratio = trails.Float( "ratio" ),
				Lifetime = UnityMinMaxCurve.Read( trails.Struct( "lifetime" ) ),
				MinVertexDistance = trails.Float( "minVertexDistance" ),
				WorldSpace = trails.Bool( "worldSpace" ),
				DieWithParticles = trails.Bool( "dieWithParticles" ),
				SizeAffectsWidth = trails.Bool( "sizeAffectsWidth" ),
				SizeAffectsLifetime = trails.Bool( "sizeAffectsLifetime" ),
				InheritParticleColor = trails.Bool( "inheritParticleColor" ),
				Width = UnityMinMaxCurve.Read( trails.Struct( "widthOverTrail" ) ),
				ColorOverLifetime = UnityMinMaxGradient.Read( trails.Struct( "colorOverLifetime" ) ),
				ColorOverTrail = UnityMinMaxGradient.Read( trails.Struct( "colorOverTrail" ) ),
				Material = materials.Length > 1 ? renderer.Resolve( ((UnityStruct)materials[1]).AsPointer() ) : default
			};
		}
		return particles;
	}

	// The mode Unity gives a set of custom data that is a colour.
	const int CustomColour = 2;

	// The value Unity gives a trail module that joins its particles with a ribbon.
	const int RibbonTrails = 1;

	// The values Unity gives a texture sheet that plays one row, picks its row at random, and is made of sprites.
	const int SingleRowAnimation = 1, RandomRowMode = 1, SpriteSheetMode = 1;

	static UnityStruct Enabled( UnityStruct system, string module ) => system.Struct( module ) is { } data && data.Bool( "enabled" ) ? data : null;

	static VectorModule ReadVector( UnityStruct module, string x, string y, string z ) => new()
	{
		X = UnityMinMaxCurve.Read( module.Struct( x ) ),
		Y = UnityMinMaxCurve.Read( module.Struct( y ) ),
		Z = UnityMinMaxCurve.Read( module.Struct( z ) ),
		SeparateAxes = module.Bool( "separateAxes" ),
		InWorldSpace = module.Bool( "inWorldSpace" )
	};
}
