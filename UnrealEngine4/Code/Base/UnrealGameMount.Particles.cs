using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using UnrealEngine4.Formats;

namespace UnrealEngine4.Base;

public abstract partial class UnrealGameMount
{
	/// <summary>
	/// Lists every particle system as a prefab, and the sprites their emitters draw: a material's
	/// picture cut into the grid of frames an emitter reads it as.
	/// </summary>
	void AddParticles( MountContext context, List<string> systems )
	{
		var sheets = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var source in systems )
		{
			string name = source.Split( '.' )[0];
			if ( Content.Package( name ) is not { } package ) continue;
			foreach ( var export in package.Exports )
			{
				if ( package.ClassName( export ) != "ParticleModuleRequired" ) continue;
				var required = new UnrealExport( package, export ).Properties();
				if ( required.Object( "Material" ).Path is not { } material ) continue;
				int columns = Math.Max( required.Int( "SubImages_Horizontal", 1 ), 1 ), rows = Math.Max( required.Int( "SubImages_Vertical", 1 ), 1 );
				string sheet = SheetPath( material, columns, rows );
				if ( !sheets.Add( sheet ) ) continue;
				context.Add( ResourceType.Texture, sheet, new SheetLoader( material, columns, rows ) );
				context.Add( ResourceType.GameResource, $"{sheet}.sprite", new SpriteLoader( sheet ) );
			}
			context.Add( ResourceType.PrefabFile, name.TrimStart( '/' ), new ParticlePrefab( source ) );
		}
	}

	static string SheetPath( string material, int columns, int rows ) => $"{ResourcePath( material )}_{columns}x{rows}";

	/// <summary>
	/// The texture a material shows a particle as: its colour, or failing that whatever picture it has.
	/// </summary>
	string ParticleTexture( UnrealMaterial material )
	{
		var inputs = FindInputs( material );
		string named = inputs.Color ?? inputs.Emission ?? inputs.Opacity.Texture;
		if ( named is not null ) return material.Textures.TryGetValue( named, out var path ) ? path : named.StartsWith( '/' ) ? named : null;
		foreach ( var (_, path) in material.Textures )
			if ( !path.Contains( "Noise", StringComparison.OrdinalIgnoreCase ) ) return path;
		return null;
	}

	sealed class SheetLoader( string material, int columns, int rows ) : ResourceLoader<UnrealGameMount>
	{
		protected override object Load()
		{
			if ( Host.Content.Find( material ) is not { } export ) return null;
			if ( Host.ParticleTexture( UnrealMaterial.Read( export, Host.masters ) ) is not { } path ) return null;
			return Host.Content.Find( path ) is { Class: "Texture2D" } texture ? Host.CreateTexture( new UnrealTexture( texture ), Path, columns, rows ) : null;
		}
	}

	sealed class SpriteLoader( string sheet ) : ResourceLoader<UnrealGameMount>
	{
		protected override object Load() => Texture.Load( $"mount://{Host.Ident}/{sheet}.vtex" ) is { } texture ? Sprite.FromTexture( texture ) : null;
	}

	sealed class ParticlePrefab( string source ) : ResourceLoader<UnrealGameMount>
	{
		protected override object Load()
		{
			if ( Host.Content.Find( source ) is not { } export ) return null;
			var builder = new PrefabBuilder().WithName( Path );
			using ( builder.Scope() )
			{
				Game.ActiveScene.Enabled = false;
				var root = new GameObject( true, export.Name ) { NetworkMode = NetworkMode.Never };

				// A system that runs out is done with: one that loops stays until it is removed.
				if ( !Host.BuildParticles( root, UnrealParticleSystem.Read( export ) ) ) root.AddComponent<TemporaryEffect>();
			}
			return builder.Create();
		}
	}

	/// <summary>
	/// Builds a particle system under an object, one child to an emitter. Says whether any of them runs for ever.
	/// </summary>
	internal bool BuildParticles( GameObject parent, UnrealParticleSystem system )
	{
		bool endless = false;
		foreach ( var emitter in system.Emitters )
		{
			try
			{
				endless |= BuildEmitter( parent, emitter );
			}
			catch ( Exception e )
			{
				Log.Warning( $"{Ident}: particle emitter {emitter.Name}: {e.Message}" );
			}
		}
		return endless;
	}

	bool BuildEmitter( GameObject parent, UnrealParticleSystem.Emitter source )
	{
		// A ribbon is drawn behind its emitter as it is carried; a trail between the bones of what swings it.
		if ( source.Type is "ParticleModuleTypeDataRibbon" or "ParticleModuleTypeDataAnimTrail" ) return BuildRibbon( parent, source );
		var required = source.Required;
		var spawn = source.Module( "ParticleModuleSpawn" );
		var rate = UnrealDistribution.Read( spawn?.Struct( "Rate" ) );
		float rateScale = UnrealDistribution.Read( spawn?.Struct( "RateScale" ) )?.Entry( 0, 0 ) ?? 1;
		float burstScale = UnrealDistribution.Read( spawn?.Struct( "BurstScale" ) )?.Entry( 0, 0 ) ?? 1;
		float burstLow = 0, burstHigh = 0;
		foreach ( var entry in spawn?.Array( "BurstList" ) ?? [] )
		{
			if ( entry is not UnrealProperties burst ) continue;
			int count = burst.Int( "Count" ), low = burst.Int( "CountLow", -1 );
			burstHigh += count * burstScale;
			burstLow += (low >= 0 ? low : count) * burstScale;
		}
		if ( (rate is null || rate.Peak * rateScale <= 0) && burstHigh <= 0 ) return false;

		if ( source.Type == "ParticleModuleTypeDataBeam2" ) return BuildBeam( parent, source, rate, rateScale, (int)burstHigh );

		bool mesh = source.Type == "ParticleModuleTypeDataMesh";
		var root = new GameObject( parent, true, source.Name ) { NetworkMode = NetworkMode.Never };
		root.LocalPosition = ToEngine( required.Vector( "EmitterOrigin" ) );
		var effect = root.AddComponent<ParticleEffect>();
		effect.LocalSpace = required.Bool( "bUseLocalSpace" ) ? 1 : 0;

		// How long the emitter runs, and how often over: none is for ever.
		float duration = Math.Max( required.Float( "EmitterDuration", 1 ), 0.01f );
		int loops = required.Int( "EmitterLoops" );
		var life = source.Value( "ParticleModuleLifetime", "Lifetime" );
		// A particle given no time to live stays for as long as its emitter runs.
		effect.Lifetime = life is null || life.Peak <= 0 ? duration : Value( life, 0, 1 );
		float longest = life is null || life.Peak <= 0 ? duration : life.Peak;

		// Size: a sprite's is its width across, a mesh's how many times its own size.
		var size = source.Value( "ParticleModuleSize", "StartSize" );
		float units = mesh ? 1 : Scale;
		effect.ApplyShape = true;
		effect.InitialScale = size is null ? units : Value( size, 0, units );
		effect.Scale = Over( source, [("ParticleModuleSizeMultiplyLife", "LifeMultiplier"), ("ParticleModuleSizeScale", "SizeScale")], 0 );

		ApplyMotion( effect, source );
		ApplyColor( effect, source );
		var emitter = AddEmitter( root, source );
		emitter.Delay = required.Float( "EmitterDelay" );
		emitter.Loop = loops == 0;
		emitter.DestroyOnEnd = false;
		emitter.Duration = duration * Math.Max( loops, 1 );
		emitter.Burst = burstLow == burstHigh ? burstHigh : new ParticleFloat( burstLow, burstHigh );
		emitter.Rate = rate is null ? 0 : Value( rate, 0, rateScale, duration );
		float peak = (rate?.Peak ?? 0) * rateScale;
		effect.MaxParticles = Math.Clamp( (int)MathF.Ceiling( peak * longest + burstHigh * MathF.Ceiling( longest / duration + 1 ) ) + 4, 8, 4000 );

		string material = required.Object( "Material" ).Path;
		if ( mesh )
		{
			if ( source.TypeData.Object( "Mesh" ).Path is not { } path || Model.Load( ResourceUri( path, "vmdl" ) ) is not { IsError: false } model ) return emitter.Loop;
			var renderer = root.AddComponent<ParticleModelRenderer>();
			renderer.Choices = [model];
			renderer.CastShadows = false;
			if ( source.TypeData.Bool( "bOverrideMaterial" ) && material is not null && Content.Find( material ) is not null ) renderer.MaterialOverride = Material.Load( ResourceUri( material, "vmat" ) );
			ApplySpin( effect, source.Value( "ParticleModuleMeshRotation", "StartRotation" ), source.Value( "ParticleModuleMeshRotationRate", "StartRotationRate" ) );
		}
		else if ( material is not null )
		{
			int columns = Math.Max( required.Int( "SubImages_Horizontal", 1 ), 1 ), rows = Math.Max( required.Int( "SubImages_Vertical", 1 ), 1 );
			var renderer = root.AddComponent<ParticleSpriteRenderer>();
			renderer.Sprite = GameResource.Load<Sprite>( $"mount://{Ident}/{SheetPath( material, columns, rows )}.sprite" );
			var look = Content.Find( material ) is { } export ? UnrealMaterial.Read( export, masters ) : null;
			// A picture with no alpha of its own is light to add: its black is nothing.
			renderer.Additive = look is not null && (look.BlendMode == "BLEND_Additive" || (ParticleTexture( look ) is { } picture && !HasAlpha( picture )));
			renderer.Lighting = look is { IsUnlit: false };
			renderer.Shadows = false;
			if ( required.String( "ScreenAlignment" ) == "PSA_Velocity" ) renderer.FaceVelocity = true;

			// A turn is the whole way round. Unreal's space is mirrored, and so is the way a sprite spins in it.
			var turn = source.Value( "ParticleModuleRotation", "StartRotation" );
			var spin = source.Value( "ParticleModuleRotationRate", "StartRotationRate" );
			if ( turn is not null || spin is not null )
			{
				effect.ApplyRotation = true;
				if ( turn is not null ) effect.InitialRoll = Value( turn, 0, -360 );
				if ( spin is not null ) effect.AngularVelocity = new ParticleVector3 { X = 0, Y = 0, Z = Value( spin, 0, -360 ) };
			}
			ApplyFrames( effect, source, columns * rows );
		}
		return emitter.Loop;
	}

	/// <summary>
	/// A beam emitter: strands from where its source module puts them to where its target module does, each
	/// bent as its noise module throws it and narrowed along its length as its taper says.
	/// </summary>
	bool BuildBeam( GameObject parent, UnrealParticleSystem.Emitter source, UnrealDistribution rate, float rateScale, int burst )
	{
		var required = source.Required;
		var type = source.TypeData;
		// Each end is somewhere in the box its module gives it. A beam whose far end no module sets runs its
		// distance out along the emitter; one whose ends the game sets as it plays is not there until it does.
		BBox Box( UnrealDistribution value ) => BBox.FromPoints( [
			ToEngine( new Vector3( value.Entry( 0, 0 ), value.Entry( 0, 1 ), value.Entry( 0, 2 ) ) ),
			ToEngine( new Vector3( value.Entry( 0, 0, true ), value.Entry( 0, 1, true ), value.Entry( 0, 2, true ) ) )] );
		var from = source.Value( "ParticleModuleBeamSource", "Source" ) is { } start ? Box( start ) : new BBox( Vector3.Zero, Vector3.Zero );
		float reach = UnrealDistribution.Read( type?.Struct( "Distance" ) )?.Entry( 0, 0 ) ?? 0;
		var to = source.Value( "ParticleModuleBeamTarget", "Target" ) is { } end && type?.String( "BeamMethod", "PEB2M_Target" ) != "PEB2M_Distance"
			? Box( end )
			: from.Translate( ToEngine( new Vector3( reach, 0, 0 ) ) );
		if ( from.Size.Length + to.Size.Length + from.Center.Distance( to.Center ) < 0.01f ) return false;

		var root = new GameObject( parent, true, source.Name ) { NetworkMode = NetworkMode.Never };
		root.LocalPosition = ToEngine( required.Vector( "EmitterOrigin" ) );
		var beam = root.AddComponent<Beam>();
		beam.From = from;
		beam.To = to;

		float duration = Math.Max( required.Float( "EmitterDuration", 1 ), 0.01f );
		int loops = required.Int( "EmitterLoops" );
		var life = source.Value( "ParticleModuleLifetime", "Lifetime" );
		beam.Lifetime = life is null || life.Peak <= 0 ? new Vector2( duration, duration ) : new Vector2( life.Entry( 0, 0 ), life.Entry( 0, 0, true ) );
		beam.Delay = required.Float( "EmitterDelay" );
		beam.Duration = duration * Math.Max( loops, 1 );
		beam.Loop = loops == 0;
		beam.Rate = (rate?.Peak ?? 0) * rateScale;
		beam.Burst = burst;
		beam.Most = Math.Max( type?.Int( "MaxBeamCount", 1 ) ?? 1, 1 );

		if ( source.Module( "ParticleModuleBeamNoise" ) is { } noise && UnrealDistribution.Read( noise.Struct( "NoiseRange" ) ) is { } range )
		{
			int most = noise.Int( "Frequency" );
			beam.Bends = new Vector2( noise.Bool( "bLowFreq_Enabled" ) ? Math.Min( noise.Int( "Frequency_LowRange" ), most ) : most, most );
			float wide = UnrealDistribution.Read( noise.Struct( "NoiseRangeScale" ) )?.Entry( 0, 0 ) ?? 1;
			var one = ToEngine( new Vector3( range.Entry( 0, 0 ), range.Entry( 0, 1 ), range.Entry( 0, 2 ) ) ) * wide;
			var other = ToEngine( new Vector3( range.Entry( 0, 0, true ), range.Entry( 0, 1, true ), range.Entry( 0, 2, true ) ) ) * wide;
			beam.SwayLow = Vector3.Min( one, other );
			beam.SwayHigh = Vector3.Max( one, other );
			beam.Smooth = noise.Bool( "bSmooth" ) || noise.Bool( "bUseNoiseTangents" );
		}

		// How wide a strand is, narrowed along its length where it tapers.
		var size = source.Value( "ParticleModuleSize", "StartSize" );
		float width = (size is null ? 1 : Middle( size, 0 )) * Scale;
		var taper = UnrealDistribution.Read( type?.Struct( "TaperScale" ) );
		float factor = UnrealDistribution.Read( type?.Struct( "TaperFactor" ) )?.Entry( 0, 0 ) ?? 1;
		if ( taper is null || type.String( "TaperMethod", "PEBTM_None" ) == "PEBTM_None" ) beam.Width = width;
		else
		{
			const int Steps = 8;
			var curve = new Curve();
			for ( int i = 0; i <= Steps; i++ )
			{
				float along = i / (float)Steps;
				curve.AddPoint( new Curve.Frame( along, width * taper.At( along * factor, 0 ) ) { Mode = Curve.HandleMode.Linear } );
			}
			beam.Width = curve;
		}

		if ( LifeColor( source, out var gradient, out float brightness ) )
		{
			beam.Tint = gradient;
			beam.Brightness = brightness;
		}

		// The picture runs once along a strand, or as many times as it is tiled, or once every so far.
		int tiles = type?.Int( "TextureTile" ) ?? 0;
		beam.Tiles = Math.Max( tiles, 1 );
		beam.TileLength = (type?.Float( "TextureTileDistance" ) ?? 0) * Scale;
		if ( required.Object( "Material" ).Path is { } material && Content.Find( material ) is { } export )
		{
			var look = UnrealMaterial.Read( export, masters );
			if ( ParticleTexture( look ) is { } picture )
			{
				beam.Texture = Texture.Load( ResourceUri( picture, "vtex" ) );
				beam.Additive = look.BlendMode == "BLEND_Additive" || !HasAlpha( picture );
			}
		}
		return beam.Loop;
	}

	/// <summary>
	/// A ribbon emitter: a strip left behind the emitter as it moves, as wide as its particles, each stretch living
	/// as long as they do and coloured through that life.
	/// </summary>
	bool BuildRibbon( GameObject parent, UnrealParticleSystem.Emitter source )
	{
		var required = source.Required;
		var type = source.TypeData;
		var root = new GameObject( parent, true, source.Name ) { NetworkMode = NetworkMode.Never };
		root.LocalPosition = ToEngine( required.Vector( "EmitterOrigin" ) );
		var ribbon = root.AddComponent<Ribbon>();
		ribbon.Swung = source.Type == "ParticleModuleTypeDataAnimTrail";
		int loops = required.Int( "EmitterLoops" );
		ribbon.Duration = ribbon.Swung || loops == 0 ? 0 : Math.Max( required.Float( "EmitterDuration", 1 ), 0.01f ) * loops;

		var life = source.Value( "ParticleModuleLifetime", "Lifetime" );
		ribbon.Lifetime = life is null || life.Peak <= 0 ? 1 : Middle( life, 0 );
		var size = source.Value( "ParticleModuleSize", "StartSize" );
		ribbon.Width = (size is null ? 1 : Middle( size, 0 )) * Scale;

		// A point is laid every so far along the way.
		var spaced = source.Module( "ParticleModuleSpawnPerUnit" );
		float each = UnrealDistribution.Read( spaced?.Struct( "SpawnPerUnit" ) )?.Entry( 0, 0 ) ?? 0;
		float spacing = each > 0 ? (spaced.Float( "UnitScalar", 50 ) / each) * Scale : 8;
		if ( ribbon.Swung ) spacing = 2;
		ribbon.Spacing = Math.Clamp( spacing, 1, 64 );
		ribbon.Most = Math.Clamp( type?.Int( "MaxParticleInTrailCount", 500 ) ?? 500, 8, 256 );

		if ( LifeColor( source, out var gradient, out float brightness ) )
		{
			const int Steps = 8;
			var bright = new Gradient();
			for ( int i = 0; i <= Steps; i++ )
			{
				float along = i / (float)Steps;
				var color = gradient.Evaluate( along );
				bright.AddColor( along, new Color( color.r * brightness, color.g * brightness, color.b * brightness ) );
				bright.AddAlpha( along, color.a );
			}
			ribbon.Tint = bright;
		}

		// Its picture runs once along the whole of it: the distance it is given to tile by is for a second set of
		// texture coordinates, which its materials do not read.
		if ( required.Object( "Material" ).Path is { } material && Content.Find( material ) is { } export )
		{
			var look = UnrealMaterial.Read( export, masters );
			if ( ParticleTexture( look ) is { } picture )
			{
				ribbon.Texture = Texture.Load( ResourceUri( picture, "vtex" ) );
				ribbon.Additive = look.BlendMode == "BLEND_Additive" || !HasAlpha( picture );
			}
		}
		return !ribbon.Swung && loops == 0;
	}

	/// <summary>
	/// The frame of its sheet a sprite shows: one picked at random, or the sheet played through its life.
	/// </summary>
	static void ApplyFrames( ParticleEffect effect, UnrealParticleSystem.Emitter source, int frames )
	{
		if ( frames <= 1 ) return;
		string method = source.Required.String( "InterpolationMethod", "PSUVIM_None" );
		effect.SheetSequence = true;
		effect.SnapToFrame = method is not ("PSUVIM_Linear_Blend" or "PSUVIM_Random_Blend");
		effect.SequenceSpeed = 0;
		if ( method.StartsWith( "PSUVIM_Random" ) )
		{
			effect.SequenceTime = new ParticleFloat( 0, 1 );
			return;
		}

		// The frame through a particle's life, as a part of the way through the sheet.
		var index = source.Value( "ParticleModuleSubUV", "SubImageIndex" );
		effect.SequenceTime = index is null || method == "PSUVIM_None" ? 0 : Value( index, 0, 1f / frames );
	}

	void ApplyMotion( ParticleEffect effect, UnrealParticleSystem.Emitter source )
	{
		if ( source.Value( "ParticleModuleVelocity", "StartVelocity" ) is { } velocity )
			effect.InitialVelocity = new ParticleVector3 { X = Value( velocity, 0, Scale ), Y = Value( velocity, 1, -Scale ), Z = Value( velocity, 2, Scale ) };

		// What pulls on every particle alike, summed.
		var pull = Vector3.Zero;
		foreach ( var (type, module) in source.Modules )
		{
			if ( type == "ParticleModuleAccelerationConstant" ) pull += module.Vector( "Acceleration" );
			if ( type == "ParticleModuleAcceleration" && UnrealDistribution.Read( module.Struct( "Acceleration" ) ) is { } each )
				pull += new Vector3( Middle( each, 0 ), Middle( each, 1 ), Middle( each, 2 ) );
		}
		if ( pull != Vector3.Zero )
		{
			effect.Force = true;
			effect.ForceDirection = ToEngine( pull );
			effect.ForceSpace = source.Required.Bool( "bUseLocalSpace" ) ? ParticleEffect.SimulationSpace.Local : ParticleEffect.SimulationSpace.World;
		}
		if ( source.Value( "ParticleModuleAccelerationDrag", "DragCoefficientRaw" ) is { } drag ) effect.Damping = Value( drag, 0, 1 );
	}

	static float Middle( UnrealDistribution value, int channel ) => (value.Entry( 0, channel ) + value.Entry( 0, channel, true )) * 0.5f;

	static void ApplySpin( ParticleEffect effect, UnrealDistribution turn, UnrealDistribution spin )
	{
		if ( turn is null && spin is null ) return;
		effect.ApplyRotation = true;
		if ( turn is not null )
		{
			// Unreal turns a mesh about X for roll, Y for pitch and Z for yaw, a whole turn to the unit.
			effect.InitialRoll = Value( turn, 0, 360 );
			effect.InitialPitch = Value( turn, 1, 360 );
			effect.InitialYaw = Value( turn, 2, -360 );
		}
		if ( spin is not null ) effect.AngularVelocity = new ParticleVector3 { X = Value( spin, 1, 360 ), Y = Value( spin, 2, -360 ), Z = Value( spin, 0, 360 ) };
	}

	/// <summary>
	/// A particle's colour through its life: what it starts as, or what a module sets it to over its life,
	/// times what others scale that by. What is brighter than white is brightness, kept apart.
	/// </summary>
	static void ApplyColor( ParticleEffect effect, UnrealParticleSystem.Emitter source )
	{
		if ( !LifeColor( source, out var gradient, out float brightness ) ) return;
		effect.ApplyColor = true;
		effect.Brightness = brightness;
		effect.Gradient = new ParticleGradient { Type = ParticleGradient.ValueType.Gradient, Evaluation = ParticleGradient.EvaluationType.Life, GradientA = gradient };
	}

	static bool LifeColor( UnrealParticleSystem.Emitter source, out Gradient gradient, out float brightness )
	{
		const int Steps = 16;
		gradient = default;
		brightness = 1;
		var start = source.Value( "ParticleModuleColor", "StartColor" );
		var startAlpha = source.Value( "ParticleModuleColor", "StartAlpha" );
		var over = source.Value( "ParticleModuleColorOverLife", "ColorOverLife" );
		var overAlpha = source.Value( "ParticleModuleColorOverLife", "AlphaOverLife" );
		var scale = source.Value( "ParticleModuleColorScaleOverLife", "ColorScaleOverLife" );
		var scaleAlpha = source.Value( "ParticleModuleColorScaleOverLife", "AlphaScaleOverLife" );
		if ( start is null && over is null && scale is null && startAlpha is null && overAlpha is null && scaleAlpha is null ) return false;

		var colors = new Vector3[Steps + 1];
		var alphas = new float[Steps + 1];
		float peak = 0;
		for ( int i = 0; i <= Steps; i++ )
		{
			float time = i / (float)Steps;
			var from = over ?? start;
			var color = from is null ? Vector3.One : new Vector3( Mid( from, time, 0 ), Mid( from, time, 1 ), Mid( from, time, 2 ) );
			if ( scale is not null ) color *= new Vector3( Mid( scale, time, 0 ), Mid( scale, time, 1 ), Mid( scale, time, 2 ) );
			float alpha = (overAlpha ?? startAlpha) is { } a ? Mid( a, time, 0 ) : 1;
			if ( scaleAlpha is not null ) alpha *= Mid( scaleAlpha, time, 0 );
			colors[i] = new Vector3( MathF.Max( color.x, 0 ), MathF.Max( color.y, 0 ), MathF.Max( color.z, 0 ) );
			alphas[i] = Math.Clamp( alpha, 0, 1 );
			peak = MathF.Max( peak, MathF.Max( colors[i].x, MathF.Max( colors[i].y, colors[i].z ) ) );
		}

		brightness = MathF.Max( peak, 1 );
		gradient = new Gradient();
		for ( int i = 0; i <= Steps; i++ )
		{
			float time = i / (float)Steps;
			gradient.AddColor( time, new Color( colors[i].x / brightness, colors[i].y / brightness, colors[i].z / brightness ) );
			gradient.AddAlpha( time, alphas[i] );
		}
		return true;
	}

	static float Mid( UnrealDistribution value, float time, int channel ) => (value.At( time, channel ) + value.At( time, channel, true )) * 0.5f;

	/// <summary>
	/// Where an emitter's particles start: at a point, through a box, or in a sphere or a cylinder.
	/// </summary>
	ParticleEmitter AddEmitter( GameObject root, UnrealParticleSystem.Emitter source )
	{
		var origin = root;
		Vector3 box = Vector3.Zero;
		if ( source.Value( "ParticleModuleLocation", "StartLocation" ) is { } location )
		{
			var low = new Vector3( location.Entry( 0, 0 ), location.Entry( 0, 1 ), location.Entry( 0, 2 ) );
			var high = new Vector3( location.Entry( 0, 0, true ), location.Entry( 0, 1, true ), location.Entry( 0, 2, true ) );
			box = (high - low).Abs() * Scale;
			var centre = ToEngine( (low + high) * 0.5f );
			if ( centre != Vector3.Zero ) origin = new GameObject( root, true, "Origin" ) { LocalPosition = centre, NetworkMode = NetworkMode.Never };
		}

		if ( source.Module( "ParticleModuleLocationPrimitiveSphere" ) is { } ball )
		{
			var sphere = origin.AddComponent<ParticleSphereEmitter>();
			sphere.Radius = (UnrealDistribution.Read( ball.Struct( "StartRadius" ) )?.Peak ?? 50) * Scale;
			sphere.OnEdge = ball.Bool( "SurfaceOnly" );
			sphere.Velocity = 0;
			if ( ball.Bool( "Velocity" ) && UnrealDistribution.Read( ball.Struct( "VelocityScale" ) ) is { } outward ) sphere.RadialVelocity = Value( outward, 0, Scale );
			if ( !ball.Bool( "Negative_Z", true ) ) sphere.OneSidedAxes = ParticleSphereEmitter.EmitAxes.Z;
			return sphere;
		}
		if ( source.Module( "ParticleModuleLocationPrimitiveCylinder" ) is { } can )
		{
			// A cylinder stood on its height axis: a sphere pressed flat to its radius and stretched to its height.
			float radius = (UnrealDistribution.Read( can.Struct( "StartRadius" ) )?.Peak ?? 50) * Scale;
			float height = (UnrealDistribution.Read( can.Struct( "StartHeight" ) )?.Peak ?? 50) * Scale;
			var sphere = origin.AddComponent<ParticleSphereEmitter>();
			sphere.Radius = MathF.Max( radius, 0.01f );
			sphere.OnEdge = false;
			sphere.Velocity = 0;
			float tall = height * 0.5f / MathF.Max( radius, 0.01f );
			sphere.DistanceBias = can.String( "HeightAxis", "PMLPC_HEIGHTAXIS_Z" ) switch
			{
				"PMLPC_HEIGHTAXIS_X" => new Vector3( tall, 1, 1 ),
				"PMLPC_HEIGHTAXIS_Y" => new Vector3( 1, tall, 1 ),
				_ => new Vector3( 1, 1, tall )
			};
			if ( can.Bool( "RadialVelocity" ) && UnrealDistribution.Read( can.Struct( "VelocityScale" ) ) is { } outward ) sphere.RadialVelocity = Value( outward, 0, Scale );
			return sphere;
		}
		if ( box != Vector3.Zero )
		{
			var made = origin.AddComponent<ParticleBoxEmitter>();
			made.Size = box;
			return made;
		}
		var point = origin.AddComponent<ParticleSphereEmitter>();
		point.Radius = 0;
		point.Velocity = 0;
		return point;
	}

	/// <summary>
	/// The product, through a particle's life, of the values several modules scale it by.
	/// </summary>
	static ParticleFloat Over( UnrealParticleSystem.Emitter source, (string Module, string Name)[] values, int channel )
	{
		const int Steps = 16;
		var found = new List<UnrealDistribution>();
		foreach ( var (module, name) in values )
			if ( source.Value( module, name ) is { } value ) found.Add( value );
		if ( found.Count == 0 ) return 1;
		if ( found.Count == 1 ) return Value( found[0], channel, 1 );

		var curve = new Curve();
		for ( int i = 0; i <= Steps; i++ )
		{
			float time = i / (float)Steps, product = 1;
			foreach ( var value in found ) product *= Mid( value, time, channel );
			curve.AddPoint( new Curve.Frame( time, product ) { Mode = Curve.HandleMode.Linear } );
		}
		return new ParticleFloat { Type = ParticleFloat.ValueType.Curve, Evaluation = ParticleFloat.EvaluationType.Life, CurveA = curve };
	}

	/// <summary>
	/// One number of a module's value as the engine keeps a particle's: fixed, picked between two,
	/// or a curve over the time the table covers.
	/// </summary>
	static ParticleFloat Value( UnrealDistribution value, int channel, float scale, float span = 1 )
	{
		if ( value.Entries == 1 )
		{
			float low = value.Entry( 0, channel ) * scale, high = value.Entry( 0, channel, true ) * scale;
			return low == high ? low : new ParticleFloat( low, high );
		}

		Curve Curve( bool high )
		{
			var curve = new Curve();
			for ( int i = 0; i < value.Entries; i++ )
				curve.AddPoint( new Curve.Frame( Math.Clamp( value.Time( i ) / span, 0, 1 ), value.Entry( i, channel, high ) * scale ) { Mode = Sandbox.Curve.HandleMode.Linear } );
			return curve;
		}
		if ( !value.Ranged ) return new ParticleFloat { Type = ParticleFloat.ValueType.Curve, Evaluation = ParticleFloat.EvaluationType.Life, CurveA = Curve( false ) };
		return new ParticleFloat { Type = ParticleFloat.ValueType.CurveRange, Evaluation = ParticleFloat.EvaluationType.Life, CurveA = Curve( false ), CurveB = Curve( true ) };
	}
}
