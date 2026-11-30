using System.Runtime.CompilerServices;
using Sandbox.ModelEditor.Nodes;
using Vec3 = System.Numerics.Vector3;

namespace RealVirtuality;

/// <summary>
/// Which form of a P3D to build. The spawnable prop is the default; the world streamer and
/// the destruction components ask for the others as child resources of the same model.
/// </summary>
internal sealed record ModelOptions
{
	/// <summary>
	/// Built for a fixed place in the world: no skeleton, mass or simulated physics.
	/// </summary>
	public bool Placed { get; init; }

	/// <summary>
	/// With <see cref="Placed"/>, keeps the collision and prop data a damageable building needs.
	/// </summary>
	public bool BuildingShell { get; init; }

	/// <summary>
	/// The interior level seen from a crew position, or zero for the exterior.
	/// </summary>
	public float CrewView { get; init; }

	/// <summary>
	/// Rigged for a building's collapse animation, with a fixed root for the masonry that stays put.
	/// </summary>
	public bool AnimatedStructure { get; init; }

	/// <summary>
	/// Replacement textures by hidden selection name.
	/// </summary>
	public IReadOnlyDictionary<string, string> TextureOverrides { get; init; }

	public RvDamageMaterials Damage { get; init; }

	/// <summary>
	/// A backpack model worn on the soldier's back.
	/// </summary>
	public string Backpack { get; init; }
}

/// <summary>
/// Builds a model from a P3D: visual levels with their materials, proxies, and either
/// the authored collision or a ragdoll for the rigs that can support one.
/// </summary>
internal sealed partial class ModelLoader( ArchiveAsset asset, string modelPath, ModelOptions options = null ) : ResourceLoader<RvGameMount>
{
	const int MaxLods = 8;

	/// <summary>
	/// A flat card with at most this many indices is a tree's far silhouette.
	/// </summary>
	const int SilhouetteIndices = 36;

	/// <summary>
	/// The simplified shadow caster of a vegetation model, and the visual levels it replaces.
	/// </summary>
	internal sealed record ShadowBuffer( Model Model, int Levels );
	internal static readonly ConditionalWeakTable<Model, ShadowBuffer> ShadowBuffers = new();

	// Indirect draws take one argument table per render mesh. Keep single-mesh views
	// of the same runtime meshes so bark, leaves and proxies each use their own indices.
	internal static readonly ConditionalWeakTable<Model, List<Mesh>[]> PlacementDrawMeshes = new();
	static readonly ConditionalWeakTable<Mesh, Model> indirectParts = new();
	internal static Model IndirectPart( Mesh mesh ) => indirectParts.GetValue( mesh, m => Model.Builder.AddMesh( m, 0 ).Create() );

	readonly ModelOptions options = options ?? new();

	bool Placed => options.Placed;
	bool IsExterior => options.CrewView == 0;
	bool IsNightLampFixture =>
		(Host.Profile.RunwayLightFolder is { } runway && modelPath.StartsWith( runway, StringComparison.OrdinalIgnoreCase ))
		|| (Host.Profile.StreetLampFolder is { } lamp && modelPath.StartsWith( lamp, StringComparison.OrdinalIgnoreCase ))
		|| modelPath.Contains( "/lamps/", StringComparison.OrdinalIgnoreCase )
		|| modelPath.Contains( "/lampposts/", StringComparison.OrdinalIgnoreCase )
		|| modelPath.Contains( "lampa", StringComparison.OrdinalIgnoreCase );

	bool IsBuildingModel => Placed && IsExterior
		&& (modelPath.Contains( "/structures", StringComparison.OrdinalIgnoreCase )
			|| modelPath.Contains( "/buildings", StringComparison.OrdinalIgnoreCase )
			|| modelPath.Contains( "/house", StringComparison.OrdinalIgnoreCase ));

	/// <summary>
	/// A variant of this model that keeps its skin.
	/// </summary>
	ModelLoader Variant( ModelOptions variant ) =>
		new( asset, modelPath, variant with { TextureOverrides = options.TextureOverrides } );

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Model;
		if ( Placed )
			return null;

		if ( name == "character.skel" )
		{
			type = ResourceType.AnimationSkeleton;
			return new MotionLoader();
		}

		if ( name.StartsWith( "motions/", StringComparison.Ordinal ) && name.EndsWith( ".anim", StringComparison.Ordinal ) )
		{
			if ( ResolveMotion( name["motions/".Length..^".anim".Length] ) is not { } motion )
				return null;

			type = ResourceType.AnimationClip;
			return new MotionLoader( motion );
		}

		var building = Host.Definitions.Building( modelPath );

		switch ( name )
		{
			case "gunner.vmdl":
				return Variant( new() { Placed = true, CrewView = LodResolution.GunnerView } );

			case "pilot.vmdl":
				return Variant( new() { Placed = true, CrewView = LodResolution.PilotView } );

			case "cargo.vmdl":
				return Variant( new() { Placed = true, CrewView = LodResolution.CargoView } );

			case "destroyed_building.vmdl" when options.Damage is null && building?.DestroyedFacade is { } destroyed:
				return Variant( new() { Damage = destroyed } );

			case "damaged_building.vmdl" when building?.FacadeDamage is { } damaged:
				return Variant( new() { Placed = true, BuildingShell = true, Damage = damaged } );

			case "building.vmdl":
				return Variant( new() { Placed = true, BuildingShell = true } );

			case "animated.vmdl" when !options.AnimatedStructure:
				return Variant( new() { AnimatedStructure = true, Damage = options.Damage } );

			case "placed.vmdl":
				return Variant( new() { Placed = true } );
		}

		return null;
	}

	/// <summary>
	/// A clip is addressed either by the RTM's own path, or as a move set and one of its states.
	/// </summary>
	CharacterMoves.Motion ResolveMotion( string name )
	{
		int split = name.IndexOf( '/' );
		if ( split < 0 )
			return null;

		var motion = name.EndsWith( ".rtm", StringComparison.Ordinal )
			? new CharacterMoves.Motion( name, 0 )
			: Host.Definitions.Moves.Find( name[..split], name[(split + 1)..] );

		return motion is not null && Host.FindContent( motion.Path ) is not null ? motion : null;
	}

	Model builtBuilding;
	internal bool BuildingReady => builtBuilding.IsValid();

	protected override object Load()
	{
		if ( BuildingReady )
			return builtBuilding;

		Model model = null;
		foreach ( var _ in Build( new OdolModel( asset.Read(), options.TextureOverrides ), null, null, result => model = result ) ) { }
		if ( options.BuildingShell )
			builtBuilding = model;
		return model;
	}

	// Workers read the archive and unpack the authored levels. Engine mesh, material and
	// physics creation stays on the main thread, with a scheduling point after each mesh.
	internal IEnumerable<bool> PrefetchBuilding()
	{
		var preparation = Host.PrepareBuilding( () =>
		{
			var source = new OdolModel( asset.Read(), options.TextureOverrides );
			var levels = new LevelCache( source, false );
			var parts = new AttachedModelParts( Host );
			var textures = Host.ModelTextures( source, modelPath, index => levels[index], parts );
			foreach ( var resolution in new[] { LodResolution.Geometry, LodResolution.FireGeometry, LodResolution.Roadway } )
			{
				int index = source.FindLod( resolution );
				if ( index >= 0 )
					_ = levels[index];
			}
			return ((source, levels, parts), textures);
		} );

		while ( !preparation.IsCompleted )
			yield return false;

		if ( BuildingReady || preparation.IsCanceled )
			yield break;

		var (source, levels, parts) = preparation.Result;
		foreach ( var step in Build( source, levels, parts, result => builtBuilding = result ) )
			yield return step;
	}

	IEnumerable<bool> Build( OdolModel source, LevelCache prepared, AttachedModelParts attachments, Action<Model> finish )
	{
		var visuals = Enumerable.Range( 0, source.Resolutions.Length )
			.Where( i => IsExterior ? LodResolution.IsVisual( source.Resolutions[i] ) : source.Resolutions[i] == options.CrewView )
			.OrderBy( i => source.Resolutions[i] ).ToArray();

		if ( visuals.Length == 0 )
			yield break;

		var builder = Model.Builder.WithName( Path );

		if ( !Placed || options.BuildingShell )
		{
			float health = Host.Definitions.Health( RelativePath[..^".vmdl".Length], modelPath );
			if ( float.IsFinite( health ) && health > 0 )
				builder.WithData( new ModelPropData { Health = health } );
		}

		var pivots = Placed ? null : RigPivots( source );
		bool skinned = pivots is not null;
		if ( skinned )
			AddCharacterBones( builder, source, pivots );

		if ( !Placed && float.IsFinite( source.Mass ) && source.Mass > 0 )
			builder.WithMass( source.Mass );

		bool foliage = source.IsVegetation;
		if ( !skinned && !foliage && (!Placed || options.BuildingShell) )
			AddMemoryAttachments( builder, source );

		var levels = prepared ?? new LevelCache( source, skinned );
		attachments ??= new AttachedModelParts( Host );
		var placementMeshes = Placed && !options.BuildingShell && IsExterior ? new List<Mesh>[MaxLods] : null;
		var lods = new List<int>();
		foreach ( var step in AddVisualLods( builder, source, levels, visuals, attachments, skinned, foliage, placementMeshes, lods ) )
			yield return step;

		if ( options.AnimatedStructure )
		{
			finish( builder.Create() );
			yield break;
		}

		if ( skinned && AddCharacterPhysics( builder, source, pivots, BodyRoot( source ) ) )
		{
			finish( builder.Create() );
			yield break;
		}

		if ( (Placed && !options.BuildingShell) || foliage )
		{
			var model = builder.Create();
			if ( placementMeshes is not null )
			{
				PlacementDrawMeshes.Add( model, placementMeshes );
				if ( foliage ) AddShadowBuffer( model, source, levels, lods.ToArray() );
			}

			finish( model );
			yield break;
		}

		AddCollision( builder, source, levels, attachments );
		yield return true;
		finish( builder.Create() );
	}

	/// <summary>
	/// Decoded levels of the model being built. Several build steps look at the same ones.
	/// </summary>
	sealed class LevelCache( OdolModel source, bool skinned )
	{
		readonly Dictionary<int, OdolModel.MeshData> levels = [];

		public OdolModel.MeshData this[int index]
		{
			get
			{
				// Only a drawn level may borrow a closer one's geometry. Shadow, collision and fire levels are read as authored.
				if ( !levels.TryGetValue( index, out var data ) )
					levels[index] = data = LodResolution.IsVisual( source.Resolutions[index] )
						? source.ReadVisualLod( index, skinned: skinned )
						: source.ReadLod( index, skinned: skinned );

				return data;
			}
		}
	}

	/// <summary>
	/// Picks up to <see cref="MaxLods"/> of the authored levels, spread evenly from nearest to farthest.
	/// Returns the source level for each engine LOD.
	/// </summary>
	IEnumerable<bool> AddVisualLods( ModelBuilder builder, OdolModel source, LevelCache levels, int[] visuals, AttachedModelParts attachments, bool skinned, bool foliage, List<Mesh>[] placementMeshes, List<int> lods )
	{
		void AddMesh( Mesh mesh, int lod )
		{
			builder.AddMesh( mesh, lod );
			if ( placementMeshes is not null )
				(placementMeshes[lod] ??= []).Add( mesh );
		}

		int last = visuals.Length - 1;
		int count = Math.Min( visuals.Length, MaxLods );
		var choices = Enumerable.Range( 0, count ).Select( i => (int)MathF.Round( i * last / (float)Math.Max( count - 1, 1 ) ) ).ToArray();
		bool splitDoors = Placed && IsExterior && source.Doors.Count > 0;

		if ( splitDoors )
			KeepDoorsSeparable( source, levels, visuals, choices );

		var points = levels[visuals[0]].Positions;
		float radius = points.Length == 0 ? 1 : Vec3.Distance( points.Aggregate( Vec3.Min ), points.Aggregate( Vec3.Max ) ) * 0.5f;

		// Door separation can select the identical source mesh at several distances.
		// Keep the first switch for each distinct mesh and clear unused native slots.
		var slots = Enumerable.Range( 0, count ).Where( i => i == 0 || choices[i] != choices[i - 1] ).ToArray();
		for ( int i = slots.Length; i < MaxLods; i++ )
			builder.WithLodDistance( i, 0 );

		var nearest = levels[visuals[0]];
		var face = nearest.Proxies.Any( proxy => proxy.Path == Host.Profile.HeadProxy ) ? Host.FaceFor( modelPath ) : null;
		string skin = face?.Texture is { Length: > 0 } faceTexture && Host.Find( faceTexture ) is not null ? faceTexture : null;
		var bodyBones = skinned ? source.BoneNames : [];
		var head = FindHead( nearest, face, skin, bodyBones );
		var backpack = FindBackpack( bodyBones );

		for ( int lod = 0; lod < slots.Length; lod++ )
		{
			int slot = slots[lod];
			int index = visuals[choices[slot]];
			float resolution = source.Resolutions[index];
			var geometry = levels[index];
			if ( splitDoors )
				geometry = geometry.WithOpenedDoors( source.Doors );

			// The final vegetation level contains the original textured silhouette cards.
			bool silhouette = index == visuals[^1] && geometry.Indices.Length <= SilhouetteIndices;

			foreach ( var group in geometry.DrawGroups() )
			{
				var (texture, material) = group.Key;
				var surface = material is null && IsExterior && foliage && texture.Length > 0
					? ObjectSurface.FoliageCard( Host, texture, silhouette )
					: MaterialFor( SkinTexture( texture, skin ), material );

				AddMesh( BuildMesh( geometry, group, surface, layeredShell: options.BuildingShell && material?.Kind == OdolModel.MaterialKind.Layered ), lod );
				yield return true;
			}

			if ( geometry.Proxies.Length != 0 )
			{
				foreach ( var part in attachments.Parts( geometry, resolution, modelPath ) )
				{
					foreach ( var group in part.DrawGroups() )
					{
						AddMesh( BuildMesh( part, group, MaterialFor( group.Key.Texture, group.Key.Multi ) ), lod );
						yield return true;
					}
				}
			}

			// Native switch units equal 100 * projected distance in inches / viewport width.
			// Preserve the near/far clutter transition range at a 1920-pixel reference width.
			float transition = Math.Max( 120, radius * 40 ) * MathF.Pow( 0.3f, 2f * (count - 1 - slot) / Math.Max( count - 1, 1 ) );
			builder.WithLodDistance( lod, lod == 0 ? 0 : transition * RvUtility.Inches * (100f / 1920f) );

			foreach ( var proxy in levels[index].Proxies )
			{
				foreach ( var mesh in backpack?.MeshesFor( proxy, resolution ) ?? [] )
					AddMesh( mesh, lod );

				foreach ( var mesh in head?.MeshesFor( proxy, resolution ) ?? [] )
					AddMesh( mesh, lod );
			}
		}

		lods.AddRange( slots.Select( slot => visuals[choices[slot]] ) );
	}

	/// <summary>
	/// Some distant facades bake the closed door into the wall. Reuse the preceding
	/// separable mesh once that door disappears from the skeleton.
	/// </summary>
	void KeepDoorsSeparable( OdolModel source, LevelCache levels, int[] visuals, int[] choices )
	{
		var required = levels[visuals[0]].VertexDoors.Where( door => door >= 0 ).Distinct().ToArray();

		// The static shell excludes the entire moving door. Authored LODs
		// drop separate handle bones before they drop the door leaf.
		var doorBones = required.Select( door => source.BoneNames[source.Doors[door].Bone] ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		required = required.Where( door => !doorBones.Contains( source.BoneParents[source.Doors[door].Bone] ) ).ToArray();

		for ( int i = 1; i < choices.Length; i++ )
		{
			while ( choices[i] > choices[i - 1] && required.Except( levels[visuals[choices[i]]].VertexDoors ).Any() )
				choices[i]--;
		}
	}

	Material MaterialFor( string texture, OdolModel.ModelMaterial material ) => options.Damage is null
		? Host.Surface( texture, material, IsNightLampFixture, IsBuildingModel )
		: options.Damage.Surface( Host, texture, material );

	/// <summary>
	/// Past the nearest levels a tree is a few flat cards, which would cast a card-shaped shadow.
	/// Vegetation ships a simplified crown for exactly this. Use it wherever it is cheaper than the visual mesh.
	/// </summary>
	void AddShadowBuffer( Model model, OdolModel source, LevelCache levels, int[] lods )
	{
		int shadow = source.FindLod( LodResolution.ShadowBuffer );
		int solid = source.FindLod( LodResolution.Geometry );
		if ( shadow < 0 || solid < 0 || !levels[solid].ExplicitShadowBuffer )
			return;

		var geometry = levels[shadow];
		var sections = geometry.Sections.Where( section => !section.IsEmpty ).ToArray();

		// Retain the visual silhouette once its mesh is already cheaper.
		int replaced = 0;
		for ( int i = 0; i < lods.Length; i++ )
		{
			if ( levels[lods[i]].Indices.Length > geometry.Indices.Length )
				replaced |= 1 << i;
		}

		if ( replaced == 0 || sections.Length == 0 || !sections.All( section => section.Multi is null && Host.Find( section.Texture ) is not null ) )
			return;

		var caster = Model.Builder.WithName( $"{Path}/shadow-buffer" );
		var parts = new List<Mesh>();
		foreach ( var group in sections.GroupBy( section => section.Texture ) )
		{
			var mesh = BuildMesh( geometry, group, ObjectSurface.FoliageCard( Host, group.Key, true ) );
			caster.AddMesh( mesh, 0 );
			parts.Add( mesh );
		}
		var shadowModel = caster.Create();
		PlacementDrawMeshes.Add( shadowModel, [parts] );
		ShadowBuffers.Add( model, new ShadowBuffer( shadowModel, replaced ) );
	}

	/// <summary>
	/// Sockets for the destruction effects that configs attach by memory point name.
	/// </summary>
	void AddMemoryAttachments( ModelBuilder builder, OdolModel source )
	{
		int memory = source.FindLod( LodResolution.Memory );
		if ( memory < 0 )
			return;

		var definitions = Host.Definitions;
		var points = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		var positions = source.ReadLod( memory, pointSelections: points ).Positions;

		foreach ( var (name, index) in points )
		{
			if ( (uint)index < positions.Length && definitions.DestructionSockets.Contains( name ) )
				builder.AddAttachment( name, RvUtility.EnginePoint( positions[index] ), Rotation.Identity );
		}
	}

	/// <summary>
	/// Collision for a prop or a damageable building, from the Geometry and Roadway levels.
	/// </summary>
	void AddCollision( ModelBuilder builder, OdolModel source, LevelCache levels, AttachedModelParts attachments )
	{
		int fireLod = source.FindLod( LodResolution.FireGeometry );
		if ( fireLod >= 0 )
		{
			var fire = levels[fireLod];
			if ( Placed )
				fire = fire.WithOpenedDoors( source.Doors );

			if ( Host.DominantImpactSurface( fire ) is { } surface )
				builder.WithSurface( surface );
		}

		bool hasCollision = false;

		foreach ( float resolution in new[] { LodResolution.Geometry, LodResolution.Roadway } )
		{
			int index = source.FindLod( resolution );
			if ( index < 0 )
				continue;

			// Standalone props can simulate the convex pieces authored in the Geometry LOD.
			var components = !Placed && resolution == LodResolution.Geometry ? new List<int[]>() : null;
			var collision = Placed ? levels[index] : source.ReadLod( index, components );

			foreach ( var part in attachments.Parts( collision, resolution ).Where( part => part.Indices.Length > 0 ) )
			{
				var indices = part.Indices.ToArray();
				RvUtility.ReverseTriangles( indices );
				builder.AddCollisionMesh( part.Positions.Select( RvUtility.EnginePoint ).ToArray(), indices );
				hasCollision = true;
			}

			if ( Placed )
				collision = collision.WithOpenedDoors( source.Doors );

			if ( collision.Indices.Length == 0 )
				continue;

			hasCollision = true;

			if ( components is { Count: > 0 } )
			{
				AddHulls( builder, collision, components );
				continue;
			}

			RvUtility.ReverseTriangles( collision.Indices );
			builder.AddCollisionMesh( collision.Positions.Select( RvUtility.EnginePoint ).ToArray(), collision.Indices );
		}

		// Some portable props supply their only convex components in Fire Geometry.
		if ( !Placed && !hasCollision && fireLod >= 0 )
		{
			var components = new List<int[]>();
			var fire = source.ReadLod( fireLod, components );
			AddHulls( builder, fire, components );
		}
	}

	static void AddHulls( ModelBuilder builder, OdolModel.MeshData mesh, List<int[]> components )
	{
		foreach ( var members in components )
			builder.AddCollisionHull( members.Select( vertex => RvUtility.EnginePoint( mesh.Positions[vertex] ) ).ToArray() );
	}
}
