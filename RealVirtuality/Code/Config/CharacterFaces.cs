namespace RealVirtuality;

/// <summary>
/// Resolves the head model, face texture and neutral expression a soldier's body uses,
/// from CfgHeads, CfgFaces and each unit's face type.
/// </summary>
internal sealed class CharacterFaces
{
	internal sealed record Face( string Model, string Texture, string Neutral );
	readonly Dictionary<string, (string Parent, string Neutral)> expressions = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> headModels = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, (string Head, string Texture)> defaults = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, (string Parent, string FaceType)> units = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> modelUnits = new( StringComparer.OrdinalIgnoreCase );

	internal void Add( RvConfig config )
	{
		if ( config.Classes.TryGetValue( "CfgHeads", out var heads ) )
			foreach ( var (name, node) in heads.Classes )
			{
				if ( node.Text( "model" ) is string path )
					headModels[name] = ModelPath( path );
				var neutral = node.Classes.GetValueOrDefault( "Grimaces" )?.Classes.GetValueOrDefault( "NeutralFace" )?.Text( "anim" );
				var known = expressions.GetValueOrDefault( name );
				expressions[name] = (Inherits( node, known.Parent ), Clean( neutral ) ?? known.Neutral);
			}
		if ( config.Classes.TryGetValue( "CfgFaces", out var faces ) )
			foreach ( var (name, node) in faces.Classes )
			{
				if ( !node.Classes.TryGetValue( "Default", out var face ) )
					continue;
				var previous = defaults.GetValueOrDefault( name );
				defaults[name] = (face.Text( "head" ) ?? previous.Head, face.Text( "texture" ) ?? previous.Texture);
			}
		if ( config.Classes.TryGetValue( "CfgVehicles", out var vehicles ) )
			foreach ( var (name, node) in vehicles.Classes )
			{
				string type = node.Text( "faceType" );
				var unit = units.GetValueOrDefault( name );
				units[name] = (Inherits( node, unit.Parent ), type ?? unit.FaceType);
				if ( node.Text( "model" ) is not string path )
					continue;
				if ( type is not null )
					modelUnits[ModelPath( path )] = name;
				else
					modelUnits.TryAdd( ModelPath( path ), name );
			}
	}

	internal Face For( string body, string defaultType )
	{
		string unit = modelUnits.GetValueOrDefault( body ), type = null;
		for ( int depth = 0; depth < 64 && unit is not null && units.TryGetValue( unit, out var info ); depth++ )
		{
			type = info.FaceType;
			if ( type is not null )
				break;
			unit = info.Parent;
		}
		if ( !defaults.TryGetValue( type ?? defaultType, out var face ) )
			face = defaults.GetValueOrDefault( defaultType );
		if ( face.Head is null || !headModels.TryGetValue( face.Head, out var head ) )
			return null;
		string name = face.Head, neutral = null;
		for ( int depth = 0; depth < 64 && name is not null && expressions.TryGetValue( name, out var entry ); depth++ )
		{
			if ( entry.Neutral is not null )
			{
				neutral = entry.Neutral;
				break;
			}
			name = entry.Parent;
		}
		return new( head, Clean( face.Texture ), neutral );
	}

	/// <summary>
	/// An addon that patches a class without naming its base keeps the base it already had.
	/// </summary>
	static string Inherits( RvConfig node, string previous ) => string.IsNullOrEmpty( node.Parent ) ? previous : node.Parent;

	static string Clean( string path ) => path is null ? null : RvUtility.NormalizePath( path );
	static string ModelPath( string path ) => RvUtility.ModelPath( path );
}
