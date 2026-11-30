using System.Globalization;
using System.Text.RegularExpressions;

namespace RealVirtuality;

/// <summary>
/// Adds an island's wildlife to its terrain: the birds and insects its CfgWorlds class lists.
/// Arma 2 islands weigh each species by habitat. Arma 3 islands define spawn zones with population rules.
/// </summary>
internal static class AmbientLife
{
	/// <summary>
	/// The Arma 2 species groups that fly.
	/// </summary>
	static readonly string[] FlyingGroups = ["BigBirds", "Birds", "BigInsects", "BigInsectsAquatic", "SmallInsects", "NightInsects"];

	const string AquaticGroup = "BigInsectsAquatic";
	const string BirdGroup = "Birds";

	/// <summary>
	/// Arma 3 islands describe their wildlife as zones, older ones as a list of species.
	/// </summary>
	public static void Attach( GameObject ground, RvGameMount host, RvConfig zones, RvConfig species )
	{
		if ( zones is not null )
			AttachZones( ground, host, zones );
		else if ( species is not null )
			AttachSpecies( ground, host, species );
	}

	static void AttachSpecies( GameObject ground, RvGameMount host, RvConfig ambient )
	{
		foreach ( var group in FlyingGroups )
		{
			var birds = ambient.Classes.GetValueOrDefault( group );
			if ( birds?.Classes.GetValueOrDefault( "Species" ) is not { } species || birds.Number( "radius", 0 ) <= 0 )
				continue;

			// The group's cost expression says when it is active.
			var cost = birds.Text( "cost" ) ?? "";
			var activity = Regex.IsMatch( cost, @"\b1\s*-\s*night\b", RegexOptions.IgnoreCase ) ? RvAmbientFlight.Activity.Day
				: Regex.IsMatch( cost, @"\bnight\b", RegexOptions.IgnoreCase ) ? RvAmbientFlight.Activity.Night
				: RvAmbientFlight.Activity.Any;

			foreach ( var (name, rule) in species.Classes )
			{
				if ( !host.Definitions.FlyingAnimals.TryGetValue( name, out var animal ) )
					continue;

				var probability = HabitatProbability.Read( rule, false );
				var nearBody = HabitatProbability.Read( rule, true );
				if ( probability == Vector3.Zero && nearBody == Vector3.Zero )
					continue;

				var flight = AddFlight( ground, host, name, animal, birds.Number( "radius", 0 ) );
				flight.ActivePeriod = activity;
				flight.Probability = probability.x;
				if ( nearBody != probability )
					flight.NearBodyProbability = nearBody;

				flight.MeadowProbability = probability.y;
				flight.ForestProbability = probability.z;
				flight.WaterOnly = group == AquaticGroup;
				flight.FliesOverSea = group == BirdGroup || flight.WaterOnly;
			}
		}
	}

	static void AttachZones( GameObject ground, RvGameMount host, RvConfig zones )
	{
		foreach ( var zone in zones.Classes.Values )
		{
			float radius = zone.Number( "areaSpawnRadius", 0 );
			if ( radius <= 0 || zone.Classes.GetValueOrDefault( "Species" ) is not { } species )
				continue;

			foreach ( var (name, rule) in species.Classes )
			{
				if ( rule.Number( "maxWorldCount", 0 ) <= 0 )
					continue;

				var population = rule.Text( "maxCircleCount" ) ?? rule.Number( "maxCircleCount", 0 ).ToString( CultureInfo.InvariantCulture );

				if ( !host.Definitions.FlyingAnimals.TryGetValue( name, out var animal ) )
					continue;

				var flight = AddFlight( ground, host, name, animal, radius );
				flight.PopulationRule = population;
				flight.SpawnInterval = zone.Number( "spawnInterval", 8 );
				flight.FliesOverSea = true;
			}
		}
	}

	static RvAmbientFlight AddFlight( GameObject ground, RvGameMount host, string name, FlyingAnimal animal, float radius )
	{
		var flight = ground.AddComponent<RvAmbientFlight>();
		flight.Species = name;
		flight.ModelPath = $"mount://{host.Ident}/{animal.Model}.vmdl";

		if ( animal.MoveSet is not null && host.Definitions.Moves.Find( animal.MoveSet, "Fly" ) is { } move && host.FindContent( move.Path ) is not null )
			flight.FlightClip = $"{flight.ModelPath}/motions/{animal.MoveSet.ToLowerInvariant()}/fly.anim";

		flight.CallSound = animal.Call;
		flight.FlightSound = animal.FlightSound;
		flight.Height = animal.Height * RvUtility.Inches;
		flight.Speed = animal.Speed * RvUtility.Inches;
		flight.Radius = radius * RvUtility.Inches;
		return flight;
	}
}
