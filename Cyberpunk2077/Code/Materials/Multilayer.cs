using Cyberpunk2077.Red;
using System.Collections.Concurrent;

namespace Cyberpunk2077;

/// <summary>
/// One surface layer of a multilayered material: a tiled .mltemplate with the setup's overrides applied.
/// Levels are ( in low, in high, out low, out high ).
/// </summary>
internal sealed record LayerDefinition( RedResourceRef Color, RedResourceRef Normal, RedResourceRef Roughness, RedResourceRef Metalness,
	bool ColorSrgb, Vector4 Uv, Vector3 Tint, Vector4 RoughnessLevels, Vector4 MetalnessLevels, float NormalStrength, float Opacity );

/// <summary>
/// What <c>shaders/cyberpunk2077_multilayer.shader</c> draws: the layers kept, base first, the mask array holding
/// layer k's coverage in slice k - 1, and the mesh's own normal map. Terrain also has <paramref name="MacroColor"/>,
/// the cell's colour baked from above, which it fades to away from the camera.
/// </summary>
internal sealed record MultilayerDescription( IReadOnlyList<LayerDefinition> Layers, MultilayerMaskTexture Mask, RedResourceRef GlobalNormal, RedResourceRef MacroColor );

/// <summary>
/// Reads multilayered materials: a setup (.mlsetup) listing layers bottom to top, each a layer template
/// (.mltemplate) with color/normal/roughness/metalness maps, tiling and named overrides; and a mask (.mlmask)
/// giving each layer's coverage. Microblends (detail normals that break up mask edges) aren't drawn.
/// </summary>
internal static class Multilayer
{
	/// <summary>
	/// Layers drawn per material. Materials with more keep the base and the layers covering the most surface.
	/// </summary>
	public const int MaxLayers = 8;

	const float MinCoverage = 0.001f;

	sealed record LayerTemplate( RedResourceRef Color, RedResourceRef Normal, RedResourceRef Roughness, RedResourceRef Metalness, float Tiling,
		Dictionary<string, Vector3> Colors, Dictionary<string, float> NormalStrengths,
		Dictionary<string, Vector2> RoughnessIn, Dictionary<string, Vector2> RoughnessOut,
		Dictionary<string, Vector2> MetalnessIn, Dictionary<string, Vector2> MetalnessOut );

	sealed record Selection( int[] Layers, MultilayerMaskTexture Mask );

	static readonly ConcurrentDictionary<ulong, LayerTemplate> Templates = new();
	static readonly ConcurrentDictionary<ulong, LayerDefinition[]> Setups = new();
	static readonly ConcurrentDictionary<(ulong Setup, ulong Mask), Lazy<Selection>> Selections = new();

	public static void ClearCache()
	{
		Templates.Clear();
		Setups.Clear();
		Selections.Clear();
	}

	/// <summary>
	/// Thread-safe. Null when the setup has no readable layers.
	/// </summary>
	public static MultilayerDescription Describe( GameMount mount, RedResourceRef setup, RedResourceRef mask, RedResourceRef globalNormal, RedResourceRef macroColor )
	{
		var layers = Setups.GetOrAdd( setup.Hash, _ => ReadSetup( mount, setup ) );
		if ( layers.Length == 0 ) return null;

		var selection = Selections.GetOrAdd( (setup.Hash, mask?.Hash ?? 0), _ => new Lazy<Selection>( () => Select( mount, setup, layers, mask ) ) ).Value;
		return new MultilayerDescription( selection.Layers.Select( i => layers[i] ).ToArray(), selection.Mask, globalNormal, macroColor );
	}

	static LayerDefinition[] ReadSetup( GameMount mount, RedResourceRef setup )
	{
		var layers = mount.OpenCr2w( setup )?.Root?.Objects( "layers" ).ToList() ?? [];
		var definitions = new List<LayerDefinition>( layers.Count );

		foreach ( var layer in layers )
		{
			var reference = layer.Ref( "material" );
			var template = reference is null ? null : Templates.GetOrAdd( reference.Hash, _ => ReadTemplate( mount, reference ) );

			// A layer whose template is missing still has to keep its place, or the mask slices would shift.
			if ( template is null )
			{
				definitions.Add( new LayerDefinition( null, null, null, null, false, new Vector4( 1, 1, 0, 0 ), new Vector3( 0.5f ),
					new Vector4( 0, 1, 0.5f, 0.5f ), new Vector4( 0, 1, 0, 0 ), 0, layer.Float( "opacity", 1 ) ) );
				continue;
			}

			var tiling = Positive( layer.Float( "matTile", 1 ) ) * template.Tiling;
			definitions.Add( new LayerDefinition(
				template.Color,
				template.Normal,
				template.Roughness,
				template.Metalness,
				template.Color is not null && TextureConverter.NeedsShaderSrgbDecode( mount, template.Color ),
				new Vector4( tiling, tiling, layer.Float( "offsetU" ), layer.Float( "offsetV" ) ),
				Lookup( template.Colors, layer.String( "colorScale" ), Vector3.One ),
				Levels( template.RoughnessIn, template.RoughnessOut, layer.String( "roughLevelsIn" ), layer.String( "roughLevelsOut" ) ),
				Levels( template.MetalnessIn, template.MetalnessOut, layer.String( "metalLevelsIn" ), layer.String( "metalLevelsOut" ) ),
				Lookup( template.NormalStrengths, layer.String( "normalStrength" ), 1f ),
				layer.Float( "opacity", 1 ) ) );
		}

		return definitions.ToArray();
	}

	static LayerTemplate ReadTemplate( GameMount mount, RedResourceRef reference )
	{
		var template = mount.OpenCr2w( reference )?.Root;
		if ( template?.Type != "Multilayer_LayerTemplate" ) return null;

		var overrides = template.Object( "overrides" );
		return new LayerTemplate(
			template.Ref( "colorTexture" ),
			template.Ref( "normalTexture" ),
			template.Ref( "roughnessTexture" ),
			template.Ref( "metalnessTexture" ),
			Positive( template.Float( "tilingMultiplier", 1 ) ),
			Entries( overrides, "colorScale", e => Floats( e ) is { Length: >= 3 } v ? new Vector3( v[0], v[1], v[2] ) : Vector3.One ),
			Entries( overrides, "normalStrength", e => e.Float( "v", 1 ) ),
			Entries( overrides, "roughLevelsIn", Range ),
			Entries( overrides, "roughLevelsOut", Range ),
			Entries( overrides, "metalLevelsIn", Range ),
			Entries( overrides, "metalLevelsOut", Range ) );
	}

	/// <summary>
	/// Picks the layers to draw and builds their mask slices. Without a readable mask only the base layer is drawn.
	/// </summary>
	static Selection Select( GameMount mount, RedResourceRef setup, LayerDefinition[] layers, RedResourceRef mask )
	{
		MultilayerMask.Images images = null;
		if ( mask is not null && !mask.IsEmpty )
		{
			try
			{
				images = MultilayerMask.Read( mount, mask );
			}
			catch ( Exception e ) when ( e is InvalidDataException or NotSupportedException )
			{
				Log.Warning( $"Couldn't read multilayer mask {mask}: {e.Message}" );
			}
		}

		if ( images is null ) return new Selection( [0], null );

		var covered = Enumerable.Range( 1, Math.Min( layers.Length, images.Layers.Length ) - 1 )
			.Select( i => (Index: i, Coverage: Coverage( images.Layers[i] ) * layers[i].Opacity) )
			.Where( l => l.Coverage > MinCoverage )
			.OrderByDescending( l => l.Coverage )
			.Take( MaxLayers - 1 )
			.Select( l => l.Index )
			.Order()
			.ToArray();

		if ( covered.Length == 0 ) return new Selection( [0], null );

		var slices = covered.Select( i => images.Layers[i] ).ToArray();
		var texture = new MultilayerMaskTexture( $"{mask}+{setup}", images.Width, images.Height, slices );
		return new Selection( [0, .. covered], texture );
	}

	static float Coverage( byte[] image )
	{
		if ( image is null || image.Length == 0 ) return 0;

		long sum = 0;
		foreach ( var value in image ) sum += value;
		return sum / (255f * image.Length);
	}

	static Vector4 Levels( Dictionary<string, Vector2> inputs, Dictionary<string, Vector2> outputs, string inName, string outName )
	{
		var input = Lookup( inputs, inName, new Vector2( 0, 1 ) );
		var output = Lookup( outputs, outName, new Vector2( 0, 1 ) );
		return new Vector4( input.x, input.y, output.x, output.y );
	}

	/// <summary>
	/// The entry the layer names, else the template's neutral "null" entry.
	/// </summary>
	static T Lookup<T>( Dictionary<string, T> entries, string name, T fallback )
	{
		if ( name is not null && entries.TryGetValue( name, out var value ) ) return value;
		return entries.TryGetValue( "null", out var neutral ) ? neutral : fallback;
	}

	static Dictionary<string, T> Entries<T>( RedObject overrides, string list, Func<RedObject, T> read )
	{
		var entries = new Dictionary<string, T>( StringComparer.Ordinal );
		if ( overrides is null ) return entries;

		foreach ( var entry in overrides.Objects( list ) )
			if ( entry.String( "n" ) is { } name ) entries.TryAdd( name, read( entry ) );

		return entries;
	}

	/// <summary>
	/// Levels are stored as [high, low]; returned as ( low, high ).
	/// </summary>
	static Vector2 Range( RedObject entry ) => Floats( entry ) is { Length: >= 2 } v ? new Vector2( v[1], v[0] ) : new Vector2( 0, 1 );

	static float[] Floats( RedObject entry ) => entry.Array( "v" ).Select( v => v switch
	{
		float f => f,
		double d => (float)d,
		_ => 0f,
	} ).ToArray();

	static float Positive( float value ) => value > 0 ? value : 1;
}

/// <summary>
/// The coverage slices of a multilayer mask, uploaded on first use and shared by every material using the same
/// mask and setup. The pixels are dropped once uploaded.
/// </summary>
internal sealed class MultilayerMaskTexture
{
	readonly object _lock = new();
	readonly string _name;
	readonly int _width;
	readonly int _height;
	readonly int _slices;
	byte[][] _pixels;
	Texture _texture;

	public MultilayerMaskTexture( string name, int width, int height, byte[][] slices )
	{
		_name = name;
		_width = width;
		_height = height;
		_slices = slices.Length;
		_pixels = slices;
	}

	/// <summary>
	/// Main thread.
	/// </summary>
	public Texture Texture
	{
		get
		{
			lock ( _lock )
			{
				if ( _texture is null && _pixels is not null )
				{
					var mips = MipCount( _width, _height );
					_texture = Sandbox.Texture.CreateArray( _width, _height, _slices, ImageFormat.I8 )
						.WithName( _name ).WithMips( mips ).WithStaticUsage().WithData( WithMips( _pixels, _width, _height, mips ) ).Finish();
					_pixels = null;
				}

				return _texture;
			}
		}
	}

	static int MipCount( int width, int height )
	{
		var mips = 1;
		while ( (width >> mips) > 0 || (height >> mips) > 0 ) mips++;
		return mips;
	}

	/// <summary>
	/// Box-filtered mip chains in the engine's array layout: smallest mip first, each mip holding every slice.
	/// </summary>
	static byte[] WithMips( byte[][] slices, int width, int height, int mipCount )
	{
		var chains = slices.Select( slice => MipChain( slice, width, height, mipCount ) ).ToArray();
		var data = new List<byte>();
		for ( var mip = mipCount - 1; mip >= 0; mip-- )
			foreach ( var chain in chains ) data.AddRange( chain[mip] );

		return data.ToArray();
	}

	static byte[][] MipChain( byte[] image, int width, int height, int mipCount )
	{
		var chain = new byte[mipCount][];
		chain[0] = image;

		for ( var mip = 1; mip < mipCount; mip++ )
		{
			var sourceWidth = Math.Max( 1, width >> (mip - 1) );
			var sourceHeight = Math.Max( 1, height >> (mip - 1) );
			var mipWidth = Math.Max( 1, width >> mip );
			var mipHeight = Math.Max( 1, height >> mip );
			var source = chain[mip - 1];
			var target = new byte[mipWidth * mipHeight];

			for ( var y = 0; y < mipHeight; y++ )
			{
				var y0 = Math.Min( y * 2, sourceHeight - 1 );
				var y1 = Math.Min( y * 2 + 1, sourceHeight - 1 );
				for ( var x = 0; x < mipWidth; x++ )
				{
					var x0 = Math.Min( x * 2, sourceWidth - 1 );
					var x1 = Math.Min( x * 2 + 1, sourceWidth - 1 );
					var sum = source[y0 * sourceWidth + x0] + source[y0 * sourceWidth + x1] + source[y1 * sourceWidth + x0] + source[y1 * sourceWidth + x1];
					target[y * mipWidth + x] = (byte)((sum + 2) / 4);
				}
			}

			chain[mip] = target;
		}

		return chain;
	}
}
