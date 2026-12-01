using Cyberpunk2077.Red;

namespace Cyberpunk2077;

/// <summary>
/// An animated part of a weapon, such as its receiver, barrel or magazine: its rig, the clips that animate it (null
/// if none), and the meshes skinned to it.
/// </summary>
internal sealed record WeaponPart( string Name, RedResourceRef Rig, RedResourceRef Clips, IReadOnlyList<RedResourceRef> Meshes );

/// <summary>
/// Reads a weapon's parts from its appearance resource (.app). An appearance's components are in its compiledData:
/// an entAnimatedComponent per part (a rig, and clip sets under animations.gameplay, the dual-wield ones marked by
/// variable names), and entSkinnedMeshComponents whose skinning binding names the part they deform with.
/// </summary>
internal static class WeaponAppearance
{
	public static IReadOnlyList<WeaponPart> Read( GameMount mount, string path )
	{
		var resource = mount.OpenResource( RedResourceRef.FromPath( path ) ) ?? throw new FileNotFoundException( $"{path} isn't in the archives." );
		var appearance = resource.Objects( "appearances" ).FirstOrDefault() ?? throw new InvalidDataException( $"{path} has no appearances." );
		var data = appearance.Buffer( "compiledData" )?.Data ?? throw new InvalidDataException( $"{path} has no components." );
		var components = RedPackage.Read( data );

		var meshes = components
			.Where( c => c.Type == "entSkinnedMeshComponent" && c.Ref( "mesh" ) is { IsEmpty: false } mesh && !IsShadow( mesh ) )
			.GroupBy( c => c.Object( "skinning" )?.String( "bindName" ) ?? "" )
			.ToDictionary( g => g.Key, g => g.Select( c => c.Ref( "mesh" ) ).ToList() );

		return components
			.Where( c => c.Type == "entAnimatedComponent" && c.Ref( "rig" ) is { IsEmpty: false } )
			.Select( c =>
			{
				var name = c.String( "name" ) ?? "";
				var clips = c.Object( "animations" )?.Objects( "gameplay" ).FirstOrDefault( e => e.Array( "variableNames" ).Count == 0 )?.Ref( "animSet" );
				return new WeaponPart( name, c.Ref( "rig" ), clips is { IsEmpty: false } ? clips : null, meshes.GetValueOrDefault( name ) ?? [] );
			} )
			.ToList();
	}

	static bool IsShadow( RedResourceRef mesh ) => mesh.Path?.Contains( "_shadow", StringComparison.OrdinalIgnoreCase ) == true;
}
