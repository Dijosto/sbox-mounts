namespace RealVirtuality;

/// <summary>
/// A surface for one of the game's sound environments: an engine surface with the soldier's own footsteps.
/// </summary>
internal sealed class FootstepSurfaceLoader( string environment, string gait ) : ResourceLoader<RvGameMount>
{
	const string DefaultGait = "default";

	/// <summary>
	/// The engine surface whose physics and impact effects a sound environment borrows.
	/// </summary>
	internal static string BaseName( string environment ) => environment switch
	{
		"dirt" or "forest" or "gravel" or "gravel2" or "sand" or "mud" => "dirt",
		"grass" or "drygrass" => "grass",
		"water" => "water",
		"wood" or "wood_int" or "parkety" => "wood",
		"metal" or "steel" or "wave_plate" => "metal",
		"carpet" => "fabric",
		_ => "default"
	};

	/// <summary>
	/// Registers an environment's footstep samples as a sound event per gait, and the surface that plays them.
	/// </summary>
	/// <param name="entries">The environment's samples, either bare or as { gait, sample } pairs.</param>
	internal static void Register( RvGameMount host, MountContext context, string environment, object[] entries )
	{
		var gaits = new Dictionary<string, List<SoundSample>>();

		foreach ( var entry in entries.OfType<object[]>() )
		{
			string gait = DefaultGait;
			var sample = entry;
			if ( entry is [string movement, object[] nested] )
			{
				gait = movement.ToLowerInvariant();
				sample = nested;
			}

			if ( SoundSample.Read( host, sample, requireContent: false ) is not { } sound )
				continue;

			if ( !gaits.TryGetValue( gait, out var sounds ) )
				gaits[gait] = sounds = [];

			sounds.Add( sound );
		}

		foreach ( var (gait, samples) in gaits )
		{
			// The variations of a gait share the first sample's levels.
			var first = samples[0];
			context.Add( ResourceType.GameResource, $"footsteps/{environment}/{gait}.sound",
				new SoundEventLoader( samples.Select( sample => sample.File ).ToArray(), first.Volume, first.Pitch, first.Distance ) );
		}

		string step = gaits.ContainsKey( "walk" ) ? "walk" : DefaultGait;
		if ( gaits.ContainsKey( step ) )
			context.Add( ResourceType.GameResource, $"surfaces/footsteps/rv_{environment}.surface", new FootstepSurfaceLoader( environment, step ) );
	}

	protected override object Load()
	{
		var basis = Surface.FindByName( BaseName( environment ) );
		var sounds = basis.SoundCollection;
		sounds.FootLeft = sounds.FootRight = GameResource.Load<SoundEvent>( $"mount://{Host.Ident}/footsteps/{environment}/{gait}.sound" );

		return new Surface
		{
			BaseSurface = basis.ResourcePath,
			AudioSurface = basis.AudioSurface,
			Friction = basis.Friction,
			Density = basis.Density,
			Elasticity = basis.Elasticity,
			PrefabCollection = basis.PrefabCollection,
			ImpactEffects = basis.ImpactEffects,
			ScrapeEffects = basis.ScrapeEffects,
			SoundCollection = sounds
		};
	}
}
