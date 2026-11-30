namespace Diesel;

static partial class UnitModel
{
	public sealed record DoorPart( Model Model, Transform Target, Transform Closed, Vector3 Pivot, bool StartsOpen, float Initial, int Group );

	static Result BuildArticulatedDoor( BundleDatabase database, MapMaterials materials, string unit, string resourceName,
		string materialVariation, string variation, ArticulatedDoorDefinition definition )
	{
		string path = Xml( database.Find( "unit", unit ) ).Element( "object" ).Attribute( "file" );
		var obj = Xml( database.Find( "object", path ) );
		var file = new ModelFile( database.Find( "model", path ) );
		var nodes = file.RigNodes.ToDictionary( n => n.Id );
		var rest = file.Pose( null, 0 );
		System.Numerics.Matrix4x4.Invert( file.NodePose( rest, obj.Element( "diesel" ).Attribute( "orientation_object" ) ), out var root );
		var moving = new HashSet<ulong>();
		var parts = new List<DoorPart>();
		foreach ( var motion in definition.Parts )
		{
			string name = motion.Root;
			var hinge = nodes.Values.Single( n => n.Name == IdString.Hash( name ) );
			bool Descends( uint id )
			{
				while ( id != 0 ) { if ( id == hinge.Id ) return true; id = nodes[id].Parent; }
				return false;
			}
			var selected = nodes.Values.Where( n => Descends( n.Id ) ).Select( n => n.Name ).ToHashSet();
			var tracks = file.ControllerTracks( new HashSet<ulong> { hinge.Name }, includeDescendants: false );
			var authored = file.NodePose( rest, name ) * root;
			System.Numerics.Matrix4x4.Invert( authored, out var inverse );
			var target = ModelFile.Convert( inverse * file.NodePose( file.Pose( null, motion.Open, tracks ), name ) * root );
			var closed = ModelFile.Convert( inverse * file.NodePose( file.Pose( null, motion.Closed, tracks ), name ) * root );
			var pivot = ModelFile.Convert( authored ).Position;
			var leaf = BuildCore( database, materials, unit, resourceName + "." + name, materialVariation, variation, false, selected,
				runtimeVisibility: definition.Visibility );
			if ( leaf?.Model is null ) throw new InvalidDataException( $"Missing moving door geometry {unit}/{name}." );
			parts.Add( new( leaf.Model, target, closed, pivot, motion.StartsOpen, 1, motion.Group ) );
			moving.UnionWith( selected );
		}
		moving.UnionWith( definition.Omit.Select( IdString.Hash ) );
		var frame = BuildCore( database, materials, unit, resourceName, materialVariation, variation, false, moving, true,
			runtimeVisibility: definition.Visibility );
		return (frame ?? Result.Empty) with { DoorParts = parts };
	}
}
