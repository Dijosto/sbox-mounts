using Vec2 = System.Numerics.Vector2;
using Vec3 = System.Numerics.Vector3;

namespace RealVirtuality;

/// <summary>
/// Visual, collision and animation data from mounted Arma models.
/// </summary>
internal sealed class OdolModel
{
	/// <summary>
	/// The UV source index of the second texture coordinate set.
	/// </summary>
	internal const uint SecondUV = 5;

	/// <summary>
	/// The special flag of the section that holds the proxy-marker triangles.
	/// </summary>
	const int HiddenProxyFaces = 0x10000000;

	/// <summary>
	/// One texture stage of an RVMAT: its texture and the transform applied to the UV set it samples.
	/// </summary>
	internal sealed record Layer( string Path, uint UV, Vec3 U, Vec3 V, Vec3 Offset )
	{
		public static readonly Layer Empty = new( "", 0, Vec3.UnitX, Vec3.UnitY, Vec3.Zero );

		public bool UsesSecondUV => UV == SecondUV;
	}

	static readonly Layer EmptyLayer = Layer.Empty;
	static readonly Layer UniformSpecular = EmptyLayer with { Path = "#(argb,8,8,3)color(1,1,1,1)" };
	internal enum MaterialKind { Layered, Tree, Grass, Super, Skin, AdvancedTree, SpecularMap, Basic, Glass, AdvancedTreeTrunk, ThroughTree, Water }
	/// <summary>
	/// An RVMAT as embedded in a model: its texture stages and lighting coefficients.
	/// </summary>
	internal sealed record ModelMaterial( string Name, Layer[] Layers, MaterialKind Kind, Vec3 Diffuse, float Roughness,
		Vec3 Ambient, Vec3 ForcedDiffuse, Vec3 Emissive, float DiffuseAlpha = 1, float EmissiveAlpha = 0, Vec3? SpecularTint = null, float SpecularPower = 0,
		int RenderFlags = 0 )
	{
		/// <summary>
		/// The RVMAT's renderFlags ask for additive blending.
		/// </summary>
		public bool AddBlend => (RenderFlags & 0x40) != 0;
	}
	/// <summary>
	/// A run of triangle indices that share a texture and material.
	/// </summary>
	internal readonly record struct Section( int First, int End, string Texture, ModelMaterial Multi, string PhysicalSurface = null, int RotorChoice = -1 )
	{
		public bool IsEmpty => End <= First;

		/// <summary>
		/// Has triangles and something to draw them with.
		/// </summary>
		public bool IsDrawable => !IsEmpty && (Multi is not null || Texture.Length > 0);
	}
	internal readonly record struct Proxy( string Path, Vec3 Right, Vec3 Up, Vec3 Forward, Vec3 Origin, int Bone )
	{
		public Vec3 Direction( Vec3 v ) => Right * v.X + Up * v.Y + Forward * v.Z;
	}
	internal sealed record MeshData( Vec3[] Positions, Vec3[] Normals, Vec2[] UV, Vec2[] UV1, int[] Indices, Section[] Sections, bool SlopeLandContact, int[] VertexDoors )
	{
		public (uint Bones, uint Weights)[] Skin { get; init; }
		/// <summary>
		/// Per vertex, whether the file weights it to a bone. <see cref="Skin"/> gives the others bone 0, which is a real bone too.
		/// </summary>
		public bool[] Weighted { get; init; }
		public Proxy[] Proxies { get; init; }
		public bool MissingVisualMaterial { get; init; }
		public bool ExplicitShadowBuffer { get; init; }
		public bool TreeDamage { get; init; }
		/// <summary>
		/// The drawable sections, grouped into one mesh per texture and material.
		/// </summary>
		public IEnumerable<IGrouping<(string Texture, ModelMaterial Multi), Section>> DrawGroups() =>
			Sections.Where( section => section.IsDrawable ).GroupBy( section => (section.Texture, section.Multi) );

		/// <summary>
		/// The mesh with its door leaves taken out, which leaves a placed building's doorways open.
		/// </summary>
		public MeshData WithoutDoors() => VertexDoors is null ? this : SelectTriangles( vertex => VertexDoors[vertex] < 0 );

		/// <summary>
		/// The mesh with its doors baked into their opened pose (rotated or slid to <see cref="Door.End"/>).
		/// </summary>
		public MeshData WithOpenedDoors( IReadOnlyList<Door> doors )
		{
			if ( VertexDoors is null || doors is null || doors.Count == 0 )
				return this;

			bool anyDoor = false;
			for ( int i = 0; i < VertexDoors.Length; i++ )
			{
				if ( (uint)VertexDoors[i] < (uint)doors.Count )
				{
					anyDoor = true;
					break;
				}
			}

			if ( !anyDoor )
				return this;

			var positions = Positions.ToArray();
			var normals = Normals?.ToArray();

			static Vec3 RotateAroundAxis( Vec3 v, Vec3 axis, float cos, float sin ) =>
				v * cos + Vec3.Cross( axis, v ) * sin + axis * (Vec3.Dot( axis, v ) * (1f - cos));

			for ( int i = 0; i < positions.Length; i++ )
			{
				int doorIndex = VertexDoors[i];
				if ( (uint)doorIndex >= (uint)doors.Count )
					continue;

				var door = doors[doorIndex];
				float axisLen = door.Axis.Length();
				if ( axisLen < 1e-5f )
					continue;

				Vec3 axis = door.Axis / axisLen;
				if ( door.Sliding )
				{
					float dist = MathF.Abs( door.End ) > 1e-3f ? door.End : 0.9f;
					positions[i] += axis * dist;
				}
				else
				{
					float angle = MathF.Abs( door.End ) > 0.05f ? door.End : MathF.PI * 0.5f;
					float cos = MathF.Cos( angle );
					float sin = MathF.Sin( angle );
					positions[i] = door.Pivot + RotateAroundAxis( positions[i] - door.Pivot, axis, cos, sin );
					if ( normals is not null && i < normals.Length )
						normals[i] = Vec3.Normalize( RotateAroundAxis( normals[i], axis, cos, sin ) );
				}
			}

			return this with { Positions = positions, Normals = normals };
		}
		public MeshData SelectTriangles( Func<int, bool> visible )
		{
			var indices = new List<int>();
			var sections = new Section[Sections.Length];
			for ( int j = 0; j < Sections.Length; j++ )
			{
				var section = Sections[j];
				int first = indices.Count;
				for ( int i = section.First; i < section.End; i += 3 )
				{
					if ( !visible( Indices[i] ) )
						continue;
					indices.Add( Indices[i] );
					indices.Add( Indices[i + 1] );
					indices.Add( Indices[i + 2] );
				}
				sections[j] = section with { First = first, End = indices.Count };
			}
			return this with { Indices = indices.ToArray(), Sections = sections };
		}
	}
	internal sealed record Door( int Bone, string Name, string Source, Vec3 Pivot, Vec3 Axis, float Start, float End, bool Sliding );
	public List<Door> Doors { get; } = [];

	/// <summary>
	/// The rotation that turns a vehicle's steering wheel, driven by the steering, or null.
	/// </summary>
	public List<Door> GearSliders { get; } = [];
	public HashSet<int> WheelSpinBones { get; } = [];
	public Dictionary<string, int> RotorSelections { get; } = new( StringComparer.OrdinalIgnoreCase );
	public List<Door> Rotors { get; } = [];
	public Door SteeringWheel { get; private set; }
	int[] boneDoors = [];
	readonly Dictionary<int, HashSet<int>> hiddenDamageBones = [];
	readonly Func<Stream> open;
	readonly MlodModel mlod;
	// Arma fills these selections when a squad member boards the vehicle.
	static readonly Dictionary<string, string> UnoccupiedMarkings = new( StringComparer.OrdinalIgnoreCase )
	{
		["clan"] = "",
		["clan_sign"] = ""
	};
	readonly IReadOnlyDictionary<string, string> textureOverrides;
	readonly int[] offsets;
	readonly int version;
	public byte MapType { get; }

	/// <summary>
	/// Trees and bushes: drawn as cards at a distance, never solid.
	/// </summary>
	public bool IsVegetation => MapType is 0 or 1 or 2;

	/// <summary>
	/// A bush is walked through, whatever its collision level holds.
	/// </summary>
	public bool IsBush => MapType == 2;

	/// <summary>
	/// Road and runway pieces, which are projected onto the terrain rather than drawn as models.
	/// </summary>
	public bool IsRoad => MapType is 22 or 24 or 31 or 32;
	public float Mass { get; }
	public float[] Resolutions { get; }
	public string[] BoneNames { get; private set; }
	public string[] BoneParents { get; private set; }
	int[] skinBoneOrder;

	// Building RTMs animate separate fragments. Unweighted masonry stays on the fixed root.
	public void AddStructureRoot( string root )
	{
		skinBoneOrder = Enumerable.Range( 1, BoneNames.Length ).ToArray();
		BoneNames = BoneNames.Prepend( root ).ToArray();
		BoneParents = BoneParents.Select( p => p.Length == 0 ? root : p ).Prepend( "" ).ToArray();
	}

	// Several animal P3Ds store independently animated limbs with no parent link.
	// Reconstruct the missing chains for physics while keeping every authored link.
	public void ConnectAnimalBones()
	{
		if ( BoneNames.Length == 5 && BoneNames[0] == "body" && BoneParents.All( string.IsNullOrEmpty )
			&& BoneNames.Skip( 1 ).All( b => b.EndsWith( "wing", StringComparison.Ordinal ) ) )
		{
			Array.Fill( BoneParents, "body", 1, 4 );
			return;
		}
		if ( Doors.Count != 0 || !BoneNames.Contains( "hips" ) || !BoneNames.Contains( "spine" ) ||
			BoneNames.Length > 256 || BoneParents.Count( string.IsNullOrEmpty ) < 2 )
			return;
		// Repeated names would make the chains ambiguous, so keep the authored hierarchy.
		var parents = new Dictionary<string, string>( BoneNames.Length );
		for ( int i = 0; i < BoneNames.Length; i++ )
			if ( !parents.TryAdd( BoneNames[i], BoneParents[i] ) )
				return;
		string First( params string[] candidates ) => candidates.FirstOrDefault( parents.ContainsKey ) ?? "hips";
		foreach ( string bone in BoneNames )
		{
			if ( bone == "hips" || parents[bone].Length != 0 )
				continue;
			string side = bone.StartsWith( "left" ) ? "left" : bone.StartsWith( "right" ) ? "right" : "";
			string name = bone[side.Length..];
			parents[bone] = name switch
			{
				"headend" or "rearear1" or "rearear2" => First( "head" ),
				"head" => First( "neck2", "neck1", "neck", "spine2", "spine" ),
				"neck" or "shoulder" => First( "spine2", "spine1", "spine" ),
				"arm" => First( side + "shoulder", "spine2", "spine" ),
				"forearm" => First( side + "arm" ),
				"hand" => First( side + "forearm" ),
				"leg" => First( side + "upleg" ),
				"foot" => First( side + "leg" ),
				_ when name.EndsWith( "_dummy" ) => First( bone[..^6], side + "foot" ),
				_ when char.IsDigit( bone[^1] ) && bone[^1] > '1' => First( bone[..^1] + (char)(bone[^1] - 1) ),
				_ when name.StartsWith( "foot" ) || name == "toebase" => First( side + "foot" ),
				_ when name.StartsWith( "hand" ) || name == "fingerbase" => First( side + "hand" ),
				"neck1" => First( "neck" ),
				"spine1" => First( "spine" ),
				_ => "hips"
			};
		}
		var ordered = new List<string>( BoneNames.Length );
		var indices = new Dictionary<string, int>();
		while ( ordered.Count < BoneNames.Length )
		{
			int previous = ordered.Count;
			foreach ( string bone in BoneNames )
				if ( !indices.ContainsKey( bone ) && (parents[bone].Length == 0 || indices.ContainsKey( parents[bone] )) )
				{
					indices.Add( bone, ordered.Count );
					ordered.Add( bone );
				}
			if ( previous == ordered.Count )
				return;
		}
		skinBoneOrder = BoneNames.Select( b => indices[b] ).ToArray();
		ordered.CopyTo( BoneNames );
		for ( int i = 0; i < BoneNames.Length; i++ )
			BoneParents[i] = parents[BoneNames[i]];
	}
	public Vec3 ModelCenter { get; }
	public Vec3? CenterOfMass { get; }
	public float ModelRadius { get; }
	public Vec3 InverseInertiaX { get; }
	public Vec3 InverseInertiaY { get; }
	public Vec3 InverseInertiaZ { get; }

	/// <summary>
	/// The index of the level with exactly this resolution, or -1.
	/// </summary>
	public int FindLod( float resolution ) => Array.IndexOf( Resolutions, resolution );

	/// <summary>
	/// The levels drawn in the world, in file order.
	/// </summary>
	public IEnumerable<int> VisualLods => Enumerable.Range( 0, Resolutions.Length ).Where( i => LodResolution.IsVisual( Resolutions[i] ) );

	/// <summary>
	/// The named single points of the Memory level, in model space.
	/// </summary>
	public IEnumerable<(string Name, Vec3 Point)> ReadMemoryPoints()
	{
		int memory = FindLod( LodResolution.Memory );
		if ( memory < 0 )
			yield break;

		var selections = new Dictionary<string, int>();
		var lod = ReadLod( memory, pointSelections: selections );
		foreach ( var (name, index) in selections )
		{
			if ( (uint)index < lod.Positions.Length )
				yield return (name, lod.Positions[index] + ModelCenter);
		}
	}

	static bool SupportsVersion( int version ) => version is 40 or 43 or 48 or 49 or 50 or 52 or 73 || IsDayZ( version );

	/// <summary>
	/// DayZ's game files are version 54, and its tools write 53, 55 and 56.
	/// Their header, animations and materials differ from Arma 3's files of the same numbers.
	/// </summary>
	static bool IsDayZ( int version ) => version is >= 53 and <= 56;

	// Only classify assets when the entire ODOL resolution table fits in the inspected header.
	internal static bool HasOnlySpecialLods( ReadOnlySpan<byte> header )
	{
		if ( header.Length < 12 || BitConverter.ToUInt32( header ) != 0x4c4f444f )
			return false;
		int version = BitConverter.ToInt32( header[4..] );
		if ( !SupportsVersion( version ) )
			return false;
		header = header[(version >= 59 ? 12 : 8)..];
		if ( version >= 58 )
		{
			int end = header.IndexOf( (byte)0 );
			if ( end < 0 )
				return false;
			header = header[(end + 1)..];
		}
		if ( header.Length < 4 )
			return false;
		int count = BitConverter.ToInt32( header );
		if ( count is < 1 or > 128 || header.Length < 4 + count * 4 )
			return false;
		for ( int i = 0; i < count; i++ )
			if ( !(BitConverter.ToSingle( header[(4 + i * 4)..] ) >= 1000) )
				return false;
		return true;
	}

	public OdolModel( byte[] data, IReadOnlyDictionary<string, string> textureOverrides = null )
		: this( () => new MemoryStream( data, false ), textureOverrides )
	{
	}

	// Each LOD reader owns its cursor, including recursive section lookups.
	internal OdolModel( Func<Stream> open, IReadOnlyDictionary<string, string> textureOverrides = null )
	{
		this.open = open;
		this.textureOverrides = UnoccupiedMarkings;
		if ( textureOverrides is { Count: > 0 } )
		{
			var replacements = new Dictionary<string, string>( UnoccupiedMarkings, StringComparer.OrdinalIgnoreCase );
			foreach ( var (selection, texture) in textureOverrides )
				replacements[selection] = texture;
			this.textureOverrides = replacements;
		}
		using var r = new BinaryReader( open() );
		uint signature = r.ReadUInt32();
		if ( signature == 0x444f4c4d )
		{
			mlod = new( r, this.textureOverrides );
			Resolutions = mlod.Lods.Select( l => l.Resolution ).ToArray();
			BoneNames = [];
			BoneParents = [];
			MapType = 22;
			Mass = mlod.Mass;
			return;
		}
		if ( signature != 0x4c4f444f )
			throw new InvalidDataException( "Expected P3D model." );
		version = r.ReadInt32();
		if ( !SupportsVersion( version ) )
			throw new NotSupportedException( $"ODOL version {version}." );
		if ( version >= 59 )
			r.ReadUInt32(); // Steam app ID
		if ( version >= 58 )
			r.CString(); // Model prefix
		Resolutions = new float[r.Count( 128 )];
		for ( int i = 0; i < Resolutions.Length; i++ )
			Resolutions[i] = r.ReadSingle();

		// Model info through the shadow settings and animated flag.
		r.Skip( 4 ); // Model flags
		ModelRadius = r.ReadSingle();
		r.Skip( 64 ); // Geometry sphere, bounding box and hints
		if ( version >= 73 )
			r.Skip( 8 ); // LOD density and draw importance
		if ( version >= 52 )
			r.Skip( 24 ); // Visual bounding box
		ModelCenter = r.Triple();
		r.Skip( 12 ); // Geometry center
		CenterOfMass = r.Triple();
		InverseInertiaX = r.Triple();
		InverseInertiaY = r.Triple();
		InverseInertiaZ = r.Triple();
		r.Skip( 4 ); // Occlusion and centering flags
		bool dayz = IsDayZ( version );
		if ( version >= 73 )
			r.Skip( 1 ); // AI cover flag
		if ( dayz )
			r.Skip( version >= 56 ? 5 : 1 ); // Animation flag
		if ( version > 40 )
			r.Skip( 24 ); // Thermal parameters
		r.Skip( dayz ? 10 : 6 ); // Alpha and shadow settings, which DayZ widens and adds a cover flag to
		if ( version >= 48 )
			r.Skip( 4 ); // Shadow offset
		r.ReadBoolean(); // Animated
		string[] boneNames = [], parents = [];
		if ( r.CString().Length != 0 )
		{
			r.Skip( 1 );
			int bones = r.Count();
			boneNames = new string[bones];
			parents = new string[bones];
			for ( int i = 0; i < bones; i++ )
			{
				boneNames[i] = r.CString();
				parents[i] = r.CString();
			}
			if ( version > 40 )
				r.CString();
		}
		BoneNames = boneNames;
		BoneParents = parents;
		MapType = r.ReadByte();
		ArrayBlock( r, 4 ); // Per-point masses
		Mass = r.ReadSingle();
		r.Skip( 12 ); // Reciprocal and alternate masses
		if ( version >= 73 )
			r.Skip( 6 ); // Explosion shielding and two geometry LOD indices
		r.Skip( version >= 54 && dayz ? 18 : 17 ); // Special LOD indices and shadow settings
		r.CString();
		r.CString();
		r.Skip( dayz && version >= 55 ? 2 : 1 );
		int properties = r.Count();
		for ( int i = 0; i < properties; i++ )
			r.CString();
		if ( version >= 57 )
			r.Skip( 12L * Resolutions.Length ); // Preferred shadow LODs
		if ( r.ReadBoolean() )
			ReadAnimations( r, boneNames, parents );

		offsets = new int[Resolutions.Length];
		int lastByte = checked((int)r.BaseStream.Length - 1);
		for ( int i = 0; i < offsets.Length; i++ )
			offsets[i] = r.Count( lastByte );
	}

	void ReadAnimations( BinaryReader r, string[] bones, string[] parents )
	{
		var animations = new (int Type, string Name, string Source, float Start, float End)[r.Count( 65536 )];
		var hiddenAtSpawn = new bool[animations.Length];
		for ( int i = 0; i < animations.Length; i++ )
		{
			int type = r.Count( 9 );
			string name = r.CString(), source = r.CString();
			float min = r.ReadSingle(), max = r.ReadSingle();
			r.Skip( 8 );
			if ( version >= 56 && !IsDayZ( version ) )
				r.Skip( 8 ); // Period and initial phase
			int address = r.ReadInt32();
			if ( type < 8 )
				animations[i] = (type, name, source, r.ReadSingle(), r.ReadSingle());
			else
			{
				if ( type == 8 )
					r.Skip( 32 );
				else
				{
					float threshold = r.ReadSingle();
					if ( version >= 55 && !IsDayZ( version ) )
						r.ReadSingle(); // Unhide threshold
					if ( max != min && (source.StartsWith( "hit", StringComparison.OrdinalIgnoreCase ) || source.Equals( "damage", StringComparison.OrdinalIgnoreCase )) )
					{
						// Undamaged hit points start at zero. Normalize into the animation's authored range.
						float phase = -min / (max - min);
						if ( address == 1 )
							phase -= MathF.Floor( phase );
						else if ( address == 2 )
							phase = 1 - MathF.Abs( (phase - 2 * MathF.Floor( phase / 2 )) - 1 );
						hiddenAtSpawn[i] = Math.Clamp( phase, 0, 1 ) >= threshold;
					}
				}
				animations[i] = (type, name, source, 0, 0);
			}
		}
		int lods = r.Count( 128 );
		for ( int i = 0; i < lods; i++ )
		{
			int count = r.Count();
			for ( int j = 0; j < count; j++ )
				r.Skip( r.Count() * 4L );
		}
		for ( int i = 0; i < lods; i++ )
			for ( int j = 0; j < animations.Length; j++ )
			{
				var anim = animations[j];
				int bone = r.ReadInt32();
				if ( hiddenAtSpawn[j] && (uint)bone < bones.Length )
				{
					if ( !hiddenDamageBones.TryGetValue( i, out var hidden ) )
						hiddenDamageBones[i] = hidden = [];
					hidden.Add( bone );
				}
				if ( bone < 0 || anim.Type >= 8 )
					continue;
				var pivot = r.Triple();
				var axis = r.Triple();
				if ( i == 0 && (uint)bone < bones.Length && anim.Source.Equals( "wheel", StringComparison.OrdinalIgnoreCase ) && anim.Type < 4 )
					WheelSpinBones.Add( bone );
				if ( i == 0 && (uint)bone < bones.Length && anim.Type >= 4 && anim.Source.Equals( "altSurface", StringComparison.OrdinalIgnoreCase )
					&& axis.LengthSquared() > 1e-10f && !GearSliders.Any( gear => gear.Bone == bone ) )
					GearSliders.Add( new( bone, anim.Name, anim.Source, pivot, axis, anim.Start, anim.End, true ) );
				if ( (uint)bone < bones.Length && anim.Type < 4 && axis.LengthSquared() > 1e-10f
					&& (anim.Source.Equals( "rotorH", StringComparison.OrdinalIgnoreCase ) || anim.Source.Equals( "rotorV", StringComparison.OrdinalIgnoreCase ))
					&& !Rotors.Any( rotor => rotor.Bone == bone ) )
					Rotors.Add( new( bone, anim.Name, anim.Source, pivot, axis, anim.Start, anim.End, false ) );
				// A vehicle's steering wheel turns with the steering, about the axis its animation names.
				if ( SteeringWheel is null && (uint)bone < bones.Length && anim.Type < 4 && axis.LengthSquared() >= 1e-10f
					&& anim.Source.Equals( "steeringwheel", StringComparison.OrdinalIgnoreCase ) )
					SteeringWheel = new( bone, anim.Name, anim.Source, pivot, axis, anim.Start, anim.End, false );
				if ( bone >= bones.Length || Doors.Any( d => d.Bone == bone ) )
					continue;
				if ( !DoorName( anim.Name ) && !DoorName( anim.Source ) && !DoorName( bones[bone] ) )
					continue;
				if ( axis.LengthSquared() < 1e-10f )
					continue;
				Doors.Add( new( bone, anim.Name, anim.Source, pivot, axis, anim.Start, anim.End, anim.Type >= 4 ) );
			}
		if ( Doors.Count == 0 )
			return;
		boneDoors = new int[bones.Length];
		for ( int i = 0; i < bones.Length; i++ )
		{
			int bone = i, door = -1;
			for ( int depth = 0; bone >= 0 && depth < bones.Length; depth++ )
			{
				door = Doors.FindIndex( d => d.Bone == bone );
				if ( door >= 0 || parents[bone].Length == 0 )
					break;
				bone = Array.FindIndex( bones, n => n.Equals( parents[bone], StringComparison.OrdinalIgnoreCase ) );
			}
			boneDoors[i] = door;
		}
	}

	static bool DoorName( string name ) =>
		new[] { "door", "dver", "gate", "vrat", "brana" }.Any( part => name.Contains( part, StringComparison.OrdinalIgnoreCase ) );

	byte[] ArrayBlock( BinaryReader r, int stride ) => r.Block( checked(r.Count() * stride), version < 44, version >= 64 );

	byte[] Condensed( BinaryReader r, int stride, out int count, out bool fill )
	{
		count = r.Count();
		fill = r.ReadBoolean();
		return fill ? r.Block( stride ) : r.Block( checked(count * stride), version < 44, version >= 64 );
	}

	/// <summary>
	/// Whether a material takes its colour from a macro texture of its own, so it needs no diffuse texture.
	/// Skin keeps its macro in stage 2, the other Super shaders in stage 3.
	/// </summary>
	static bool PaintedByMacro( ModelMaterial material )
	{
		int stage = material.Kind switch
		{
			MaterialKind.Super or MaterialKind.SpecularMap => 3,
			MaterialKind.Skin => 2,
			_ => -1
		};
		return stage >= 0 && stage < material.Layers.Length && material.Layers[stage]?.Path is { Length: > 0 } path && !path.StartsWith( '#' );
	}

	public MeshData ReadVisualLod( int lod, bool skinned = false )
	{
		var mesh = ReadLod( lod, skinned: skinned );
		if ( !mesh.MissingVisualMaterial || mesh.Sections.Any( s => s.IsDrawable ) )
			return mesh;

		// Layered buildings can lose both their material and its second UV set in a far LOD.
		// Keep the nearest usable geometry and its matching UVs together.
		foreach ( int index in Enumerable.Range( 0, Resolutions.Length ).Where( i => Resolutions[i] < Resolutions[lod] ).OrderByDescending( i => Resolutions[i] ) )
		{
			var closer = ReadLod( index, skinned: skinned );
			if ( closer.MissingVisualMaterial )
				continue;
			if ( closer.Proxies.Length == 0 && closer.Sections.Any( s => !s.IsEmpty && s.Multi?.Kind == MaterialKind.Layered ) )
				return closer;
			break;
		}
		return mesh;
	}

	public MeshData ReadLod( int lod, List<int[]> convexComponents = null, bool skinned = false, Dictionary<string, int> pointSelections = null,
		Dictionary<string, int[]> boneSelections = null )
	{
		if ( mlod is not null )
		{
			var level = mlod.Lods[lod];
			convexComponents?.AddRange( level.Hulls );
			if ( pointSelections is not null )
				foreach ( var point in level.Points )
					pointSelections[point.Key] = point.Value;
			return level.Mesh;
		}
		using var r = new BinaryReader( open() );
		r.BaseStream.Position = offsets[lod];
		var proxies = new Proxy[r.Count( minElementBytes: 65 )];
		for ( int i = 0; i < proxies.Length; i++ )
		{
			string path = RvUtility.NormalizePath( r.CString() );
			var right = r.Triple();
			var up = r.Triple();
			var forward = r.Triple();
			var origin = r.Triple();
			r.Skip( 8 ); // Proxy sequence ID and named selection.
			proxies[i] = new( path, right, up, forward, origin, r.ReadInt32() );
			r.Skip( 4 );
		}
		int[] boneMap = new int[r.Count( minElementBytes: 4 )];
		for ( int i = 0; i < boneMap.Length; i++ )
			boneMap[i] = r.ReadInt32();
		int links = r.Count();
		for ( int i = 0; i < links; i++ )
			r.Skip( r.Count() * 4L );
		if ( version >= 50 )
			r.Skip( 4 ); // Vertex count; clip flags moved to the vertex table.
		else
			Condensed( r, 4, out _, out _ );
		r.Skip( version >= 52 ? 52 : 48 ); // LOD hints and bounds preceding the texture table.
		var textures = new string[r.Count( 65536 )];
		for ( int i = 0; i < textures.Length; i++ )
			textures[i] = RvUtility.ForwardSlashes( r.CString() ).ToLowerInvariant();
		int materials = r.Count( minElementBytes: 100 );
		var bindings = new (string Color, ModelMaterial Multi)[materials];
		var physicalSurfaces = new string[materials];
		for ( int i = 0; i < materials; i++ )
			bindings[i] = ReadMaterial( r, IsDayZ( version ), out physicalSurfaces[i] );
		ArrayBlock( r, IndexSize );
		ArrayBlock( r, IndexSize );

		int faceCount = r.Count( minElementBytes: 1 + 3 * IndexSize );
		r.Skip( 6 );
		var indices = new System.Collections.Generic.List<int>( faceCount * 3 );
		var faceOffsets = new int[faceCount + 1];
		int offset = 0;
		for ( int i = 0; i < faceCount; i++ )
		{
			faceOffsets[i] = offset;
			int sides = r.ReadByte();
			if ( sides is not (3 or 4) )
				throw new InvalidDataException( "Invalid ODOL polygon." );
			int a = ReadIndex( r ), b = ReadIndex( r ), c = ReadIndex( r );
			indices.Add( a );
			indices.Add( b );
			indices.Add( c );
			if ( sides == 4 )
			{
				indices.Add( a );
				indices.Add( c );
				indices.Add( ReadIndex( r ) );
			}
			offset += (sides + 1) * IndexSize;
		}
		faceOffsets[faceCount] = offset;
		int SectionIndex( int boundary )
		{
			int face = Array.BinarySearch( faceOffsets, boundary );
			if ( face < 0 )
				throw new InvalidDataException( "ODOL section boundary is not a face offset." );
			// Each n-sided polygon stores n+1 index-sized units and emits 3*(n-2) indices.
			return 3 * (boundary / IndexSize - 3 * face);
		}
		var sections = new Section[r.Count( minElementBytes: 34 )];
		var missingBindings = new List<(int Section, ModelMaterial Material)>();
		var painted = new List<(int Section, ModelMaterial Material)>();
		for ( int i = 0; i < sections.Length; i++ )
		{
			int start = SectionIndex( r.ReadInt32() ), end = SectionIndex( r.ReadInt32() );
			r.Skip( 12 );
			int texture = r.ReadInt16();
			bool proxyFaces = (r.ReadInt32() & HiddenProxyFaces) != 0;
			int material = r.ReadInt32();
			if ( material == -1 )
				r.CString();
			r.Skip( r.Count() * 4L );
			if ( version >= 67 && r.ReadInt32() >= 1 )
				r.Skip( 44 ); // Optional section parameters
			if ( texture >= textures.Length || material >= materials )
				throw new InvalidDataException( "ODOL section references a missing texture or material." );
			var binding = material >= 0 ? bindings[material] : default;
			var color = texture >= 0 && textures[texture].Length > 0 ? textures[texture] : binding.Color ?? "";
			// The one triangle per proxy that marks where it sits is never drawn, whatever material it was left with.
			if ( proxyFaces )
			{
				binding = default;
				color = "";
			}
			bool needsTexture = binding.Multi?.Kind is (MaterialKind.Super or MaterialKind.Skin or MaterialKind.SpecularMap or MaterialKind.Basic);
			sections[i] = new( start, end, color, color.Length == 0 && needsTexture ? null : binding.Multi, material >= 0 ? physicalSurfaces[material] : null );
			if ( end > start && color.Length == 0 && needsTexture && PaintedByMacro( binding.Multi ) )
				painted.Add( (i, binding.Multi) );
			if ( end > start && color.Length == 0 && sections[i].Multi is null && binding.Multi is not null && Resolutions[lod] < 1000 )
				missingBindings.Add( (i, binding.Multi) );
		}
		// A distant mesh can retain its RVMAT but omit the diffuse texture used by its near mesh.
		if ( missingBindings.Count > 0 && !sections.Any( s => s.IsDrawable ) )
		{
			int near = Array.IndexOf( Resolutions, Resolutions.Min() );
			if ( Resolutions[near] < Resolutions[lod] )
			{
				var nearSections = ReadLod( near ).Sections;
				foreach ( var (section, materialBinding) in missingBindings )
				{
					var matches = nearSections.Where( s => !s.IsEmpty && s.Multi?.Name == materialBinding.Name )
						.Select( s => s.Texture ).Distinct().Take( 2 ).ToArray();
					if ( matches is [{ Length: > 0 } texturePath] )
						sections[section] = sections[section] with { Texture = texturePath, Multi = materialBinding };
				}
			}
		}
		// An untextured section whose RVMAT paints it from its macro stage, like a container's inner lining,
		// is drawn the way the game does: the macro over a white base. A texture borrowed from a closer level wins.
		foreach ( var (section, materialBinding) in painted )
		{
			if ( sections[section].Multi is null )
				sections[section] = sections[section] with { Multi = materialBinding };
		}
		bool missingVisualMaterial = Resolutions[lod] < 1000 && proxies.Length == 0 && indices.Count > 0 && sections.Length > 0
			&& !sections.Any( s => s.IsDrawable );
		int[] rotorTriangles = null;
		int selections = r.Count();
		for ( int i = 0; i < selections; i++ )
		{
			string selection = r.CString();
			var faces = ArrayBlock( r, IndexSize );
			r.Skip( 5 );
			var sectionIndices = ArrayBlock( r, 4 );
			if ( selection.Contains( "svetlo", StringComparison.OrdinalIgnoreCase ) || selection.Contains( "light", StringComparison.OrdinalIgnoreCase ) )
				for ( int j = 0; j < sectionIndices.Length; j += 4 )
				{
					int index = BitConverter.ToInt32( sectionIndices, j );
					if ( (uint)index >= sections.Length || sections[index].Multi is not { } mat )
						continue;
					// OA uses the no-thermal-write variant on the same switched halo cards.
					if ( !mat.Name.EndsWith( "/default_flash_2pass.rvmat", StringComparison.OrdinalIgnoreCase )
						&& !mat.Name.EndsWith( "/default_flash_2pass_notiwrite.rvmat", StringComparison.OrdinalIgnoreCase ) )
						continue;
					// A halo card only shows while its lamp is lit, and nothing here lights one.
					sections[index] = sections[index] with { Texture = "", Multi = null };
				}
			if ( textureOverrides.TryGetValue( selection, out var replacement ) )
				for ( int j = 0; j < sectionIndices.Length; j += 4 )
				{
					int index = BitConverter.ToInt32( sectionIndices, j );
					if ( (uint)index < sections.Length )
						sections[index] = sections[index] with { Texture = replacement, Multi = replacement.Length == 0 ? null : sections[index].Multi };
				}
			var vertices = ArrayBlock( r, IndexSize );
			ArrayBlock( r, 1 );
			int count = vertices.Length / IndexSize;
			if ( RotorSelections.TryGetValue( selection, out int choice ) )
			{
				rotorTriangles ??= Enumerable.Repeat( -1, indices.Count / 3 ).ToArray();
				for ( int j = 0; j < sectionIndices.Length; j += 4 )
				{
					int index = BitConverter.ToInt32( sectionIndices, j );
					if ( (uint)index >= sections.Length ) continue;
					var section = sections[index];
					Array.Fill( rotorTriangles, choice, section.First / 3, (section.End - section.First) / 3 );
				}
				for ( int j = 0; j < faces.Length / IndexSize; j++ )
				{
					int face = SelectionIndex( faces, j );
					if ( (uint)face >= faceCount ) continue;
					int start = faceOffsets[face] / IndexSize - 3 * face;
					int end = faceOffsets[face + 1] / IndexSize - 3 * (face + 1);
					Array.Fill( rotorTriangles, choice, start, end - start );
				}
				if ( count > 0 && faces.Length == 0 && sectionIndices.Length == 0 )
				{
					var selected = Enumerable.Range( 0, count ).Select( j => SelectionIndex( vertices, j ) ).ToHashSet();
					for ( int j = 0; j < indices.Count; j += 3 )
						if ( selected.Contains( indices[j] ) && selected.Contains( indices[j+1] ) && selected.Contains( indices[j+2] ) )
							rotorTriangles[j / 3] = choice;
				}
			}
			if ( pointSelections is not null && count == 1 )
				pointSelections[selection] = SelectionIndex( vertices, 0 );
			if ( count < 4 )
				continue;
			bool bone = boneSelections is not null && BoneNames.Contains( selection, StringComparer.OrdinalIgnoreCase );
			bool hull = convexComponents is not null && selection.StartsWith( "component", StringComparison.OrdinalIgnoreCase )
				&& uint.TryParse( selection.AsSpan( 9 ), out _ );
			if ( !bone && !hull )
				continue;
			var members = new int[count];
			for ( int j = 0; j < count; j++ )
				members[j] = SelectionIndex( vertices, j );
			if ( bone )
				boneSelections[selection] = members;
			if ( hull )
				convexComponents.Add( members );
		}
		int properties = r.Count();
		bool slopeLandContact = false;
		bool explicitShadowBuffer = false;
		bool treeDamage = false;
		for ( int i = 0; i < properties; i++ )
		{
			string key = r.CString(), value = r.CString();
			if ( key.Equals( "damage", StringComparison.OrdinalIgnoreCase ) || key.Equals( "dammage", StringComparison.OrdinalIgnoreCase ) )
				treeDamage = value.Equals( "tree", StringComparison.OrdinalIgnoreCase );
			if ( key.Equals( "sbsource", StringComparison.OrdinalIgnoreCase ) )
				explicitShadowBuffer = value.Equals( "explicit", StringComparison.OrdinalIgnoreCase );
			slopeLandContact |= key.Equals( "placement", StringComparison.OrdinalIgnoreCase )
				&& value.Equals( "slopelandcontact", StringComparison.OrdinalIgnoreCase );
		}
		int frames = r.Count();
		for ( int i = 0; i < frames; i++ )
		{
			r.Skip( 4 );
			r.Skip( r.Count() * 12L );
		}
		r.Skip( 17 );

		if ( version >= 50 )
			Condensed( r, 4, out _, out _ );
		var uv = ReadUV( r );
		int sets = r.Count( 32 );
		var uv1 = sets > 1 ? ReadUV( r ) : uv;
		for ( int i = 2; i < sets; i++ )
			ReadUV( r );
		var points = ArrayBlock( r, 12 );
		var positions = new Vec3[points.Length / 12];
		for ( int i = 0; i < positions.Length; i++ )
			positions[i] = new( BitConverter.ToSingle( points, i * 12 ), BitConverter.ToSingle( points, i * 12 + 4 ), BitConverter.ToSingle( points, i * 12 + 8 ) );
		foreach ( int index in indices )
			if ( (uint)index >= positions.Length )
				throw new InvalidDataException( "ODOL face references a missing vertex." );
		var normals = ReadNormals( r );
		int[] vertexDoors = null;
		(uint Bones, uint Weights)[] skin = null;
		bool[] weighted = null;
		hiddenDamageBones.TryGetValue( lod, out var hiddenBones );
		var hiddenVertices = hiddenBones is not null && Resolutions[lod] < LodResolution.FirstShadow ? new bool[positions.Length] : null;
		if ( Doors.Count > 0 || skinned || hiddenVertices is not null )
		{
			ArrayBlock( r, version < 45 ? 24 : 8 ); // Tangent and bitangent.
			var weights = ArrayBlock( r, 12 );
			if ( Doors.Count > 0 )
			{
				vertexDoors = new int[positions.Length];
				Array.Fill( vertexDoors, -1 );
			}
			if ( skinned )
			{
				skin = new (uint, uint)[positions.Length];
				Array.Fill( skin, (0u, 255u) );
				weighted = new bool[positions.Length];
			}
			for ( int i = 0; i < Math.Min( weights.Length / 12, positions.Length ); i++ )
			{
				int weightOffset = i * 12;
				if ( weights[weightOffset] == 0 )
					continue;
				int local = weights[weightOffset + 4];
				if ( hiddenVertices is not null && local < boneMap.Length )
					hiddenVertices[i] = hiddenBones.Contains( boneMap[local] );
				if ( vertexDoors is not null && local < boneMap.Length && (uint)boneMap[local] < boneDoors.Length )
					vertexDoors[i] = boneDoors[boneMap[local]];
				if ( skin is null )
					continue;
				uint bones = 0, amounts = 0;
				for ( int j = 0; j < Math.Min( 4, BitConverter.ToInt32( weights, weightOffset ) ); j++ )
				{
					int slot = weightOffset + 4 + 2 * j;
					local = weights[slot];
					if ( local >= boneMap.Length || (uint)boneMap[local] >= BoneNames.Length )
						continue;
					int bone = boneMap[local];
					if ( skinBoneOrder is not null )
					{
						if ( bone >= skinBoneOrder.Length )
							continue;
						bone = skinBoneOrder[bone];
					}
					// Each influence packs into eight bits, which a higher bone would overflow into the next.
					if ( bone > 255 )
						continue;
					bones |= (uint)bone << (8 * j);
					amounts |= (uint)weights[slot + 1] << (8 * j);
				}
				if ( amounts != 0 )
				{
					skin[i] = (bones, amounts);
					weighted[i] = true;
				}
			}
		}
		if ( rotorTriangles is not null )
		{
			var split = new List<Section>();
			foreach ( var section in sections )
				for ( int first = section.First; first < section.End; )
				{
					int choice = rotorTriangles[first / 3];
					int end = first + 3;
					while ( end < section.End && rotorTriangles[end / 3] == choice ) end += 3;
					split.Add( section with { First = first, End = end, RotorChoice = choice } );
					first = end;
				}
			sections = split.ToArray();
		}
		var mesh = new MeshData( positions, normals, uv, uv1, indices.ToArray(), sections, slopeLandContact, vertexDoors )
		{
			Skin = skin,
			Weighted = weighted,
			Proxies = proxies,
			MissingVisualMaterial = missingVisualMaterial,
			ExplicitShadowBuffer = explicitShadowBuffer,
			TreeDamage = treeDamage
		};
		return hiddenVertices is null ? mesh : mesh.SelectTriangles( vertex => !hiddenVertices[vertex] );
	}

	int IndexSize => version >= 69 ? 4 : 2;
	int ReadIndex( BinaryReader r ) => IndexSize == 4 ? r.Count() : r.ReadUInt16();
	int SelectionIndex( byte[] data, int index ) => IndexSize == 4
		? BitConverter.ToInt32( data, index * 4 ) : BitConverter.ToUInt16( data, index * 2 );

	Vec3[] ReadNormals( BinaryReader r )
	{
		var packed = Condensed( r, version < 45 ? 12 : 4, out int count, out bool fill );
		var normals = new Vec3[count];
		for ( int i = 0; i < normals.Length; i++ )
		{
			if ( version < 45 )
			{
				int p = fill ? 0 : i * 12;
				// The older float normals point opposite the packed representation used by later models.
				normals[i] = -new Vec3( BitConverter.ToSingle( packed, p ), BitConverter.ToSingle( packed, p + 4 ), BitConverter.ToSingle( packed, p + 8 ) );
				continue;
			}
			int bits = BitConverter.ToInt32( packed, fill ? 0 : i * 4 );
			normals[i] = new Vec3( bits << 22 >> 22, bits << 12 >> 22, bits << 2 >> 22 ) / 511f;
		}
		return normals;
	}

	Vec2[] ReadUV( BinaryReader r )
	{
		if ( version < 45 )
		{
			var floats = Condensed( r, 8, out int length, out bool constant );
			var coords = new Vec2[length];
			for ( int i = 0; i < length; i++ )
			{
				int p = constant ? 0 : i * 8;
				coords[i] = new( BitConverter.ToSingle( floats, p ), BitConverter.ToSingle( floats, p + 4 ) );
			}
			return coords;
		}
		var min = new Vec2( r.ReadSingle(), r.ReadSingle() );
		var max = new Vec2( r.ReadSingle(), r.ReadSingle() );
		var bytes = Condensed( r, 4, out int count, out bool fill );
		var uv = new Vec2[count];
		for ( int i = 0; i < count; i++ )
		{
			int p = fill ? 0 : i * 4;
			var signed = new Vec2( BitConverter.ToInt16( bytes, p ), BitConverter.ToInt16( bytes, p + 2 ) );
			uv[i] = min + (signed + new Vec2( 32767 )) / 65534 * (max - min);
		}
		return uv;
	}

	/// <summary>
	/// Perceptual microfacet roughness for an authored specular colour and exponent.
	/// </summary>
	internal static float Roughness( Vec3 specular, float power )
	{
		if ( !(power > 0) )
			return 1;

		// A narrow but weak highlight should not turn the whole surface into an SSR reflector.
		float strength = Math.Clamp( Math.Max( specular.X, Math.Max( specular.Y, specular.Z ) ), 0, 1 );
		return 1 - strength * (1 - MathF.Pow( 2 / (power + 2), 0.25f ));
	}

	static (string Color, ModelMaterial Multi) ReadMaterial( BinaryReader r, bool dayz, out string physicalSurface )
	{
		string name = RvUtility.ForwardSlashes( r.CString() ).ToLowerInvariant();
		int version = r.Count( 20 );
		var emissive = r.Triple();
		float emissiveAlpha = r.ReadSingle();
		var ambient = r.Triple();
		r.Skip( 4 ); // Ambient alpha.
		var diffuse = r.Triple();
		float diffuseAlpha = r.ReadSingle();
		var forcedDiffuse = r.Triple();
		r.Skip( 4 ); // Forced diffuse alpha.
		var specular = r.Triple();
		r.Skip( 20 ); // Specular alpha and specular tint.
		// DayZ v20 inserts two four-float parameters before the specular exponent.
		if ( dayz && version == 20 )
			r.Skip( 32 );
		float power = r.ReadSingle();
		float roughness = Roughness( specular, power );

		// DayZ's material versions carry extra shading parameters here.
		r.Skip( version switch
		{
			<= 11 => 0,
			15 => 40,
			16 => 56,
			20 => dayz ? 72 : 104,
			_ => throw new NotSupportedException( $"Embedded material version {version}." )
		} );
		int pixelShader = r.ReadInt32();
		// Shader numbers past TreeAdvTrunk differ between titles. Fold the variants into the shaders they extend:
		// SuperAToC and SuperHair are Super cut out by its own alpha, TreeAdvTrans is TreeAdv with backlit leaves.
		pixelShader = (dayz, pixelShader) switch
		{
			(false, 138 or 132) or (true, 129) => 102,
			(false, 148) => 114,
			_ => pixelShader
		};
		r.Skip( 12 );
		if ( version == 3 )
			r.Skip( 1 );
		physicalSurface = version >= 6 ? RvUtility.ForwardSlashes( r.CString() ) : null;
		int renderFlags = 0;
		if ( version >= 4 )
		{
			r.Skip( 4 );
			renderFlags = r.ReadInt32();
		}
		int stages = version > 6 ? r.Count( minElementBytes: 1 ) : 0;
		int transforms = version > 8 ? r.Count( minElementBytes: 52 ) : 0;
		(string Path, uint Transform) Stage()
		{
			if ( version >= 5 )
				r.Skip( 4 );
			string path = RvUtility.ForwardSlashes( r.CString() ).ToLowerInvariant();
			uint transform = version >= 8 ? r.ReadUInt32() : 0;
			if ( version >= 11 )
				r.Skip( 1 );
			return (path, transform);
		}
		var slots = new (string Path, uint Transform)[stages];
		for ( int i = 0; i < stages; i++ )
			slots[i] = Stage();
		var generators = new (uint UV, Vec3 U, Vec3 V, Vec3 Offset)[transforms];
		for ( int i = 0; i < transforms; i++ )
		{
			uint uv = r.ReadUInt32();
			var u = r.Triple();
			var v = r.Triple();
			r.Triple();
			generators[i] = (uv, u, v, r.Triple());
		}
		if ( version >= 10 )
			Stage();
		if ( pixelShader is (3 or 58) && stages >= 4 && transforms > 0 )
			return (slots[0].Path, new( name, [ReadLayer( 0 ), ReadLayer( 1 ), ReadLayer( 2 ), ReadLayer( 3 )], MaterialKind.ThroughTree,
				diffuse, pixelShader == 58 ? roughness : 1, ambient, forcedDiffuse, emissive ));
		if ( pixelShader == 56 && stages >= 3 && transforms > 0 )
			return (slots[0].Path, new( name, [ReadLayer( 1 ), ReadLayer( 2 )], MaterialKind.Glass, diffuse, roughness, ambient, forcedDiffuse, emissive, diffuseAlpha, RenderFlags: renderFlags ));
		if ( pixelShader == 0 )
			return (stages > 0 ? slots[0].Path : "", new( name, [], MaterialKind.Basic, diffuse, roughness, ambient, forcedDiffuse, emissive, SpecularTint: specular ));
		// Grass sections may inherit the diffuse atlas from material stage zero.
		if ( pixelShader == 59 )
			return (stages > 0 ? slots[0].Path : "", new( name, [], MaterialKind.Grass, diffuse, roughness, ambient, forcedDiffuse, emissive ));
		bool tree = pixelShader is (107 or 114 or 116) && stages >= 3;
		bool standardStages = pixelShader is (102 or 110) && stages >= 6;
		if ( pixelShader == 2 && stages >= 2 && transforms > 0 )
		{
			// NormalMap has a tangent-space normal in Stage1. Its optional irradiance
			// lookup is lighting data, not a detail or specular texture.
			Layer[] layers = [ReadLayer( 0 ), ReadLayer( 1 ), EmptyLayer, EmptyLayer, EmptyLayer, UniformSpecular];
			return (slots[0].Path, new( name, layers, MaterialKind.Super, diffuse, roughness, ambient, forcedDiffuse, emissive, diffuseAlpha, RenderFlags: renderFlags ));
		}
		if ( transforms > 0 && (pixelShader == 5 && stages >= 3 || pixelShader == 6 && stages >= 2 || pixelShader == 15 && stages >= 4) )
		{
			// These layouts have uniform material specularity without a per-pixel mask.
			Layer[] layers = [ReadLayer( 0 ), pixelShader == 5 ? ReadLayer( 1 ) : EmptyLayer,
				ReadLayer( pixelShader == 5 ? 2 : 1 ), pixelShader == 15 ? ReadLayer( 2 ) : EmptyLayer,
				pixelShader == 15 ? ReadLayer( 3 ) : EmptyLayer, UniformSpecular];
			return (slots[0].Path, new( name, layers, MaterialKind.Super, diffuse, roughness, ambient, forcedDiffuse, emissive, diffuseAlpha, RenderFlags: renderFlags ));
		}
		if ( pixelShader is >= 18 and <= 25 && transforms > 0 )
		{
			// The older SM and SMDI shaders use the same stages as Super, with optional
			// detail and macro/ambient stages omitted from the file.
			bool detail = pixelShader is 19 or 21 or 23 or 25;
			bool macro = pixelShader is 20 or 21 or 24 or 25;
			int specularStage = 2 + (detail ? 1 : 0) + (macro ? 2 : 0);
			if ( stages > specularStage )
			{
				Layer[] layers = [ReadLayer( 0 ), ReadLayer( 1 ), detail ? ReadLayer( 2 ) : EmptyLayer,
					macro ? ReadLayer( specularStage - 2 ) : EmptyLayer, macro ? ReadLayer( specularStage - 1 ) : EmptyLayer, ReadLayer( specularStage )];
				var kind = pixelShader < 22 ? MaterialKind.SpecularMap : MaterialKind.Super;
				return (slots[0].Path, new( name, layers, kind, diffuse, roughness, ambient, forcedDiffuse, emissive, diffuseAlpha, SpecularTint: specular, SpecularPower: power, RenderFlags: renderFlags ));
			}
		}
		// CalmWater: ponds and streams. The section's own texture is its ripple or flow map.
		if ( pixelShader == 111 )
			return (stages > 0 ? slots[0].Path : "", new( name, [], MaterialKind.Water, diffuse, roughness, ambient, forcedDiffuse, emissive ));

		if ( (!standardStages && !tree && (pixelShader != 103 || stages < 11)) || transforms == 0 )
			return (stages > 0 ? slots[0].Path : "", null);
		Layer ReadLayer( int index )
		{
			var slot = slots[index];
			if ( slot.Transform >= generators.Length )
				throw new InvalidDataException( "RVMAT stage references a missing UV transform." );
			var g = generators[slot.Transform];
			return new Layer( slot.Path, g.UV, g.U, g.V, g.Offset );
		}
		return (standardStages ? slots[0].Path : "", new( name, Enumerable.Range( 0, standardStages ? 6 : slots.Length ).Select( ReadLayer ).ToArray(), pixelShader switch
		{
			107 => MaterialKind.Tree,
			114 => MaterialKind.AdvancedTree,
			116 => MaterialKind.AdvancedTreeTrunk,
			110 => MaterialKind.Skin,
			102 => MaterialKind.Super,
			_ => MaterialKind.Layered
		}, diffuse, roughness, ambient, forcedDiffuse, emissive, diffuseAlpha, emissiveAlpha, SpecularTint: specular, SpecularPower: power, RenderFlags: renderFlags ));
	}
}

