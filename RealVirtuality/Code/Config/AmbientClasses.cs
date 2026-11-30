namespace RealVirtuality;

/// <summary>
/// CfgNonAIVehicles: the birds and insects the engine scatters around the player.
/// </summary>
internal sealed class AmbientClasses
{
	const string PlaceholderModel = "core/default/default.p3d";

	public ClassHierarchy Hierarchy { get; } = new();
	public Dictionary<string, float> Speeds { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, float> Heights { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, string> MoveSets { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, object[]> FlightSounds { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, object[]> Calls { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Every class that names a model, in the order the addons declare them.
	/// </summary>
	public List<(string Name, string Model)> Models { get; } = [];

	public void Read( RvConfig config )
	{
		if ( !config.Classes.TryGetValue( "CfgNonAIVehicles", out var ambient ) )
			return;

		foreach ( var (name, definition) in ambient.Classes )
		{
			if ( !string.IsNullOrEmpty( definition.Parent ) )
				Hierarchy.Parents[name] = definition.Parent;

			if ( definition.Number( "maxSpeed", -1 ) is var speed && speed > 0 )
				Speeds[name] = speed;

			if ( definition.Number( "avgHeight", -1 ) is var height && height >= 0 )
				Heights[name] = height;

			if ( definition.Text( "moves" ) is { Length: > 0 } moves )
				MoveSets[name] = moves;

			if ( definition.OptionalArray( "flySound" ) is { } buzz )
				FlightSounds[name] = buzz;

			if ( definition.OptionalArray( "singSound" ) is { } call )
				Calls[name] = call;

			if ( definition.Text( "model" ) is not { Length: > 0 } model )
				continue;

			var path = RvUtility.ModelPath( model );
			if ( !path.Equals( PlaceholderModel, StringComparison.OrdinalIgnoreCase ) )
				Models.Add( (name, path) );
		}
	}
}
