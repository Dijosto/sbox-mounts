using System.Collections.Generic;

namespace Unity.Formats;

/// <summary>
/// A tree of game objects, as a prefab or a scene stores it. Positions and rotations are in Unity's space.
/// </summary>
internal sealed class UnityHierarchy
{
	public sealed class Node
	{
		public string Name;
		public int Index;
		public int Parent = -1;
		public bool Active;
		public UnityAsset Transform;
		public UnityAsset GameObject;
		public System.Numerics.Vector3 Position;
		public System.Numerics.Quaternion Rotation;
		public System.Numerics.Vector3 Scale;
		public System.Numerics.Matrix4x4 World;
		public System.Numerics.Quaternion WorldRotation;

		/// <summary>
		/// The object's components other than its transform, with Unity's class id for each.
		/// </summary>
		public List<UnityAsset> Components = [];
	}

	public List<Node> Nodes { get; } = [];
	readonly Dictionary<UnityAsset, int> byTransform = [];

	/// <summary>
	/// Reads the tree under a game object.
	/// </summary>
	public static UnityHierarchy FromGameObject( UnityAsset root )
	{
		var hierarchy = new UnityHierarchy();
		var transform = TransformOf( root, root.Read() );
		if ( transform.IsValid ) hierarchy.Add( transform, -1 );
		return hierarchy;
	}

	/// <summary>
	/// Reads the trees under every root transform of a scene file.
	/// </summary>
	public static UnityHierarchy FromScene( UnityFile scene )
	{
		var hierarchy = new UnityHierarchy();
		foreach ( var info in scene.Data.Objects )
		{
			if ( info.ClassId != ClassId.Transform && info.ClassId != ClassId.RectTransform ) continue;
			var transform = scene.Asset( info.PathId );
			if ( hierarchy.byTransform.ContainsKey( transform ) ) continue;
			var data = transform.Read();
			if ( !data.Pointer( "m_Father" ).IsNull ) continue;
			hierarchy.Add( transform, -1, data );
		}
		return hierarchy;
	}

	public int IndexOf( UnityAsset transform ) => byTransform.GetValueOrDefault( transform, -1 );

	static UnityAsset TransformOf( UnityAsset gameObject, UnityStruct data )
	{
		foreach ( UnityStruct entry in data.Array( "m_Component" ) )
		{
			var component = gameObject.Resolve( entry.Pointer( "component" ) );
			if ( component.ClassId is ClassId.Transform or ClassId.RectTransform ) return component;
		}
		return default;
	}

	/// <summary>
	/// Works out again where every object is, after any were moved within their parents.
	/// </summary>
	public void Place()
	{
		foreach ( var node in Nodes )
		{
			var local = System.Numerics.Matrix4x4.CreateScale( node.Scale )
				* System.Numerics.Matrix4x4.CreateFromQuaternion( node.Rotation )
				* System.Numerics.Matrix4x4.CreateTranslation( node.Position );
			node.World = node.Parent < 0 ? local : local * Nodes[node.Parent].World;
			node.WorldRotation = node.Parent < 0 ? node.Rotation : System.Numerics.Quaternion.Normalize( Nodes[node.Parent].WorldRotation * node.Rotation );
		}
	}

	void Add( UnityAsset transform, int parent, UnityStruct data = null )
	{
		data ??= transform.Read();
		var gameObject = transform.Resolve( data.Pointer( "m_GameObject" ) );
		var owner = gameObject.Read();
		if ( owner is null ) return;

		var rotation = data.Struct( "m_LocalRotation" );
		var position = data.Struct( "m_LocalPosition" );
		var scale = data.Struct( "m_LocalScale" );
		var node = new Node
		{
			Name = owner.String( "m_Name" ),
			Index = Nodes.Count,
			Parent = parent,
			Active = owner.Bool( "m_IsActive" ),
			Transform = transform,
			GameObject = gameObject,
			Position = new( position.Float( "x" ), position.Float( "y" ), position.Float( "z" ) ),
			Rotation = new( rotation.Float( "x" ), rotation.Float( "y" ), rotation.Float( "z" ), rotation.Float( "w" ) ),
			Scale = new( scale.Float( "x" ), scale.Float( "y" ), scale.Float( "z" ) )
		};

		var local = System.Numerics.Matrix4x4.CreateScale( node.Scale )
			* System.Numerics.Matrix4x4.CreateFromQuaternion( node.Rotation )
			* System.Numerics.Matrix4x4.CreateTranslation( node.Position );
		node.World = parent < 0 ? local : local * Nodes[parent].World;
		node.WorldRotation = parent < 0 ? node.Rotation : System.Numerics.Quaternion.Normalize( Nodes[parent].WorldRotation * node.Rotation );

		foreach ( UnityStruct entry in owner.Array( "m_Component" ) )
		{
			var component = gameObject.Resolve( entry.Pointer( "component" ) );
			if ( component.IsValid && component != transform ) node.Components.Add( component );
		}

		Nodes.Add( node );
		byTransform[transform] = node.Index;
		foreach ( UnityStruct child in data.Array( "m_Children" ) )
		{
			var childTransform = transform.Resolve( child.AsPointer() );
			if ( childTransform.IsValid ) Add( childTransform, node.Index );
		}
	}
}
