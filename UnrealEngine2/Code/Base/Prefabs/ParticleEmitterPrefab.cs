using Sandbox;
using Sandbox.Mounting;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

internal class ParticleEmitterPrefab( ParticleEmitterPrefab.Layer[] layers, float units, bool loop ) : ResourceLoader<GameMount>
{
	internal record struct Layer( UnrealParticleEmitter Emitter, string Sheet, string StripMaterial = null, bool Ring = false, float ForwardSpeed = 0 );

	public ParticleEmitterPrefab( UnrealParticleEmitter layer, string sheet, float units, bool loop = false, string stripMaterial = null )
		: this( [new( layer, sheet, stripMaterial )], units, loop ) { }

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var group = layers.Length > 1 ? new GameObject( true, Path ) { NetworkMode = NetworkMode.Never } : null;
			if ( group is not null && !loop ) group.AddComponent<TemporaryEffect>();
			for ( int i = 0; i < layers.Length; i++ )
			{
				var effect = AddLayer( group, layers[i] );
				if ( i == 0 ) ConfigurePrimaryEmitter( effect, layers[i].Emitter );
			}
		}
		return builder.Create();
	}

	ParticleEffect AddLayer( GameObject parent, Layer source )
	{
		var (layer, sheet, stripMaterial, ringShape, forwardSpeed) = source;
		var root = new GameObject( true, layer.Mesh ?? layer.Texture ) { NetworkMode = NetworkMode.Never, Parent = parent };
		var effect = root.AddComponent<ParticleEffect>();
		EmitterColor.Apply( effect, layer );
		effect.MaxParticles = layer.Count;
		effect.Lifetime = new( layer.Life.x, layer.Life.y );
		effect.LocalSpace = layer.CoordinateSystem == 1 ? 1 : 0;
		effect.ApplyShape = true;
		float sizeUnits = layer.Mesh is null ? units : 1;
		effect.InitialScale = new( layer.Size.x * sizeUnits, layer.Size.y * sizeUnits );
		effect.InitialRoll = new( layer.Spin.x * 360, layer.Spin.y * 360 );
		effect.ApplyRotation = layer.SpinRate != Vector2.Zero || layer.Spin != Vector2.Zero;
		effect.AngularVelocity = new() { Z = new( layer.SpinRate.x * 360, layer.SpinRate.y * 360 ) };
		EmitterVelocity.Apply( effect, layer, units, forwardSpeed );
		effect.Force = layer.Acceleration != Vector3.Zero;
		effect.ForceDirection = layer.Acceleration * units;
		effect.ForceSpace = layer.CoordinateSystem == 1 ? ParticleEffect.SimulationSpace.Local : ParticleEffect.SimulationSpace.World;
		if ( layer.SizeScale is { Length: > 0 } keys )
		{
			var curve = new Curve();
			foreach ( var key in keys ) curve.AddPoint( new Curve.Frame( key.x, key.y ) { Mode = Curve.HandleMode.Linear } );
			effect.ApplyShape = true;
			effect.Scale = new() { Type = ParticleFloat.ValueType.Curve, Evaluation = ParticleFloat.EvaluationType.Life, CurveA = curve };
		}
		ApplySheet( effect, layer );
		var origin = root;
		if ( layer.Location.Center != Vector3.Zero )
		{
			origin = new GameObject( root, true, "Emission origin" ) { LocalPosition = layer.Location.Center * units };
			if ( !loop ) root.AddComponent<TemporaryEffect>();
		}
		ParticleEmitter emitter;
		if ( ringShape )
		{
			var ring = origin.AddComponent<ParticleRingEmitter>();
			ring.Thickness = 0;
			emitter = ring;
		}
		else emitter = AddEmitter( origin, layer, units );
		emitter.Delay = new( layer.Delay.x, layer.Delay.y );
		float rate = layer.Rate > 0 ? layer.Rate : layer.Count / layer.Life.y;
		emitter.Rate = rate;
		emitter.Duration = layer.Count / rate;
		emitter.Burst = 0;
		emitter.Loop = loop;
		emitter.DestroyOnEnd = !loop;
		if ( layer.Mesh is not null )
		{
			var renderer = root.AddComponent<ParticleModelRenderer>();
			renderer.Choices = [Model.Load( $"mount://{Host.Ident}/models/{layer.Mesh}.vmdl" )];
			var start = layer.StartRotation;
			var spin = layer.RotationRate;
			effect.InitialPitch = new( start.Mins.y * 360, start.Maxs.y * 360 );
			effect.InitialYaw = new( start.Mins.z * 360, start.Maxs.z * 360 );
			effect.ApplyRotation = start != default || spin != default;
			effect.AngularVelocity = new() { X = new( spin.Mins.x * 360, spin.Maxs.x * 360 ), Y = new( spin.Mins.y * 360, spin.Maxs.y * 360 ), Z = new( spin.Mins.z * 360, spin.Maxs.z * 360 ) };
		}
		else if ( stripMaterial is not null && layer.BeamEndMode == 1 )
		{
			var beam = root.AddComponent<DistanceBeamRenderer>();
			beam.Material = Material.Load( $"mount://{Host.Ident}/{stripMaterial}" );
			beam.Effect = effect;
			beam.Distance = layer.BeamDistance * units;
			beam.Local = layer.CoordinateSystem == 1;
			beam.LowPoints = layer.LowPoints;
			beam.HighPoints = layer.HighPoints;
			beam.LowNoise = new BBox( layer.LowNoise.Mins * units, layer.LowNoise.Maxs * units );
			beam.HighNoise = new BBox( layer.HighNoise.Mins * units, layer.HighNoise.Maxs * units );
			beam.TextureU = layer.BeamTextureU;
		}
		else if ( stripMaterial is not null )
		{
			var strip = root.AddComponent<StripRenderer>();
			strip.Material = Material.Load( $"mount://{Host.Ident}/{stripMaterial}" );
			strip.Effect = effect;
		}
		else
		{
			var renderer = root.AddComponent<ParticleSpriteRenderer>();
			renderer.Sprite = GameResource.Load<Sprite>( $"mount://{Host.Ident}/{sheet}" );
			renderer.Additive = layer.DrawStyle != 1;
			renderer.Lighting = false;
			if ( layer.DirectionMode == 4 )
			{
				renderer.Alignment = ParticleSpriteRenderer.BillboardAlignment.Object;
				if ( layer.ProjectionNormal != Vector3.Zero )
				{
					var angles = Rotation.LookAt( layer.ProjectionNormal.Normal ).Angles();
					effect.ApplyRotation = true;
					effect.InitialPitch = angles.pitch;
					effect.InitialYaw = angles.yaw;
				}
			}
		}
		if ( layer.FadeOut )
		{
			effect.ApplyAlpha = true;
			var curve = new Curve();
			curve.AddPoint( new Curve.Frame( 0, 1 ) { Mode = Curve.HandleMode.Linear } );
			if ( layer.FadeOutStart > 0 && layer.FadeOutStart < layer.Life.y )
				curve.AddPoint( new Curve.Frame( layer.FadeOutStart / layer.Life.y, 1 ) { Mode = Curve.HandleMode.Linear } );
			curve.AddPoint( new Curve.Frame( 1, 0 ) { Mode = Curve.HandleMode.Linear } );
			effect.Alpha = new() { Type = ParticleFloat.ValueType.Curve, Evaluation = ParticleFloat.EvaluationType.Life, CurveA = curve };
		}
		return effect;
	}

	protected virtual void ConfigurePrimaryEmitter( ParticleEffect effect, UnrealParticleEmitter layer ) { }

	internal static ParticleEmitter AddEmitter( GameObject origin, UnrealParticleEmitter layer, float units )
	{
		if ( layer is not null && layer.LocationShape != 1 && layer.Location.Size != Vector3.Zero )
		{
			var box = origin.AddComponent<ParticleBoxEmitter>();
			box.Size = layer.Location.Size * units;
			return box;
		}
		var sphere = origin.AddComponent<ParticleSphereEmitter>();
		sphere.Radius = layer is { LocationShape: 1 } ? layer.SphereRadius.y * units : 0;
		if ( layer is { LocationShape: 1 } )
		{
			sphere.MinimumRadius = layer.SphereRadius.x * units;
			if ( layer.VelocityDirection == 3 )
				sphere.RadialVelocity = new( layer.RadialSpeed.x * units, layer.RadialSpeed.y * units );
		}
		sphere.Velocity = 0;
		return sphere;
	}

	internal static void ApplySheet( ParticleEffect effect, UnrealParticleEmitter layer )
	{
		if ( layer.Columns * layer.Rows <= 1 ) return;
		effect.SheetSequence = true;
		effect.SnapToFrame = layer.RandomSubdivision || !layer.BlendSubdivisions;
		effect.SequenceFitToLifetime = !layer.RandomSubdivision;
		effect.SequenceSpeed = layer.RandomSubdivision ? 0 : 1;
		effect.SequenceTime = layer.RandomSubdivision ? new ParticleFloat( 0, 1 ) : 0;
	}
}
