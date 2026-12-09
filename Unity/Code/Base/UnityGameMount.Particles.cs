using Sandbox;
using Unity.Base;
using Sandbox.Mounting;
using Sandbox.Resources;
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Formats;
using Quaternion = System.Numerics.Quaternion;

namespace Unity.Base;

public abstract partial class UnityGameMount
{
	readonly Dictionary<string, (string Path, UnityAsset Root)> prefabs = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<UnityAsset, Effect> effects = [];
	readonly Dictionary<(UnityAsset Texture, int Columns, int Rows, bool ByRow), Texture> sheets = [];
	readonly Dictionary<(Texture Texture, Vector2 Origin), Sprite> sprites = [];

	/// <summary>
	/// The particle systems of a prefab that are switched on and draw something, each with the object it is on,
	/// and how long the ones that don't loop take to play out.
	/// </summary>
	sealed record Effect( List<(UnityHierarchy.Node Node, UnityParticles Particles)> Systems, List<(int Parent, int Child, UnityParticles.SubEmitter Sub)> Fed, float Length, EffectRig Rig )
	{
		/// <summary>
		/// For each system its prefab's clip switches on and off, whether it is on at each of the clip's frames;
		/// null for one that is always on.
		/// </summary>
		public bool[][] Shown { get; init; } = [];
		public float ShownRate { get; init; } = 30;
		public bool ShownLoops { get; init; }

		/// <summary>
		/// The trails its objects leave as they move, each on the object it is drawn for.
		/// </summary>
		public List<(UnityHierarchy.Node Node, UnityAsset Trail)> Trails { get; init; } = [];
	}

	/// <summary>
	/// The objects of an effect that its scripts move with particle systems on or under them, parents first: each
	/// one's object, the one above it among them, if any, and where it rests within that. The systems are put on
	/// objects made of them, and the motions played on those.
	/// </summary>
	sealed record EffectRig( int[] Nodes, int[] Parents, string[] Names, Transform[] Rests, (UnityMotion Motion, int Object)[] Motions )
	{
		/// <summary>
		/// For a prefab that draws nothing but particles, so has no model to animate: the frames of the clip its
		/// animator plays, each object placed within the one above it, as the objects' places instead of their rests.
		/// </summary>
		public List<Transform[]> Frames { get; init; }
		public float FrameRate { get; init; } = 30;
		public bool Loops { get; init; }
	}

	/// <summary>
	/// Makes one of the game's effects: the model of what its prefab draws, if it draws anything, and an object
	/// for each of its particle systems. The path is the one the game lists the prefab by, in any case.
	/// Returns null if the mount knows no such prefab.
	/// </summary>
	internal GameObject CreateEffect( string unityPath, GameObject parent = null )
	{
		var effect = BuildEffect( unityPath, parent );
		if ( effect is null ) return null;
		effect.Flags |= GameObjectFlags.NotSaved;
		effect.NetworkMode = NetworkMode.Never;
		effect.Enabled = true;
		return effect;
	}

	/// <summary>
	/// Whether a prefab is drawn as a picture, with a sprite on the object at its top: the game turns those to its
	/// camera, as it does its bloons, and turns them only about the way it looks.
	/// </summary>
	internal bool IsPicture( string unityPath )
	{
		if ( !prefabs.TryGetValue( unityPath, out var prefab ) || prefab.Root.Read() is not { } root ) return false;
		foreach ( UnityStruct component in root.Array( "m_Component" ) )
		{
			if ( prefab.Root.Resolve( component.Pointer( "component" ) ).ClassId == ClassId.SpriteRenderer ) return true;
		}
		return false;
	}

	/// <summary>
	/// How long an effect's particle systems that don't loop take to play out, in seconds: the longest any of
	/// them emits for, with the longest its particles last. Zero if they all loop, or the path isn't a prefab's.
	/// </summary>
	internal float EffectLength( string unityPath ) => prefabs.TryGetValue( unityPath, out var prefab ) ? ReadEffect( prefab.Root ).Length : 0;

	/// <summary>
	/// Builds an effect switched off, so that nothing of it starts before it is whole.
	/// </summary>
	GameObject BuildEffect( string unityPath, GameObject parent )
	{
		if ( !prefabs.TryGetValue( unityPath, out var prefab ) ) return null;
		var root = new GameObject( parent, false, System.IO.Path.GetFileNameWithoutExtension( prefab.Path ) );
		UnityMotionPlayer player = null;
		Model carrier = null;

		if ( IsModel( prefab.Path ) && Model.Load( $"mount://{Ident}/{prefab.Path}.vmdl" ) is { IsError: false } model )
		{
			var drawn = new GameObject( root, true, "Model" );
			if ( model.BoneCount == 0 ) drawn.AddComponent<ModelRenderer>().Model = model;
			else
			{
				var renderer = drawn.AddComponent<SkinnedModelRenderer>();
				renderer.Model = model;
				renderer.UseAnimGraph = false;
				player = UnityMotionPlayer.Follow( renderer, false );
				carrier = model;
				if ( model.AnimationCount > 0 )
				{
					renderer.Sequence.Name = model.GetAnimationName( 0 );
					renderer.Sequence.Looping = true;
				}
			}
		}

		// The systems on objects the model has bones for go where those bones are animated to.
		var carried = CarriersOf( carrier );
		var hosts = AddSystems( root, ReadEffect( prefab.Root ), false, carried, SwitchedBy( carrier ) );
		if ( carried is not null ) player?.Carry( hosts );
		return root;
	}

	/// <summary>
	/// The objects of a model's prefab that its bones carry particle systems for, or null if none.
	/// </summary>
	static HashSet<int> SwitchedBy( Model model ) => model is not null && model.GetData<UnityMotions>() is { SwitchNodes.Length: > 0 } data ? [.. data.SwitchNodes] : null;

	static HashSet<int> CarriersOf( Model model ) => model is not null && model.GetData<UnityMotions>() is { CarrierNodes.Length: > 0 } data ? [.. data.CarrierNodes] : null;

	/// <summary>
	/// Makes a prefab's particle systems under an object: all of them, or only those that start by themselves
	/// when the prefab is made, with the ones they feed. The systems on objects its scripts move are moved with them.
	/// </summary>
	Dictionary<int, GameObject> AddSystems( GameObject root, Effect read, bool onlyAwake, HashSet<int> carried = null, HashSet<int> modelSwitched = null, bool asleepToo = false )
	{
		// A model's bones carry the systems on objects they were made for; the others the prefab's scripts move
		// are put on objects made to be moved as they are.
		GameObject[] rigged = null;
		bool Carried( int node ) => carried is not null && carried.Contains( node );
		if ( read.Rig is { } rig && read.Systems.Any( s => Array.IndexOf( rig.Nodes, s.Node.Index ) >= 0 && !Carried( s.Node.Index ) ) )
		{
			var holder = new GameObject( root, true, "Moved" );
			rigged = new GameObject[rig.Nodes.Length];
			for ( int i = 0; i < rigged.Length; i++ )
			{
				rigged[i] = new GameObject( rig.Parents[i] >= 0 ? rigged[rig.Parents[i]] : holder, true, rig.Names[i] ) { LocalTransform = rig.Rests[i] };
			}
			var player = holder.AddComponent<UnityRigPlayer>( false );
			player.Objects = rigged;
			player.Rests = rig.Rests;
			player.Motions = rig.Motions;
			player.Frames = rig.Frames;
			player.FrameRate = rig.FrameRate;
			player.Loops = rig.Loops;
			player.Enabled = true;
		}

		// A system another feeds makes no particles of its own: it is given them where the other's are.
		var writer = new EffectWriter( this );
		var made = new ParticleEffect[read.Systems.Count];
		var hosts = new Dictionary<int, GameObject>();
		for ( int i = 0; i < made.Length; i++ )
		{
			bool fed = false;
			foreach ( var feed in read.Fed ) fed |= feed.Child == i && (!onlyAwake || asleepToo || read.Systems[feed.Parent].Particles.PlaysOnAwake);
			var (node, particles) = read.Systems[i];
			if ( onlyAwake && !asleepToo && !fed && !particles.PlaysOnAwake ) continue;

			// A model's clips are chosen as the game wants: its player switches the systems they switch. Without
			// one, what the first clip switches is left out of what a model shows.
			bool switched = i < read.Shown.Length && read.Shown[i] is not null;
			bool byModel = modelSwitched is not null && modelSwitched.Contains( node.Index );
			if ( onlyAwake && switched && !byModel ) continue;
			int on = rigged is null || Carried( node.Index ) ? -1 : Array.IndexOf( read.Rig.Nodes, node.Index );
			made[i] = writer.Write( root, node, particles, fed, on >= 0 ? rigged[on] : null );
			hosts.TryAdd( node.Index, made[i].GameObject );
		}
		foreach ( var (feeder, child, sub) in read.Fed )
		{
			if ( made[feeder] is not null && made[child] is not null ) EffectWriter.Feed( made[feeder], made[child], read.Systems[child].Particles, sub );
		}

		// The systems the clip switches on start when it does, and stop when it switches them off.
		var switching = new List<(GameObject, bool[])>();
		for ( int i = 0; i < made.Length && i < read.Shown.Length; i++ )
		{
			if ( made[i] is null || read.Shown[i] is not { Length: > 0 } on ) continue;
			if ( modelSwitched is not null && modelSwitched.Contains( read.Systems[i].Node.Index ) ) continue;
			made[i].GameObject.Enabled = on[0];
			switching.Add( (made[i].GameObject, on) );
		}
		if ( switching.Count > 0 )
		{
			var switcher = root.AddComponent<UnitySwitches>( false );
			switcher.Switched = [.. switching];
			switcher.FrameRate = read.ShownRate;
			switcher.Loops = read.ShownLoops;
			switcher.Enabled = true;
		}

		// A trail is drawn where its object goes: one the model's bones carry is put where its bone is.
		foreach ( var (node, trail) in read.Trails )
		{
			var drawn = writer.WriteTrail( root, node, trail, Carried( node.Index ) );
			if ( Carried( node.Index ) ) hosts.TryAdd( node.Index, drawn.GameObject );
		}
		return hosts;
	}

	static readonly Dictionary<string, UnityGameMount> live = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Gives an object drawing one of a game's prefabs what the prefab has that its model doesn't: the particle
	/// systems that start by themselves when it is made, or all of them for a game that starts them all. Returns
	/// what holds them, or null if it has none, or the model isn't a prefab of a mounted game's.
	/// </summary>
	internal static GameObject AddParticles( GameObject on, Model model ) => AddParticles( on, model, out _ );

	/// <summary>
	/// As <see cref="AddParticles(GameObject, Model)"/>, with what holds each system, by the index of its object
	/// among the prefab's.
	/// </summary>
	internal static GameObject AddParticles( GameObject on, Model model, out Dictionary<int, GameObject> hosts )
	{
		hosts = null;
		const string scheme = "mount://";
		if ( Application.IsHeadless || !on.IsValid() || model is null || model.IsError || model.ResourcePath is not { } path ) return null;
		if ( !path.StartsWith( scheme, StringComparison.OrdinalIgnoreCase ) || !path.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) ) return null;
		int slash = path.IndexOf( '/', scheme.Length );
		if ( slash < 0 ) return null;

		UnityGameMount mount;
		lock ( live )
		{
			if ( !live.TryGetValue( path[scheme.Length..slash], out mount ) ) return null;
		}
		if ( !mount.prefabs.TryGetValue( path[(slash + 1)..^".vmdl".Length], out var prefab ) ) return null;
		var read = mount.ReadEffect( prefab.Root );
		bool all = mount.PlaysAllShown;
		if ( !all && !read.Systems.Any( s => s.Particles.PlaysOnAwake ) && read.Trails.Count == 0 ) return null;
		var byModel = SwitchedBy( model );
		if ( read.Trails.Count == 0 && !read.Systems.Select( ( s, i ) => i >= read.Shown.Length || read.Shown[i] is null || (byModel?.Contains( s.Node.Index ) ?? false) ).Any( x => x ) ) return null;

		var holder = new GameObject( on, true, "Particles" ) { Flags = GameObjectFlags.NotSaved, NetworkMode = NetworkMode.Never };
		hosts = mount.AddSystems( holder, read, true, CarriersOf( model ), SwitchedBy( model ), all );
		return holder;
	}

	/// <summary>
	/// The objects of a prefab's scripts move that particle systems sit on or under, to be made objects of.
	/// Null if its scripts move none.
	/// </summary>
	EffectRig Rig( UnityHierarchy hierarchy, List<(UnityHierarchy.Node Node, UnityParticles Particles)> systems )
	{
		if ( systems.Count == 0 ) return null;
		var found = new List<ScriptedMotion>();
		ReadMotions( hierarchy, found );
		found.RemoveAll( m => m.Target < 0 || m.Kind is not (UnityMotion.Kinds.Spin or UnityMotion.Kinds.Turn or UnityMotion.Kinds.Scale or UnityMotion.Kinds.Move) );

		// A prefab with a model has its clips played by the model's bones; one of particles alone, by the objects made.
		var clip = ModelWriter.DrawsSomething( hierarchy, null ) ? null : ModelWriter.FirstClip( hierarchy );
		if ( found.Count == 0 && clip is null ) return null;

		var targets = found.Select( m => m.Target ).ToHashSet();
		bool Moved( int index )
		{
			if ( clip is not null ) return true;
			for ( ; index >= 0; index = hierarchy.Nodes[index].Parent ) if ( targets.Contains( index ) ) return true;
			return false;
		}

		// Objects are listed parents first.
		var needed = new SortedSet<int>();
		foreach ( var (node, _) in systems )
		{
			if ( !Moved( node.Index ) ) continue;
			for ( int index = node.Index; index >= 0 && needed.Add( index ); index = hierarchy.Nodes[index].Parent ) { }
		}
		if ( needed.Count == 0 ) return null;

		var nodes = needed.ToArray();
		var at = new Dictionary<int, int>();
		for ( int i = 0; i < nodes.Length; i++ ) at[nodes[i]] = i;
		Transform Place( UnityHierarchy.Node node ) => new( ToEngine( node.World.Translation ), ToEngine( node.WorldRotation ) );
		var parents = new int[nodes.Length];
		var names = new string[nodes.Length];
		var rests = new Transform[nodes.Length];
		for ( int i = 0; i < nodes.Length; i++ )
		{
			var node = hierarchy.Nodes[nodes[i]];
			parents[i] = node.Parent >= 0 && at.TryGetValue( node.Parent, out int parent ) ? parent : -1;
			names[i] = node.Name;
			rests[i] = parents[i] >= 0 ? Place( hierarchy.Nodes[node.Parent] ).ToLocal( Place( node ) ) : Place( node );
		}
		var motions = found.Where( m => at.ContainsKey( m.Target ) ).Select( m => (EngineMotion( hierarchy, m, [] ), at[m.Target]) ).ToArray();
		var frames = clip is { } played ? ModelWriter.Sample( this, hierarchy, nodes, played.Targets, played.Clip ) : null;
		if ( frames is null && motions.Length == 0 ) return null;
		return new( nodes, parents, names, rests, motions )
		{
			Frames = frames,
			FrameRate = clip?.Clip.FrameRate ?? 30,
			Loops = clip?.Clip.Loops ?? false
		};
	}

	/// <summary>
	/// Reads a prefab's particle systems. Read once, however often the effect is made.
	/// </summary>
	Effect ReadEffect( UnityAsset root )
	{
		lock ( effects )
		{
			if ( effects.TryGetValue( root, out var known ) ) return known;
		}

		// Where a prefab was left standing when it was made means nothing: it is put where it is wanted.
		var hierarchy = UnityHierarchy.FromGameObject( root );
		if ( hierarchy.Nodes.Count > 0 && hierarchy.Nodes[0].Position != default )
		{
			hierarchy.Nodes[0].Position = default;
			hierarchy.Place();
		}
		var systems = new List<(UnityHierarchy.Node, UnityParticles)>();
		var assets = new List<UnityAsset>();
		var hidden = new bool[hierarchy.Nodes.Count];
		float length = 0;

		// What the prefab's clip switches on and off as it plays, frame by frame: an object switched off when the
		// prefab is made may be switched on by it.
		var clip = ModelWriter.FirstClip( hierarchy );
		var allSwitches = ModelWriter.ReadSwitches( hierarchy, ModelWriter.AllClips( hierarchy, null ) );
		var switches = clip is { } played ? allSwitches.FirstOrDefault( c => c.Clip == played.Clip ).On ?? [] : [];

		// Any of the prefab's clips may switch an object on: a model of it shows it as the clip it plays has it.
		var switchedOn = allSwitches.SelectMany( c => c.On ).Where( o => Array.IndexOf( o.Value, true ) >= 0 ).Select( o => o.Key ).ToHashSet();
		bool SwitchedOn( UnityHierarchy.Node node ) => node.Active || switchedOn.Contains( node.Index );

		// A trail is left by an object shown when the prefab is made: nothing here switches one on later.
		var trails = new List<(UnityHierarchy.Node, UnityAsset)>();
		bool Shows( UnityHierarchy.Node node )
		{
			for ( int index = node.Index; index >= 0; index = hierarchy.Nodes[index].Parent ) if ( !hierarchy.Nodes[index].Active ) return false;
			return true;
		}

		foreach ( var node in hierarchy.Nodes )
		{
			hidden[node.Index] = !SwitchedOn( node ) || (node.Parent >= 0 && hidden[node.Parent]);
			if ( hidden[node.Index] ) continue;

			UnityAsset system = default, renderer = default;
			foreach ( var component in node.Components )
			{
				if ( component.ClassId == ClassId.ParticleSystem ) system = component;
				if ( component.ClassId == ClassId.ParticleSystemRenderer ) renderer = component;
				if ( component.ClassId == ClassId.TrailRenderer && Shows( node ) && EffectWriter.LeavesTrail( component ) ) trails.Add( (node, component) );
			}
			if ( !system.IsValid ) continue;

			// A system is made if it draws sprites or meshes, or leaves trails. The square Unity builds in is
			// drawn as a sprite.
			var particles = UnityParticles.Read( system, renderer );
			if ( !particles.Emits || !(EffectWriter.DrawsSprites( particles ) || EffectWriter.DrawsMeshes( particles ) || EffectWriter.LeavesTrails( particles )) ) continue;

			systems.Add( (node, particles) );
			assets.Add( system );
			if ( !particles.Looping ) length = MathF.Max( length, particles.Length );
		}

		// A system is fed by the first that names it as a sub-emitter, and never by itself.
		var fed = new List<(int, int, UnityParticles.SubEmitter)>();
		for ( int parent = 0; parent < systems.Count; parent++ )
		{
			foreach ( var sub in systems[parent].Item2.SubEmitters )
			{
				int child = assets.IndexOf( sub.System );
				if ( child < 0 || child == parent || sub.Type is not (UnityParticles.SubEmitterTypes.Birth or UnityParticles.SubEmitterTypes.Death) ) continue;
				bool taken = false;
				foreach ( var (_, other, _) in fed ) taken |= other == child;
				if ( !taken ) fed.Add( (parent, child, sub) );
			}
		}

		// When each system is switched on, if the clip switches it: on only while it and everything above it are.
		var shown = new bool[systems.Count][];
		for ( int i = 0; i < systems.Count; i++ )
		{
			bool[] on = null;
			bool off = false;
			for ( int index = systems[i].Item1.Index; index >= 0; index = hierarchy.Nodes[index].Parent )
			{
				if ( !switches.TryGetValue( index, out var own ) )
				{
					off |= !hierarchy.Nodes[index].Active;
					continue;
				}
				on ??= Enumerable.Repeat( true, own.Length ).ToArray();
				for ( int f = 0; f < on.Length; f++ ) on[f] &= own[f];
			}

			// Switched on only by a clip other than the first: off, unless a model plays that clip.
			if ( off ) on = Enumerable.Repeat( false, Math.Max( on?.Length ?? 1, 1 ) ).ToArray();
			shown[i] = on;
			if ( on is null || systems[i].Item2.Looping ) continue;
			if ( clip is not null && Array.IndexOf( on, true ) >= 0 ) length = MathF.Max( length, Array.IndexOf( on, true ) / clip.Value.Clip.FrameRate + systems[i].Item2.Length );
		}

		var rig = Rig( hierarchy, systems );
		lock ( effects ) return effects[root] = new( systems, fed, length, rig )
		{
			Trails = trails,
			Shown = shown,
			ShownRate = clip?.Clip.FrameRate ?? 30,
			ShownLoops = clip?.Clip.Loops ?? false
		};
	}

	readonly Dictionary<(UnityAsset Mesh, UnityAsset Material), Model> particleMeshes = [];

	/// <summary>
	/// A model of one mesh in one material, for particles that are meshes: as big in inches as the mesh is in
	/// Unity's units, since each particle scales it by its own size. It is drawn as a particle's sprite is: the
	/// material's picture, tinted, blended or added. Null if the mesh is empty.
	/// </summary>
	Model LoadParticleMesh( UnityAsset asset, UnityAsset material, UnityAsset texture, Color tint, bool additive ) =>
		LoadParticleMesh( asset, material, () => LoadBlendedMaterial( texture, tint, additive ) );

	/// <summary>
	/// A model of one mesh for particles that are meshes, drawn in the material given: the one its system's material
	/// makes, for a material of one of the game's own shaders.
	/// </summary>
	Model LoadParticleMesh( UnityAsset asset, UnityAsset material, Func<Material> drawnWith )
	{
		lock ( particleMeshes )
		{
			if ( particleMeshes.TryGetValue( (asset, material), out var known ) ) return known;
		}

		var source = UnityMesh.Read( asset );
		Model model = null;
		if ( source.VertexCount > 0 && source.Indices.Length >= 3 )
		{
			var vertices = new Vertex[source.VertexCount];
			var bounds = BBox.FromPositionAndSize( ToEngineDirection( source.Positions[0] ), 0 );
			for ( int i = 0; i < vertices.Length; i++ )
			{
				var position = ToEngineDirection( source.Positions[i] );
				bounds = bounds.AddPoint( position );
				vertices[i] = new()
				{
					Position = position,
					Normal = source.Normals is null ? Vector3.Up : ToEngineDirection( source.Normals[i] ).Normal,
					Uv = source.TexCoords is null ? default : new Vector2( source.TexCoords[i].x, 1 - source.TexCoords[i].y ),
					Color = Color32.White
				};
			}

			var indices = new List<int>();
			foreach ( var subMesh in source.SubMeshes )
			{
				// Mirroring an axis turns every triangle to face the other way.
				for ( int i = 0; i + 2 < subMesh.IndexCount; i += 3 )
				{
					indices.Add( source.Indices[subMesh.FirstIndex + i] + subMesh.BaseVertex );
					indices.Add( source.Indices[subMesh.FirstIndex + i + 2] + subMesh.BaseVertex );
					indices.Add( source.Indices[subMesh.FirstIndex + i + 1] + subMesh.BaseVertex );
				}
			}

			var mesh = new Mesh( drawnWith() ) { Bounds = bounds };
			mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
			mesh.CreateIndexBuffer( indices.Count, indices.ToArray() );
			model = Model.Builder.WithName( $"{source.Name}.particle" ).AddMesh( mesh ).Create();
		}
		lock ( particleMeshes ) return particleMeshes[(asset, material)] = model;
	}

	readonly Dictionary<(UnityAsset Material, Vector2 Pivot), Model> shadedQuads = [];

	// A quad a unit across reaches half of one each way from its middle.
	const float HalfQuad = 0.5f;

	/// <summary>
	/// The quad a particle drawn in one of the game's own shaders is: a unit across, facing forward with right and up
	/// as the camera sees it, moved by Unity's pivot (a share of its size right and up), in the material given. Its UVs
	/// run as Unity's quads do, from the bottom left.
	/// </summary>
	Model LoadShadedQuad( UnityAsset material, Vector2 pivot, Material drawnWith )
	{
		lock ( shadedQuads )
		{
			if ( shadedQuads.TryGetValue( (material, pivot), out var known ) ) return known;
		}

		Vertex Corner( float right, float up ) => new()
		{
			Position = new Vector3( 0, right + pivot.x, up + pivot.y ),
			Normal = Vector3.Forward,
			Uv = new Vector2( right + HalfQuad, HalfQuad - up ),
			Color = Color32.White
		};
		var vertices = new[] { Corner( -HalfQuad, -HalfQuad ), Corner( HalfQuad, -HalfQuad ), Corner( HalfQuad, HalfQuad ), Corner( -HalfQuad, HalfQuad ) };
		// Each triangle runs clockwise as the camera sees it, as the engine's front faces do.
		var indices = new[] { 3, 2, 1, 3, 1, 0 };
		var mesh = new Mesh( drawnWith ) { Bounds = BBox.FromPositionAndSize( new Vector3( 0, pivot.x, pivot.y ), 1 ) };
		mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
		mesh.CreateIndexBuffer( indices.Length, indices );
		var model = Model.Builder.WithName( $"unity/{material.Key}.quad" ).AddMesh( mesh ).Create();
		lock ( shadedQuads ) return shadedQuads[(material, pivot)] = model;
	}

	/// <summary>
	/// A texture holding a grid of frames, for particles to play through: every frame in turn, or each row
	/// as a sequence of its own.
	/// </summary>
	Texture LoadSheet( UnityAsset asset, int columns, int rows, bool byRow )
	{
		if ( asset.ClassId != ClassId.Texture2D ) return null;
		var key = (asset, columns, rows, byRow);
		lock ( sheets )
		{
			if ( sheets.TryGetValue( key, out var loaded ) ) return loaded;

			var source = UnityTexture.Read( asset );
			Texture texture = null;
			if ( source.Width > 0 && source.Height > 0 )
			{
				// A texture with sequences is made of its largest mip level alone.
				var builder = Texture.Create( source.Width, source.Height, FormatOf( source ) ).WithName( $"unity/{asset.Key}/{columns}x{rows}{(byRow ? "rows" : "")}" )
					.WithStaticUsage().WithData( source.Data, LargestMipSize( source ) );
				var frames = new List<Rect>();
				for ( int row = 0; row < rows; row++ )
				{
					for ( int column = 0; column < columns; column++ )
					{
						// The last frame of a row ends at the texture's edge, whatever rounding makes of the widths.
						float left = column / (float)columns, top = row / (float)rows;
						frames.Add( new Rect( left, top, MathF.Min( 1f / columns, 1 - left ), MathF.Min( 1f / rows, 1 - top ) ) );
					}
					if ( !byRow && row < rows - 1 ) continue;
					builder = builder.AddSequence( frames.ToArray(), SheetFrameRate );
					frames.Clear();
				}
				texture = builder.Finish();
			}
			return sheets[key] = texture;
		}
	}

	// The effect sets where in a sequence each particle is, so the rate the sequence would play at by itself is never used.
	const float SheetFrameRate = 1;

	// Compressed textures are stored as blocks of four pixels by four: eight bytes each, or sixteen with full alpha.
	const int BlockSize = 4, Dxt1BlockBytes = 8, Dxt5BlockBytes = 16, RgbaPixelBytes = 4;

	static int LargestMipSize( UnityTexture source )
	{
		int blocks = ((source.Width + BlockSize - 1) / BlockSize) * ((source.Height + BlockSize - 1) / BlockSize);
		return source.Format switch
		{
			UnityTexture.Encoding.Dxt1 => blocks * Dxt1BlockBytes,
			UnityTexture.Encoding.Dxt5 => blocks * Dxt5BlockBytes,
			_ => source.Width * source.Height * RgbaPixelBytes
		};
	}

	/// <summary>
	/// A sprite of one texture, held by a point of it. The origin is across and down the sprite, from 0 to 1.
	/// </summary>
	Sprite LoadSprite( Texture texture, Vector2 origin )
	{
		lock ( sprites )
		{
			if ( sprites.TryGetValue( (texture, origin), out var loaded ) ) return loaded;

			var sprite = Sprite.FromTexture( texture );
			sprite.Animations[0].Origin = origin;
			// Embedded, so a prefab made of an effect carries the sprite within it.
			sprite.EmbeddedResource = new EmbeddedResource { ResourceCompiler = "embed" };
			return sprites[(texture, origin)] = sprite;
		}
	}

	/// <summary>
	/// A prefab that has particle systems, as a prefab of the engine's particle effects.
	/// </summary>
	sealed class EffectLoader( string unityPath ) : ResourceLoader<UnityGameMount>
	{
		PrefabFile prefab;

		protected override object Load()
		{
			var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", System.IO.Path.GetFileNameWithoutExtension( unityPath ) ).WithMetadata( "Group", Host.Title );
			using ( builder.Scope() )
			{
				Game.ActiveScene.Enabled = false;
				if ( Host.BuildEffect( unityPath, null ) is { } effect ) effect.Enabled = true;
			}
			return prefab = builder.Create();
		}

		protected override void Shutdown()
		{
			PrefabBuilder.Destroy( prefab );
			base.Shutdown();
		}
	}

	/// <summary>
	/// Makes the engine's particle components of a Unity particle system: an effect and the renderer of its sprites
	/// on an object where the system's is, and under it the emitters, turned the way the system's shape is.
	/// </summary>
	sealed class EffectWriter( UnityGameMount Host )
	{
		const float Degrees = 180 / MathF.PI;

		// Unity's gravity, in its units a second squared.
		const float Gravity = 9.81f;

		// A direction this close to an axis, by its cosine, is taken to lie along it.
		const float Square = 0.999f;

		// Halfway through a particle's life, where a setting that varies over it is read when only one value can be kept.
		const float HalfLife = 0.5f;

		// Halfway between two colours, and across a sprite.
		const float Middle = 0.5f;

		/// <summary>
		/// What a particle's material comes to: its picture, the colour it is tinted, and whether it adds to
		/// what is behind it.
		/// </summary>
		readonly record struct Look( UnityAsset Texture, Color Tint, bool Additive );

		public static bool DrawsSprites( UnityParticles particles ) => particles.Drawn is { Mode: not UnityParticles.RenderModes.None } drawn
			&& drawn.Material.ClassId == ClassId.Material && !(drawn.Mode == UnityParticles.RenderModes.Mesh && drawn.Mesh.IsValid);

		public static bool DrawsMeshes( UnityParticles particles ) => particles.Drawn is { Mode: UnityParticles.RenderModes.Mesh } drawn
			&& drawn.Material.ClassId == ClassId.Material && drawn.Mesh.ClassId == ClassId.Mesh;

		public static bool LeavesTrails( UnityParticles particles ) => particles.Trails is { } trails && trails.Material.ClassId == ClassId.Material;

		public ParticleEffect Write( GameObject root, UnityHierarchy.Node node, UnityParticles particles, bool fed, GameObject on = null )
		{
			// A system on an object the prefab's scripts move sits on what is made of that object, where it is.
			var rotation = ToEngine( node.WorldRotation );
			var host = new GameObject( on ?? root, true, node.Name )
			{
				LocalPosition = on is null ? Host.ToEngine( node.World.Translation ) : Vector3.Zero,
				LocalRotation = on is null ? rotation : Rotation.Identity
			};

			// The objects made aren't scaled. What Unity scales a system by is put into its sizes and speeds instead.
			var world = node.World;
			var lossy = new Vector3( new Vector3( world.M11, world.M12, world.M13 ).Length, new Vector3( world.M21, world.M22, world.M23 ).Length, new Vector3( world.M31, world.M32, world.M33 ).Length );
			var own = new Vector3( MathF.Abs( node.Scale.X ), MathF.Abs( node.Scale.Y ), MathF.Abs( node.Scale.Z ) );
			var (shapeScale, grow) = particles.ScalingMode switch
			{
				UnityParticles.Scaling.Hierarchy => (lossy, Mean( lossy )),
				UnityParticles.Scaling.Local => (own, Mean( own )),
				_ => (lossy, 1f)
			};
			float length = Host.UnitsToInches * grow;

			var effect = host.AddComponent<ParticleEffect>();
			effect.MaxParticles = Math.Max( particles.MaxParticles, 1 );
			effect.Lifetime = Float( particles.StartLifetime );
			effect.TimeScale = particles.SimulationSpeed;
			effect.LocalSpace = particles.Space == UnityParticles.Spaces.Local ? 1 : 0;
			if ( particles.Looping && particles.Prewarm ) effect.PreWarm = particles.Duration;

			// Everything born in bursts at one moment is born at one point of the system's duration.
			float? born = BornAt( particles );

			// A system drawn in one of the game's own shaders is drawn in that shader, which colours it as the game does.
			var shaded = DrawsSprites( particles ) || DrawsMeshes( particles ) ? Host.LoadShadedParticleMaterial( particles.Drawn.Material ) : null;
			if ( shaded is not null )
			{
				if ( particles.Sheet is { OfSprites: false } shadedSheet && shadedSheet.TilesX * shadedSheet.TilesY > 1 ) WriteSheet( effect, shadedSheet );
				WriteSize( effect, particles, born, length, 1 );
				WriteRotation( effect, particles, born );
				WriteColor( effect, particles, Color.White );
				WriteMotion( effect, particles, rotation, length );
				WriteShaded( host, particles, shaded );
			}
			else
			{
				bool sprites = DrawsSprites( particles );
				var look = sprites ? ReadLook( particles.Drawn.Material ) : new Look( default, Color.White, false );
				Texture picture = null;
				if ( sprites && particles.Sheet is { OfSprites: false } sheet && sheet.TilesX * sheet.TilesY > 1 )
				{
					picture = Host.LoadSheet( look.Texture, sheet.TilesX, sheet.TilesY, sheet.SingleRow );
					if ( picture is not null ) WriteSheet( effect, sheet );
				}
				bool framed = picture is not null;
				picture ??= Host.LoadTexture( look.Texture ) ?? Texture.White;

				WriteSize( effect, particles, born, length, framed ? 1 : picture.Width / (float)Math.Max( picture.Height, 1 ) );
				WriteRotation( effect, particles, born );
				WriteColor( effect, particles, look.Tint );
				if ( sprites ) Linearise( effect );
				WriteMotion( effect, particles, rotation, length );
				if ( sprites ) WriteRenderer( host, particles, look, picture, length );
				var skin = DrawsMeshes( particles ) ? ReadLook( particles.Drawn.Material ) : default;
				if ( DrawsMeshes( particles ) && Host.LoadParticleMesh( particles.Drawn.Mesh, particles.Drawn.Material, skin.Texture, skin.Tint, skin.Additive ) is { } shape )
				{
					// A mesh aligned to its system is turned as the system is.
					var meshes = host.AddComponent<ParticleModelRenderer>();
					meshes.Choices = [shape];
					meshes.RotateWithGameObject = particles.Drawn.Alignment == UnityParticles.Alignments.Local;
					meshes.CastShadows = false;
				}
			}
			WriteTrails( host, particles, length );
			WriteDrift( host, particles, length );

			// Particles made where another system's are set off any way, at the speed the system starts them.
			if ( fed ) effect.StartVelocity = Float( particles.StartSpeed, length );
			else WriteEmitters( host, effect, particles, rotation, shapeScale, born, length );
			return effect;
		}

		/// <summary>
		/// Draws a system's particles in its material of one of the game's own shaders: quads facing as Unity's do, or
		/// its mesh, showing their frame of a sheet and handing the shader the numbers Unity packs behind their UV.
		/// </summary>
		void WriteShaded( GameObject host, UnityParticles particles, Material material )
		{
			var drawn = particles.Drawn;
			bool meshes = DrawsMeshes( particles );
			var renderer = host.AddComponent<UnityShadedParticles>();
			var pivot = new Vector2( drawn.Pivot.x, drawn.Pivot.y );
			var shape = meshes ? Host.LoadParticleMesh( drawn.Mesh, drawn.Material, () => material ) : Host.LoadShadedQuad( drawn.Material, pivot, material );
			renderer.ShapeName = meshes ? $"{Host.Ident}/{drawn.Mesh.Key}/{drawn.Material.Key}" : $"{Host.Ident}/{drawn.Material.Key}/{pivot.x}/{pivot.y}";
			if ( shape is not null ) UnityShadedParticles.Keep( renderer.ShapeName, shape );
			renderer.Facing = meshes
				? drawn.Alignment == UnityParticles.Alignments.Local ? UnityShadedParticles.Facings.ObjectMesh : UnityShadedParticles.Facings.Mesh
				: drawn.Mode switch
				{
					UnityParticles.RenderModes.Stretched => UnityShadedParticles.Facings.Stretched,
					UnityParticles.RenderModes.HorizontalBillboard => UnityShadedParticles.Facings.Particle,
					_ => drawn.Alignment switch
					{
						UnityParticles.Alignments.Local => UnityShadedParticles.Facings.Object,
						UnityParticles.Alignments.World => UnityShadedParticles.Facings.Particle,
						_ => UnityShadedParticles.Facings.Camera
					}
				};
			renderer.LengthScale = drawn.LengthScale;
			renderer.VelocityScale = drawn.VelocityScale;
			if ( particles.Sheet is { OfSprites: false } sheet && sheet.TilesX * sheet.TilesY > 1 )
			{
				renderer.TilesX = sheet.TilesX;
				renderer.TilesY = sheet.TilesY;
				renderer.SingleRow = sheet.SingleRow;
			}

			// Unity packs every stream but the position, normal, tangent and colour one after another into the texture
			// coordinates, the UV first: the four numbers after the UV's two are the ones handed on.
			var packed = new int[4];
			int at = 0;
			foreach ( var stream in drawn.Streams )
			{
				if ( stream is UnityParticles.VertexStreams.Position or UnityParticles.VertexStreams.Normal or UnityParticles.VertexStreams.Tangent or UnityParticles.VertexStreams.Color ) continue;
				int width = UnityParticles.VertexStreams.Width( stream );
				for ( int part = 0; part < width; part++ )
				{
					int slot = at + part - UvWidth;
					if ( slot >= 0 && slot < packed.Length ) packed[slot] = PackedSource( stream, part );
				}
				at += width;
			}
			renderer.Packed = packed;

			if ( particles.Custom is { } custom )
			{
				var numbers = new ParticleFloat[8];
				var colours = new ParticleGradient[2];
				for ( int set = 0; set < 2; set++ )
				{
					for ( int part = 0; part < 4; part++ ) numbers[set * 4 + part] = Float( custom.Vectors[set][part] );
					var colour = custom.Colours[set];
					colours[set] = colour.Mode is UnityMinMaxGradient.Modes.Color or UnityMinMaxGradient.Modes.TwoColors
						? colour.MaxColor
						: new ParticleGradient { Type = ParticleGradient.ValueType.Gradient, GradientA = ToGradient( colour.MaxGradient ) };
				}
				renderer.Custom = numbers;
				renderer.CustomColours = colours;
				renderer.CustomIsColour = [custom.Colour[0], custom.Colour[1]];
			}
		}

		// The UV's two numbers come before the ones packed behind it.
		const int UvWidth = 2;

		/// <summary>
		/// What one number of a stream packed behind the UV is, for the renderer to work out each particle's.
		/// </summary>
		static int PackedSource( int stream, int part ) => stream switch
		{
			>= UnityParticles.VertexStreams.Custom1X and < UnityParticles.VertexStreams.Custom1X + 4 => UnityShadedParticles.Streams.Custom + part,
			>= UnityParticles.VertexStreams.Custom2X and < UnityParticles.VertexStreams.Custom2X + 4 => UnityShadedParticles.Streams.Custom + 4 + part,
			UnityParticles.VertexStreams.AgePercent => UnityShadedParticles.Streams.AgePercent,
			UnityParticles.VertexStreams.InvStartLifetime => UnityShadedParticles.Streams.InvStartLifetime,
			_ => UnityShadedParticles.Streams.Nothing
		};

		/// <summary>
		/// Has one system make its particles where another's are: as many at once as its first burst, and as
		/// many a second as its rate, for each of the other's.
		/// </summary>
		public static void Feed( ParticleEffect parent, ParticleEffect child, UnityParticles fed, UnityParticles.SubEmitter sub )
		{
			var emitter = parent.GameObject.AddComponent<UnityParticleSubEmitter>();
			emitter.Target = child;
			emitter.AtDeath = sub.Type == UnityParticles.SubEmitterTypes.Death;
			emitter.Chance = sub.Probability;
			emitter.Rate = fed.Emission.RateOverTime.Mid( 0 );
			if ( fed.Emission.Bursts.Length > 0 ) emitter.Burst = new RangedFloat( fed.Emission.Bursts[0].Count.Min( 0 ), fed.Emission.Bursts[0].Count.Max( 0 ) );
		}

		// A trail has no more points than this, none closer together than this in inches.
		const int MostPoints = 64;
		const float ClosestPoints = 0.5f;

		/// <summary>
		/// Leaves a trail behind each particle: as long in time as Unity's share of the particle's life, as wide
		/// and the colours it gives along the trail, drawn with the renderer's second material.
		/// </summary>
		void WriteTrails( GameObject host, UnityParticles particles, float length )
		{
			if ( !LeavesTrails( particles ) ) return;
			var trails = particles.Trails;
			var look = ReadLook( trails.Material );
			var renderer = host.AddComponent<ParticleTrailRenderer>();
			renderer.MaxPoints = MostPoints;
			renderer.PointDistance = MathF.Max( trails.MinVertexDistance * length, ClosestPoints );
			renderer.LifeTime = MathF.Max( trails.Lifetime.Mid( 0 ) * particles.StartLifetime.Highest, ShortestStretch );
#pragma warning disable CS0618 // The trail's own material takes the texture: a material made for it would have to come from the engine's line shader.
			renderer.Texturing = TrailTextureConfig.Default with { Texture = Host.LoadTexture( look.Texture ) ?? Texture.White, WorldSpace = false, Scale = 1 };
#pragma warning restore CS0618

			// The trail's colour is its material's tint, times the colour along it, times the colour over its
			// particle's life, which is one colour for the whole trail: its middle is kept.
			var over = trails.ColorOverLifetime;
			var tint = look.Tint * (over.Mode is UnityMinMaxGradient.Modes.Color or UnityMinMaxGradient.Modes.TwoColors ? over.MaxColor : over.MaxGradient.Evaluate( Middle ));
			var along = trails.ColorOverTrail;
			var gradient = new Gradient();
			if ( along.Mode is UnityMinMaxGradient.Modes.Color or UnityMinMaxGradient.Modes.TwoColors )
			{
				gradient.AddColor( 0, (along.MaxColor * tint).WithAlpha( 1 ) );
				gradient.AddAlpha( 0, along.MaxColor.a * tint.a );
			}
			else
			{
				foreach ( var (time, color) in along.MaxGradient.Colors ) gradient.AddColor( time, (color * tint).WithAlpha( 1 ) );
				foreach ( var (time, alpha) in along.MaxGradient.Alphas ) gradient.AddAlpha( time, alpha * tint.a );
			}
			renderer.Color = gradient;

			// Unity's width is a length, or a share of the particle's size when the size sets it.
			float scale = trails.SizeAffectsWidth ? 1 : length;
			renderer.Width = trails.Width.IsCurve ? ToCurve( trails.Width.MaxCurve, trails.Width.Scalar * scale, 0 ) : trails.Width.Mid( 0 ) * scale;
			renderer.ScaleFromParticle = trails.SizeAffectsWidth;
			renderer.TintFromParticle = trails.InheritParticleColor;
			renderer.Opaque = false;
			renderer.BlendMode = look.Additive ? BlendMode.Lighten : BlendMode.Normal;
		}

		public static bool LeavesTrail( UnityAsset trail )
		{
			var data = trail.Read();
			return data.Bool( "m_Enabled" ) && data.Array( "m_Materials" ) is { Length: > 0 } materials
				&& trail.Resolve( ((UnityStruct)materials[0]).AsPointer() ).ClassId == ClassId.Material;
		}

		/// <summary>
		/// Draws the trail one of the prefab's objects leaves as it moves, on an object of its own where that one is.
		/// Unity's trail is as wide as it says, whatever its object is scaled by, and fades along its length as its
		/// colours go: its material's tint, times them.
		/// </summary>
		public TrailRenderer WriteTrail( GameObject root, UnityHierarchy.Node node, UnityAsset trail, bool carried )
		{
			var data = trail.Read();
			var host = new GameObject( root, true, node.Name )
			{
				LocalPosition = carried ? Vector3.Zero : Host.ToEngine( node.World.Translation ),
				LocalRotation = carried ? Rotation.Identity : ToEngine( node.WorldRotation )
			};
			var look = ReadLook( trail.Resolve( ((UnityStruct)data.Array( "m_Materials" )[0]).AsPointer() ) );
			var parameters = data.Struct( "m_Parameters" );
			float length = Host.UnitsToInches;

			var renderer = host.AddComponent<TrailRenderer>();
			renderer.LifeTime = MathF.Max( data.Float( "m_Time" ), ShortestStretch );
			renderer.PointDistance = MathF.Max( data.Float( "m_MinVertexDistance" ) * length, ClosestPoints );
			renderer.MaxPoints = MostPoints;
			renderer.Emitting = data.Bool( "m_Emitting" );
#pragma warning disable CS0618 // The trail's own material takes the texture: a material made for it would have to come from the engine's line shader.
			renderer.Texturing = TrailTextureConfig.Default with { Texture = Host.LoadTexture( look.Texture ) ?? Texture.White, WorldSpace = false, Scale = 1 };
#pragma warning restore CS0618

			var along = UnityGradient.Read( parameters.Struct( "colorGradient" ) );
			var gradient = new Gradient();
			foreach ( var (time, color) in along.Colors ) gradient.AddColor( time, (color * look.Tint).WithAlpha( 1 ) );
			foreach ( var (time, alpha) in along.Alphas ) gradient.AddAlpha( time, alpha * look.Tint.a );
			renderer.Color = gradient;

			float wide = parameters.Float( "widthMultiplier" ) * length;
			var width = UnityCurve.Read( parameters.Struct( "widthCurve" ) );
			renderer.Width = width.Keys.Length > 0 ? ToCurve( width, wide, 0 ) : wide;
			renderer.Face = parameters.Int( "alignment" ) == 1 ? SceneLineObject.FaceMode.Normal : SceneLineObject.FaceMode.Camera;
			renderer.Opaque = false;
			renderer.CastShadows = false;
			renderer.BlendMode = look.Additive ? BlendMode.Lighten : BlendMode.Normal;
			return renderer;
		}

		// A noise this fine or finer, by how often it varies across one of Unity's units, is as fine as noise is taken to be.
		const float FinestNoise = 0.01f;

		/// <summary>
		/// Sends a system's particles round its middle and out from it, and sets them adrift on noise. Unity turns
		/// the other way round an axis, and its axes are the engine's in another order.
		/// </summary>
		void WriteDrift( GameObject host, UnityParticles particles, float length )
		{
			if ( particles.Orbit is null && particles.Noise is null ) return;
			var drift = host.AddComponent<UnityParticleDrift>();
			if ( particles.Orbit is { } orbit )
			{
				drift.OrbitLow = new Vector3( -orbit.Z.Min( HalfLife ), orbit.X.Min( HalfLife ), -orbit.Y.Min( HalfLife ) ) * Degrees;
				drift.OrbitHigh = new Vector3( -orbit.Z.Max( HalfLife ), orbit.X.Max( HalfLife ), -orbit.Y.Max( HalfLife ) ) * Degrees;
				drift.Centre = ToEngineDirection( orbit.Offset ) * length;
				drift.Radial = Float( orbit.Radial, length );
			}
			if ( particles.Noise is { } noise )
			{
				// Unity's noise, damped, is as much weaker as it is finer.
				float fine = MathF.Max( noise.Frequency, FinestNoise );
				float scale = length / (noise.Damping ? fine : 1);
				var strength = new System.Numerics.Vector3( noise.X.Mid( HalfLife ), (noise.SeparateAxes ? noise.Y : noise.X).Mid( HalfLife ), (noise.SeparateAxes ? noise.Z : noise.X).Mid( HalfLife ) );
				drift.Noise = new Vector3( MathF.Abs( strength.Z ), MathF.Abs( strength.X ), MathF.Abs( strength.Y ) ) * scale;
				drift.NoiseFrequency = fine / length;
				drift.NoiseScroll = noise.ScrollSpeed.Mid( 0 );
			}
		}

		static float Mean( Vector3 scale ) => (scale.x + scale.y + scale.z) / 3;

		/// <summary>
		/// Where along its duration a system makes its particles, if it makes them all in bursts at one time.
		/// </summary>
		static float? BornAt( UnityParticles particles )
		{
			var emission = particles.Emission;
			if ( !emission.RateOverTime.IsZero || !emission.RateOverDistance.IsZero || particles.Duration <= 0 ) return null;
			float time = emission.Bursts[0].Time;
			foreach ( var burst in emission.Bursts )
			{
				if ( burst.Time != time || burst.Cycles != 1 ) return null;
			}
			return Math.Clamp( time / particles.Duration, 0, 1 );
		}

		/// <summary>
		/// A setting Unity reads along a particle's life, or holds for all of it.
		/// </summary>
		static ParticleFloat Float( UnityMinMaxCurve value, float scale = 1, float offset = 0 ) => value.Mode switch
		{
			UnityMinMaxCurve.Modes.TwoConstants => new ParticleFloat( Finite( value.MinScalar * scale + offset ), Finite( value.Scalar * scale + offset ) ),
			UnityMinMaxCurve.Modes.Curve => new ParticleFloat
			{
				Type = ParticleFloat.ValueType.Curve,
				Evaluation = ParticleFloat.EvaluationType.Life,
				CurveA = ToCurve( value.MaxCurve, value.Scalar * scale, offset )
			},
			UnityMinMaxCurve.Modes.TwoCurves => new ParticleFloat
			{
				Type = ParticleFloat.ValueType.CurveRange,
				Evaluation = ParticleFloat.EvaluationType.Life,
				CurveA = ToCurve( value.MinCurve, value.Scalar * scale, offset ),
				CurveB = ToCurve( value.MaxCurve, value.Scalar * scale, offset )
			},
			_ => Finite( value.Scalar * scale + offset )
		};

		// Unity lets a setting be infinite, as a particle that lives until its system is gone; the engine keeps
		// its settings as numbers that must be finite, so that is as long as any game runs.
		const float Forever = 1_000_000;

		static float Finite( float value ) => float.IsNaN( value ) ? 0 : Math.Clamp( value, -Forever, Forever );

		/// <summary>
		/// A setting Unity reads along the system's duration as each particle is born. The engine reads these along
		/// an emitter's run, which a burst crosses in one go: when every particle is born at one moment, the
		/// setting is what it comes to at that moment.
		/// </summary>
		static ParticleFloat AtBirth( UnityMinMaxCurve value, float? born, float scale = 1 )
		{
			if ( !value.IsCurve || born is not { } time ) return Float( value, scale );
			return value.IsRandom ? new ParticleFloat( value.Min( time ) * scale, value.Max( time ) * scale ) : value.Max( time ) * scale;
		}

		static Curve ToCurve( UnityCurve source, float scale, float offset )
		{
			var keys = source.Keys;
			var frames = new Curve.Frame[keys.Length];
			for ( int i = 0; i < keys.Length; i++ )
			{
				// A key left at an endless slope, or followed by one entered at an endless slope, holds its value until the next.
				bool held = float.IsInfinity( keys[i].OutSlope ) || (i + 1 < keys.Length && float.IsInfinity( keys[i + 1].InSlope ));
				// The engine keeps the slope a key is entered at the other way up.
				float enter = float.IsInfinity( keys[i].InSlope ) ? 0 : -keys[i].InSlope * scale;
				frames[i] = new Curve.Frame( keys[i].Time, keys[i].Value * scale + offset, enter, held ? 0 : keys[i].OutSlope * scale )
				{
					Mode = held ? Curve.HandleMode.Stepped : Curve.HandleMode.Split
				};
			}
			return new Curve( frames );
		}

		/// <summary>
		/// Anything between two settings, for each particle.
		/// </summary>
		static ParticleFloat Between( ParticleFloat low, ParticleFloat high ) => low.Type switch
		{
			ParticleFloat.ValueType.Constant => new ParticleFloat( low.ConstantValue, high.ConstantValue ),
			ParticleFloat.ValueType.Curve => new ParticleFloat
			{
				Type = ParticleFloat.ValueType.CurveRange,
				Evaluation = ParticleFloat.EvaluationType.Life,
				CurveA = low.CurveA,
				CurveB = high.CurveA
			},
			_ => low
		};

		static Gradient ToGradient( UnityGradient source )
		{
			var gradient = new Gradient();
			foreach ( var (time, color) in source.Colors ) gradient.AddColor( time, color );
			foreach ( var (time, alpha) in source.Alphas ) gradient.AddAlpha( time, alpha );
			return gradient;
		}

		// Legacy particle shaders draw twice as bright as their tint.
		const float LegacyTintScale = 2;

		Look ReadLook( UnityAsset material )
		{
			var data = material.Read();
			var properties = data.Struct( "m_SavedProperties" );
			var floats = new Dictionary<string, float>();
			foreach ( UnityStruct entry in properties.Array( "m_Floats" ) ) floats[entry.String( "first" )] = entry.Float( "second" );
			var state = Host.ReadShaderState( material.Resolve( data.Pointer( "m_Shader" ) ) );

			// A particle is its picture: when no texture is named for colour, the first the material has stands in.
			var slot = FindColorTexture( properties );
			foreach ( UnityStruct entry in properties.Array( "m_TexEnvs" ) )
			{
				if ( slot is null && !entry.Struct( "second" ).Pointer( "m_Texture" ).IsNull ) slot = entry.Struct( "second" );
			}

			// Materials keep the settings of shaders they once had. The legacy particle shaders are tinted by one
			// colour, the rest by another.
			bool legacy = state.Name.Contains( "Legacy", StringComparison.OrdinalIgnoreCase );
			Color? tint = null;
			foreach ( UnityStruct entry in properties.Array( "m_Colors" ) )
			{
				var name = entry.String( "first" );
				if ( legacy && name == "_TintColor" ) tint = entry.Rgba( "second" ) * LegacyTintScale;
				if ( !legacy && (name == "_BaseColor" || (name == "_Color" && tint is null)) ) tint = entry.Rgba( "second" );
			}

			var texture = slot is null ? default : material.Resolve( slot.Pointer( "m_Texture" ) );
			bool additive = IsAdditive( state, floats );

			// A picture with no alpha, drawn by a shader that blends, is a mask the shader makes a shape and its
			// colours from. Added to what is behind it, the mask's black is clear, in the colours the material has.
			if ( !additive && texture.ClassId == ClassId.Texture2D && Array.IndexOf( OpaqueFormats, texture.Read().Int( "m_TextureFormat" ) ) >= 0 )
			{
				additive = true;
				if ( !legacy && !state.Name.StartsWith( "Universal Render Pipeline/" ) ) tint = Painted( properties ) ?? tint;
			}
			return new( texture, tint ?? Color.White, additive );
		}


		// A colour less vivid than this is a grey: one of a shader's settings that isn't a colour to draw in.
		const float Vivid = 0.25f;

		/// <summary>
		/// The colour a shader of the game's own paints in, as near as its material says: its vivid colours, mixed
		/// and made as bright as a colour gets.
		/// </summary>
		static Color? Painted( UnityStruct properties )
		{
			var sum = Vector3.Zero;
			int count = 0;
			foreach ( UnityStruct entry in properties.Array( "m_Colors" ) )
			{
				var color = entry.Rgba( "second" );
				float most = MathF.Max( color.r, MathF.Max( color.g, color.b ) ), least = MathF.Min( color.r, MathF.Min( color.g, color.b ) );
				if ( most - least < Vivid || most <= 0 ) continue;
				// The more vivid a colour, the more of the mix it is.
				sum += new Vector3( color.r, color.g, color.b ) / most * (most - least);
				count++;
			}
			if ( count == 0 ) return null;
			sum /= MathF.Max( sum.x, MathF.Max( sum.y, sum.z ) );
			return new Color( sum.x, sum.y, sum.z, 1 );
		}

		// The engine shows whichever frame of a sheet is nearest in time, where Unity shows a frame from its start
		// to the next: times are moved back by half a frame.
		const float HalfFrame = 0.5f;

		// A row picked at random is picked from just short of the number of rows, so the last isn't overshot.
		const float RowBias = 0.001f;

		/// <summary>
		/// Sets where each particle is in its texture's sequence: the frame Unity gives it along its life, every
		/// cycle a pass through the sequence, counted from the frame it starts on.
		/// </summary>
		static void WriteSheet( ParticleEffect effect, UnityParticles.SheetModule sheet )
		{
			int frames = sheet.SingleRow ? sheet.TilesX : sheet.TilesX * sheet.TilesY;
			effect.SheetSequence = true;
			effect.SnapToFrame = true;
			effect.SequenceSpeed = 0;
			if ( sheet.SingleRow ) effect.SequenceId = sheet.RandomRow ? new ParticleFloat( 0, sheet.TilesY - RowBias ) : sheet.Row;

			// A frame held for a particle's whole life is the time that frame is nearest.
			if ( !sheet.Frame.IsCurve )
			{
				float low = Held( sheet.Frame.Min( 0 ) * sheet.Cycles + sheet.StartFrame.Min( 0 ), frames );
				float high = Held( sheet.Frame.Max( 0 ) * sheet.Cycles + sheet.StartFrame.Max( 0 ), frames );
				effect.SequenceTime = low == high ? low : new ParticleFloat( low, high );
				return;
			}

			float back = -HalfFrame / frames;
			var first = Float( sheet.Frame, sheet.Cycles, sheet.StartFrame.Min( 0 ) + back );
			effect.SequenceTime = sheet.StartFrame.IsRandom ? Between( first, Float( sheet.Frame, sheet.Cycles, sheet.StartFrame.Max( 0 ) + back ) ) : first;
		}

		/// <summary>
		/// The time in a sequence at which the engine shows the frame Unity shows at a time.
		/// </summary>
		static float Held( float time, int frames ) => MathF.Floor( (time - MathF.Floor( time )) * frames ) / frames;

		/// <summary>
		/// Sizes a system's particles. Unity draws a particle square, or as wide and as tall as its sizes along two
		/// axes say. The engine draws it the shape of its texture, stretched one way or the other.
		/// </summary>
		static void WriteSize( ParticleEffect effect, UnityParticles particles, float? born, float length, float aspect )
		{
			float time = born ?? 0;
			float wide = particles.StartSize.Mid( time ), tall = particles.Size3D ? particles.StartSizeY.Mid( time ) : wide;
			float shape = MathF.Max( (wide == 0 ? 1 : tall / wide) * aspect, Smallest );

			effect.ApplyShape = true;
			effect.InitialScale = AtBirth( particles.StartSize, born, length * (shape >= 1 ? 1 / aspect : shape / aspect) );
			effect.Stretch = shape >= 1 ? shape - 1 : 1 - 1 / shape;
			if ( particles.Size is { } size ) effect.Scale = Float( size.X );
		}

		// A particle Unity lays flat on the ground faces up.
		const float FlatPitch = -90;

		/// <summary>
		/// Turns a system's particles. Unity turns a particle about the line it is seen along, or about each
		/// of its system's axes. Its X, Y and Z are the engine's pitch, yaw the other way, and roll.
		/// </summary>
		static void WriteRotation( ParticleEffect effect, UnityParticles particles, float? born )
		{
			bool flat = particles.Drawn.Mode == UnityParticles.RenderModes.HorizontalBillboard;
			bool tilted = particles.Rotation3D && !flat;
			var spin = particles.Rotation;
			if ( !flat && spin is null && particles.StartRotation.IsZero && (!tilted || (particles.StartRotationX.IsZero && particles.StartRotationY.IsZero)) ) return;

			effect.ApplyRotation = true;
			effect.InitialRoll = AtBirth( particles.StartRotation, born, Degrees );
			if ( flat ) effect.InitialPitch = FlatPitch;
			if ( tilted )
			{
				effect.InitialPitch = AtBirth( particles.StartRotationX, born, Degrees );
				effect.InitialYaw = AtBirth( particles.StartRotationY, born, -Degrees );
			}
			if ( spin is null ) return;

			// Some of a system's particles can spin the other way: they are spread between spinning either way.
			var roll = Float( spin.Z, Degrees );
			if ( particles.FlipRotation > 0 && !spin.Z.IsCurve )
			{
				float fastest = MathF.Max( MathF.Abs( spin.Z.Min( 0 ) ), MathF.Abs( spin.Z.Max( 0 ) ) ) * Degrees;
				roll = new ParticleFloat( -fastest, fastest );
			}
			bool separate = spin.SeparateAxes && !flat;
			effect.AngularVelocity = new ParticleVector3 { X = separate ? Float( spin.X, Degrees ) : 0, Y = separate ? Float( spin.Y, -Degrees ) : 0, Z = roll };
		}

		/// <summary>
		/// Colours a system's particles. A particle is its material's tint, times the colour it starts with,
		/// times the colour over its life. The engine has one tint and one gradient: a colour that varies from
		/// particle to particle is kept only when there is none over life, and is otherwise its middle.
		/// </summary>
		static void WriteColor( ParticleEffect effect, UnityParticles particles, Color tint )
		{
			var start = particles.StartColor;
			effect.ApplyColor = true;
			if ( particles.ColorOverLife is { } life )
			{
				bool constant = life.Mode is UnityMinMaxGradient.Modes.Color or UnityMinMaxGradient.Modes.TwoColors;
				effect.Gradient = constant ? life.MaxColor : new ParticleGradient { Type = ParticleGradient.ValueType.Gradient, GradientA = ToGradient( life.MaxGradient ) };
				effect.Tint = tint * (start.Mode switch
				{
					UnityMinMaxGradient.Modes.Color => start.MaxColor,
					UnityMinMaxGradient.Modes.TwoColors => Color.Lerp( start.MinColor, start.MaxColor, Middle ),
					_ => start.MaxGradient.Evaluate( Middle )
				});
				return;
			}

			effect.Tint = start.Mode == UnityMinMaxGradient.Modes.Color ? tint * start.MaxColor : tint;
			if ( start.Mode == UnityMinMaxGradient.Modes.TwoColors )
			{
				effect.Gradient = new ParticleGradient
				{
					Type = ParticleGradient.ValueType.Range,
					Evaluation = ParticleGradient.EvaluationType.Particle,
					ConstantA = start.MinColor,
					ConstantB = start.MaxColor
				};
			}
			else if ( start.Mode != UnityMinMaxGradient.Modes.Color )
			{
				effect.Gradient = new ParticleGradient
				{
					Type = ParticleGradient.ValueType.Gradient,
					Evaluation = ParticleGradient.EvaluationType.Particle,
					GradientA = ToGradient( start.MaxGradient )
				};
			}
		}

		/// <summary>
		/// Puts a system's colours in linear light for the engine's sprites, which draw a particle's colour as it is:
		/// the game's are the sRGB colours Unity makes linear before it draws them.
		/// </summary>
		static void Linearise( ParticleEffect effect )
		{
			effect.Tint = Linear( effect.Tint );
			var gradient = effect.Gradient;
			gradient.ConstantA = Linear( gradient.ConstantA );
			gradient.ConstantB = Linear( gradient.ConstantB );
			gradient.GradientA = Linear( gradient.GradientA );
			gradient.GradientB = Linear( gradient.GradientB );
			effect.Gradient = gradient;
		}

		static Color Linear( Color c ) => new( LinearOf( c.r ), LinearOf( c.g ), LinearOf( c.b ), c.a );

		static Gradient Linear( Gradient source )
		{
			var gradient = source;
			gradient.Colors = [.. source.Colors.Select( f => new Gradient.ColorFrame( f.Time, Linear( f.Value ) ) )];
			return gradient;
		}

		// Unity takes a share of a particle's speed over its limit off thirty times a second.
		const float DampenRate = 30;

		// The most of its speed a particle is taken to lose at a time, for a share of all of it would stop it at once.
		const float MostDampen = 0.99f;

		/// <summary>
		/// Moves a system's particles: the velocity over their lives, the force and gravity on them, and how they slow.
		/// </summary>
		void WriteMotion( ParticleEffect effect, UnityParticles particles, Rotation rotation, float length )
		{
			// The engine reads a constant movement in the effect's space when its particles are in that space, and
			// in the world's otherwise. Unity's is in whichever it says: one read in the other space is turned to match.
			bool local = particles.Space == UnityParticles.Spaces.Local;
			if ( particles.Velocity is { } velocity )
			{
				var turn = velocity.InWorldSpace == !local ? Rotation.Identity : local ? rotation.Inverse : rotation;
				effect.ConstantMovement = Turned( velocity, turn, length );
			}

			// One force is made of the force over a particle's life and gravity, which pulls down whichever way the effect is turned.
			var push = Vector3.Zero;
			var space = ParticleEffect.SimulationSpace.World;
			if ( particles.Force is { } force )
			{
				push = ToEngineDirection( new( force.X.Mid( HalfLife ), force.Y.Mid( HalfLife ), force.Z.Mid( HalfLife ) ) ) * length;
				if ( !force.InWorldSpace ) space = ParticleEffect.SimulationSpace.Local;
			}
			float gravity = particles.GravityModifier.Mid( 0 ) * Gravity * Host.UnitsToInches;
			if ( gravity != 0 )
			{
				if ( space == ParticleEffect.SimulationSpace.Local ) push = rotation * push;
				space = ParticleEffect.SimulationSpace.World;
				push += Vector3.Down * gravity;
			}
			if ( !push.IsNearlyZero() )
			{
				effect.Force = true;
				effect.ForceDirection = push;
				effect.ForceSpace = space;
			}

			// Unity slows particles that are over a speed. The engine slows them all: it stands in where they start over it.
			if ( particles.Drag is { Dampen: > 0 } drag && drag.Limit.Highest < particles.StartSpeed.Highest )
				effect.Damping = -DampenRate * MathF.Log( 1 - MathF.Min( drag.Dampen, MostDampen ) );
		}

		/// <summary>
		/// A velocity along each of Unity's axes, as one along the engine's, turned. Settings that vary can only
		/// be handed from one axis to another: for a turn that isn't square to the axes, each is given its middle.
		/// </summary>
		static ParticleVector3 Turned( UnityParticles.VectorModule module, Rotation turn, float scale )
		{
			UnityMinMaxCurve[] axes = [module.X, module.Y, module.Z];
			var turned = new ParticleFloat[axes.Length];
			for ( int i = 0; i < axes.Length; i++ )
			{
				var along = turn * ToEngineDirection( new( i == 0 ? 1 : 0, i == 1 ? 1 : 0, i == 2 ? 1 : 0 ) );
				int axis = MathF.Abs( along.x ) > Square ? 0 : MathF.Abs( along.y ) > Square ? 1 : MathF.Abs( along.z ) > Square ? 2 : -1;
				if ( axis < 0 ) return turn * ToEngineDirection( new( module.X.Mid( HalfLife ), module.Y.Mid( HalfLife ), module.Z.Mid( HalfLife ) ) ) * scale;
				turned[axis] = Float( axes[i], scale * MathF.Sign( along[axis] ) );
			}
			return new ParticleVector3 { X = turned[0], Y = turned[1], Z = turned[2] };
		}

		// A stretched particle is drawn only while it has some length in time, and no longer than this in inches.
		const float ShortestStretch = 0.001f, LongestStretch = 2000;

		void WriteRenderer( GameObject host, UnityParticles particles, Look look, Texture picture, float length )
		{
			// Unity's pivot moves a particle right and up by a share of its size. The engine holds a sprite by a
			// point across and down it.
			var drawn = particles.Drawn;
			var renderer = host.AddComponent<ParticleSpriteRenderer>();
			renderer.Sprite = Host.LoadSprite( picture, new Vector2( Middle - drawn.Pivot.x, Middle + drawn.Pivot.y ) );
			renderer.Additive = look.Additive;

			// A flat particle faces up, one aligned to the world faces along Unity's Z, and one aligned to its
			// system faces along the system's Z: both are the engine's forward.
			renderer.Alignment = drawn.Mode == UnityParticles.RenderModes.HorizontalBillboard ? ParticleSpriteRenderer.BillboardAlignment.Particle : drawn.Alignment switch
			{
				UnityParticles.Alignments.Local => ParticleSpriteRenderer.BillboardAlignment.Object,
				UnityParticles.Alignments.World => ParticleSpriteRenderer.BillboardAlignment.Particle,
				_ => ParticleSpriteRenderer.BillboardAlignment.LookAtCamera
			};

			// Unity makes a stretched particle as long as its size and its speed each say, added up. The engine
			// makes it as long as its speed says, and no shorter than its size says.
			if ( drawn.Mode != UnityParticles.RenderModes.Stretched ) return;
			renderer.VelocityStretch = true;
			renderer.StretchTime = MathF.Max( drawn.VelocityScale, ShortestStretch );
			renderer.StretchLengthLimits = new Vector2( particles.StartSize.Mid( 0 ) * length * MathF.Abs( drawn.LengthScale ), LongestStretch );
		}

		// A shape's size along an axis, and a ring's radius, are never taken as nothing: nothing has no direction to move off in.
		const float Smallest = 0.01f;

		// The narrowest and widest a cone can be, in degrees: its sides neither run side by side nor lie flat.
		const float NarrowestCone = 0.5f, WidestCone = 89;

		// How far a shape's directions are turned towards random ones before they are taken to be random.
		const float Scattered = 0.5f;

		// The engine counts a rate over distance for every hundred inches.
		const float RateDistance = 100;

		// The engine cuts a rate down to a whole number of particles a second: half is added so that it rounds.
		const float RateRounding = 0.5f;

		// An emitter runs for at least this long, in seconds, and a system has no more than so many emitters for one of its bursts.
		const float ShortestRun = 0.01f;
		const int MostBursts = 32;

		/// <summary>
		/// Makes a system's emitters: one for its steady rate, and one for each burst, since an emitter bursts
		/// once each time it runs. Each waits for its moment, then runs out the rest of the system's duration,
		/// so that those of a looping system all come round together.
		/// </summary>
		void WriteEmitters( GameObject host, ParticleEffect effect, UnityParticles particles, Rotation rotation, Vector3 shapeScale, float? born, float length )
		{
			var shape = particles.Shape;
			var holder = new GameObject( host, true, "Emitter" );
			if ( shape is not null )
			{
				holder.LocalPosition = Host.ToEngine( shape.Position * shapeScale );
				holder.LocalRotation = ToEngine( Quaternion.CreateFromYawPitchRoll( shape.Rotation.y / Degrees, shape.Rotation.x / Degrees, shape.Rotation.z / Degrees ) );
			}

			var kind = shape?.Type;
			bool round = kind is UnityParticles.Shapes.Circle or UnityParticles.Shapes.CircleEdge or UnityParticles.Shapes.Donut;
			bool ball = kind is UnityParticles.Shapes.Sphere or UnityParticles.Shapes.SphereShell or UnityParticles.Shapes.Hemisphere or UnityParticles.Shapes.HemisphereShell;
			bool box = kind is UnityParticles.Shapes.Box or UnityParticles.Shapes.BoxShell or UnityParticles.Shapes.BoxEdge or UnityParticles.Shapes.Rectangle;
			bool edge = kind == UnityParticles.Shapes.SingleSidedEdge;
			var scale = shape is null ? Vector3.One : new Vector3( MathF.Abs( shape.Scale.x * shapeScale.x ), MathF.Abs( shape.Scale.y * shapeScale.y ), MathF.Abs( shape.Scale.z * shapeScale.z ) );

			// A ring lies across the engine's up, a circle across Unity's Z: the emitter is turned so the ring's
			// angles run the way the circle's do, and scaled as the shape is along the axes that leaves it.
			if ( round )
			{
				holder.LocalRotation *= Rotation.LookAt( Vector3.Up, Vector3.Forward );
				holder.LocalScale = new Vector3( MathF.Max( scale.y, Smallest ), MathF.Max( scale.x, Smallest ), MathF.Max( scale.z, Smallest ) );
			}

			// A cone, and a system with no shape, send particles off along the emitter's forward, a ball and a ring
			// outwards. The emitters of a box and a line leave them where they are: the effect sends them off.
			bool scattered = shape is { RandomDirection: >= Scattered } && (round || ball || box || edge);
			var speed = AtBirth( particles.StartSpeed, born, length );
			if ( scattered || !(round || ball || box || edge) ) effect.StartVelocity = speed;
			else if ( box || edge )
			{
				var along = holder.LocalRotation * (edge ? Vector3.Up : Vector3.Forward);
				if ( particles.Space != UnityParticles.Spaces.Local ) along = rotation * along;
				effect.InitialVelocity = Along( along, particles.StartSpeed, born, length );
			}

			ParticleEmitter Add( float delay, float duration, bool loop )
			{
				ParticleEmitter emitter;
				if ( round ) emitter = AddRing( holder, shape, scattered ? 0 : speed );
				else if ( ball ) emitter = AddBall( holder, shape, scale, scattered ? 0 : speed );
				else if ( box || edge ) emitter = AddBox( holder, shape, scale );
				else emitter = AddCone( holder, shape, scale );
				emitter.Loop = loop;
				emitter.Delay = delay;
				emitter.Duration = MathF.Max( duration, ShortestRun );
				emitter.Burst = 0;
				return emitter;
			}

			var emission = particles.Emission;
			float wait = particles.StartDelay.Mid( 0 ), run = particles.Duration;
			float rate = emission.RateOverTime.Highest;
			if ( rate >= 1 || !emission.RateOverDistance.IsZero )
			{
				var steady = Add( wait, run, particles.Looping );
				if ( rate >= 1 ) steady.Rate = Float( emission.RateOverTime, 1, RateRounding );
				steady.RateOverDistance = Float( emission.RateOverDistance, RateDistance / Host.UnitsToInches );
			}
			else if ( rate > 0 )
			{
				// The engine makes whole particles a second: a slower trickle is made one particle at a time.
				for ( int i = 1; i <= MostBursts && i / rate <= run; i++ ) Add( wait + i / rate, run - i / rate, particles.Looping ).Burst = 1;
			}

			foreach ( var burst in emission.Bursts )
			{
				// A burst a looping system repeats for ever is an emitter that loops as often.
				var count = Float( burst.Count );
				if ( particles.Looping && burst.Cycles == 0 && burst.Interval > 0 )
				{
					Add( 0, burst.Interval, true ).Burst = count;
					continue;
				}

				int times = burst.Cycles > 0 ? burst.Cycles : burst.Interval > 0 ? (int)((run - burst.Time) / burst.Interval) + 1 : 1;
				for ( int i = 0; i < Math.Min( times, MostBursts ); i++ )
				{
					float at = burst.Time + i * burst.Interval;
					if ( at > run ) break;
					Add( wait + at, run - at, particles.Looping ).Burst = count;
				}
			}
		}

		/// <summary>
		/// A speed along a direction. A speed that varies can only be given to one axis: along a direction
		/// that isn't an axis's, it is its middle.
		/// </summary>
		static ParticleVector3 Along( Vector3 direction, UnityMinMaxCurve speed, float? born, float scale )
		{
			for ( int axis = 0; axis < 3; axis++ )
			{
				if ( MathF.Abs( direction[axis] ) <= Square ) continue;
				var along = AtBirth( speed, born, scale * MathF.Sign( direction[axis] ) );
				return new ParticleVector3 { X = axis == 0 ? along : 0, Y = axis == 1 ? along : 0, Z = axis == 2 ? along : 0 };
			}
			return direction * (speed.Mid( born ?? 0 ) * scale);
		}

		/// <summary>
		/// A setting an emitter reads afresh for every particle it makes, where it would otherwise read it once a run.
		/// </summary>
		static ParticleFloat Each( ParticleFloat value )
		{
			if ( value.Type == ParticleFloat.ValueType.Range ) value.Evaluation = ParticleFloat.EvaluationType.Frame;
			return value;
		}

		/// <summary>
		/// A circle, or a ring with some thickness to it. Particles leave a circle from its middle, and a ring
		/// from the line round it unless they are to leave from the middle.
		/// </summary>
		ParticleRingEmitter AddRing( GameObject holder, UnityParticles.ShapeModule shape, ParticleFloat speed )
		{
			bool donut = shape.Type == UnityParticles.Shapes.Donut;
			float radius = MathF.Max( shape.Radius * Host.UnitsToInches, Smallest );
			float filled = donut || shape.Type == UnityParticles.Shapes.CircleEdge ? 0 : Math.Clamp( shape.RadiusThickness, 0, 1 );

			var ring = holder.AddComponent<ParticleRingEmitter>();
			ring.Radius = filled == 0 ? radius : Each( new ParticleFloat( radius * (1 - filled), radius ) );
			ring.Thickness = donut ? shape.DonutRadius * Host.UnitsToInches : 0;
			ring.AngleStart = 0;
			ring.Angle = Math.Clamp( shape.Arc, 0, 360 );
			if ( donut && shape.SphericalDirection < Scattered ) ring.VelocityFromRing = Each( speed );
			else ring.VelocityFromCenter = Each( speed );
			return ring;
		}

		/// <summary>
		/// A ball, or the half of one on the side of Unity's Z, squashed as the shape is scaled.
		/// </summary>
		ParticleSphereEmitter AddBall( GameObject holder, UnityParticles.ShapeModule shape, Vector3 scale, ParticleFloat speed )
		{
			bool shell = shape.Type is UnityParticles.Shapes.SphereShell or UnityParticles.Shapes.HemisphereShell || shape.RadiusThickness <= 0;
			float widest = MathF.Max( MathF.Max( scale.x, scale.y ), MathF.Max( scale.z, Smallest ) );

			var ball = holder.AddComponent<ParticleSphereEmitter>();
			ball.Radius = shape.Radius * Host.UnitsToInches * widest;
			ball.MinimumRadius = ball.Radius * (1 - Math.Clamp( shape.RadiusThickness, 0, 1 ));
			ball.OnEdge = shell;
			ball.Velocity = 0;
			ball.RadialVelocity = speed;
			ball.LocalDirection = true;
			ball.DistanceBias = new Vector3( scale.z, scale.x, scale.y ) / widest;
			if ( shape.Type is UnityParticles.Shapes.Hemisphere or UnityParticles.Shapes.HemisphereShell ) ball.OneSidedAxes = ParticleSphereEmitter.EmitAxes.X;
			return ball;
		}

		/// <summary>
		/// A box as big as the shape is scaled, or a line along Unity's X, as long as twice the shape's radius.
		/// </summary>
		ParticleBoxEmitter AddBox( GameObject holder, UnityParticles.ShapeModule shape, Vector3 scale )
		{
			var box = holder.AddComponent<ParticleBoxEmitter>();
			box.Size = shape.Type == UnityParticles.Shapes.SingleSidedEdge
				? new Vector3( 0, 2 * shape.Radius * scale.x, 0 ) * Host.UnitsToInches
				: new Vector3( shape.Type == UnityParticles.Shapes.Rectangle ? 0 : scale.z, scale.x, scale.y ) * Host.UnitsToInches;
			box.OnEdge = shape.Type is UnityParticles.Shapes.BoxShell or UnityParticles.Shapes.BoxEdge;
			return box;
		}

		/// <summary>
		/// A cone opening along Unity's Z from a disc of the shape's radius, or for a system with no shape, a point.
		/// The engine's cone is measured from its tip: the disc is as far from it as makes it the right size.
		/// </summary>
		ParticleConeEmitter AddCone( GameObject holder, UnityParticles.ShapeModule shape, Vector3 scale )
		{
			var cone = holder.AddComponent<ParticleConeEmitter>();
			bool conical = shape?.Type is UnityParticles.Shapes.Cone or UnityParticles.Shapes.ConeShell or UnityParticles.Shapes.ConeVolume or UnityParticles.Shapes.ConeVolumeShell;
			if ( !conical )
			{
				cone.ConeAngle = 0;
				cone.ConeNear = cone.ConeFar = Smallest;
				return cone;
			}

			bool volume = shape.Type is UnityParticles.Shapes.ConeVolume or UnityParticles.Shapes.ConeVolumeShell;
			float angle = Math.Clamp( shape.Angle, NarrowestCone, WidestCone );
			float near = MathF.Max( shape.Radius * Host.UnitsToInches * (scale.x + scale.y) / 2 / MathF.Tan( angle / Degrees ), Smallest );
			cone.ConeAngle = angle;
			cone.ConeNear = near;
			cone.ConeFar = volume ? near + shape.Length * Host.UnitsToInches * scale.z : near;
			cone.InVolume = volume;
			cone.OnEdge = shape.Type is UnityParticles.Shapes.ConeShell or UnityParticles.Shapes.ConeVolumeShell || shape.RadiusThickness <= 0;
			cone.VelocityRandom = Math.Clamp( shape.RandomDirection, 0, 1 );
			return cone;
		}
	}
}
