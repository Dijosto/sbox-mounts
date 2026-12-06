using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SourceEngine2;

internal static class ParticlePrefab
{
	public static PrefabFile Create( string ident, string path, Dictionary<string, object> root )
	{
		if ( root?.GetValueOrDefault( "_class" ) as string != "CParticleSystemDefinition" ) return null;

		var renderers = Operators( root, "m_Renderers" );
		var children = Operators( root, "m_Children" );
		if ( renderers.Length == 0 && children.Length > 0 && Operators( root, "m_Emitters" ).Length == 0
			&& Operators( root, "m_Initializers" ).Length == 0 && Operators( root, "m_Operators" ).Length == 0
			&& Operators( root, "m_PreEmissionOperators" ).Length == 0 && Operators( root, "m_ForceGenerators" ).Length == 0
			&& Operators( root, "m_Constraints" ).Length == 0 )
			return Build( ident, path, children, null );

		if ( renderers is not [Dictionary<string, object> renderer] || renderer.GetValueOrDefault( "_class" ) as string != "C_OP_RenderSprites"
			|| renderer.GetValueOrDefault( "m_bOnlyRenderInEffectsWaterPass" ) is true
			|| SpriteTexture( renderer ) is not { } texture ) return null;

		bool additive = renderer.GetValueOrDefault( "m_bAdditive" ) is true;
		switch ( renderer.GetValueOrDefault( "m_nOutputBlendMode" ) )
		{
			case "PARTICLE_OUTPUT_BLEND_MODE_ADD": additive = true; break;
			case "PARTICLE_OUTPUT_BLEND_MODE_ALPHA": additive = false; break;
			case null: break;
			default: return null;
		}

		var emitters = Operators( root, "m_Emitters" );
		if ( emitters is not [Dictionary<string, object> emitter] ) return null;
		bool instantaneous = emitter.GetValueOrDefault( "_class" ) as string == "C_OP_InstantaneousEmitter";
		if ( !instantaneous && emitter.GetValueOrDefault( "_class" ) as string != "C_OP_ContinuousEmitter" ) return null;
		string amountField = instantaneous ? "m_nParticlesToEmit" : "m_flEmitRate";
		if ( instantaneous && emitter.Keys.Any( key => key != "_class" && key != amountField ) ) return null;
		var amount = emitter.GetValueOrDefault( amountField );
		if ( amount is Dictionary<string, object> input )
		{
			if ( input.GetValueOrDefault( "m_nType" ) as string != "PF_TYPE_LITERAL" ) return null;
			amount = input.GetValueOrDefault( "m_flLiteralValue" );
		}
		float emission = Convert.ToSingle( amount ?? 100 );

		bool decay = false;
		foreach ( var op in Operators( root, "m_Operators" ) )
		{
			if ( op is not Dictionary<string, object> entry || entry.GetValueOrDefault( "_class" ) as string != "C_OP_Decay" ) return null;
			decay = true;
		}
		if ( Operators( root, "m_ForceGenerators" ).Length != 0
			|| Operators( root, "m_Constraints" ).Length != 0 || Operators( root, "m_PreEmissionOperators" ).Length != 0 ) return null;

		ParticleFloat alpha = 1;
		ParticleFloat diameter = 2 * Number( root, "m_flConstantRadius", 1 );
		ParticleFloat lifetime = Number( root, "m_flConstantLifespan", 1 );
		ParticleFloat? roll = null;
		foreach ( var op in Operators( root, "m_Initializers" ) )
		{
			if ( op is not Dictionary<string, object> entry ) return null;
			switch ( entry.GetValueOrDefault( "_class" ) )
			{
				case "C_INIT_InitFloat" when entry.Keys.All( key => key is "_class" or "m_InputValue" or "m_nOutputField" ):
					if ( entry.GetValueOrDefault( "m_InputValue" ) is not Dictionary<string, object> scalar
						|| !TryRange( scalar, out var min, out var max ) ) return null;
					switch ( Convert.ToInt32( entry.GetValueOrDefault( "m_nOutputField" ) ?? 3 ) )
					{
						case 1: lifetime = new( min, max ); break;
						case 3: diameter = new( 2 * min, 2 * max ); break;
						case 4: roll = new ParticleFloat( min, max ); break;
						case 7: alpha = new( min, max ); break;
						default: return null;
					}
					break;
				case "C_INIT_RandomAlpha":
					alpha = new( Number( entry, "m_nAlphaMin", 0 ) / 255, Number( entry, "m_nAlphaMax", 255 ) / 255 );
					break;
				case "C_INIT_RandomRadius" when entry.Keys.All( key => key is "_class" or "m_flRadiusMin" or "m_flRadiusMax" ):
					diameter = new( 2 * Number( entry, "m_flRadiusMin", 1 ), 2 * Number( entry, "m_flRadiusMax", 1 ) );
					break;
				case "C_INIT_CreateWithinSphere" when entry.Count == 1:
				case "C_INIT_CreateWithinBox" when entry.Count == 1:
					break;
				default:
					return null;
			}
		}

		var sprite = GameResource.Load<Sprite>( $"mount://{ident}/{texture}/static.sprite" );
		if ( sprite is null ) return null;
		return Build( ident, path, children, go =>
		{
			var effect = go.AddComponent<ParticleEffect>();
			effect.MaxParticles = (int)Number( root, "m_nMaxParticles", 1000 );
			effect.Lifetime = decay ? lifetime : float.MaxValue;
			if ( roll.HasValue )
			{
				effect.ApplyRotation = true;
				effect.InitialRoll = roll.Value;
			}
			effect.ApplyAlpha = effect.ApplyColor = effect.ApplyShape = true;
			var color = root.GetValueOrDefault( "m_ConstantColor" ) as Array;
			if ( color is { Length: 4 } )
				effect.Tint = new Color( Convert.ToSingle( color.GetValue( 0 ) ) / 255, Convert.ToSingle( color.GetValue( 1 ) ) / 255, Convert.ToSingle( color.GetValue( 2 ) ) / 255, Convert.ToSingle( color.GetValue( 3 ) ) / 255 );
			effect.Alpha = alpha;
			effect.Brightness = Number( renderer, "m_flOverbrightFactor", 1 );
			effect.InitialScale = diameter;
			var box = go.AddComponent<ParticleBoxEmitter>();
			box.Size = Vector3.Zero;
			box.Loop = false;
			box.Duration = instantaneous ? 0 : float.MaxValue;
			box.Burst = Number( root, "m_nInitialParticles", 0 ) + (instantaneous ? emission : 0);
			box.Rate = instantaneous ? 0 : emission;
			var draw = go.AddComponent<ParticleSpriteRenderer>();
			draw.Sprite = sprite;
			draw.Additive = additive;
		} );
	}

	[ThreadStatic] static HashSet<string> loadingParents;

	static PrefabFile Build( string ident, string path, object[] children, Action<GameObject> configure )
	{
		PrefabFile[] prefabs = [];
		if ( children.Length > 0 )
		{
			loadingParents ??= new( StringComparer.OrdinalIgnoreCase );
			if ( !loadingParents.Add( path ) ) return null;
			try
			{
				prefabs = new PrefabFile[children.Length];
				for ( int i = 0; i < children.Length; i++ )
				{
					if ( children[i] is not Dictionary<string, object> { Count: 1 } child
						|| child.GetValueOrDefault( "m_ChildRef" ) is not string reference ) return null;
					var childPath = $"mount://{ident}/{reference}.prefab";
					if ( loadingParents.Contains( childPath ) || PrefabFile.Load( childPath ) is not { } prefab ) return null;
					prefabs[i] = prefab;
				}
			}
			finally
			{
				loadingParents.Remove( path );
			}
		}

		var builder = new PrefabBuilder().WithName( path );
		using ( builder.Scope() )
		{
			var root = new GameObject( false, path[(path.LastIndexOf( '/' ) + 1)..] );
			configure?.Invoke( root );
			foreach ( var prefab in prefabs )
				GameObject.Clone( prefab, Transform.Zero, root );
			root.Enabled = true;
		}
		return builder.Create();
	}

	static bool TryRange( Dictionary<string, object> input, out float min, out float max )
	{
		min = max = 0;
		if ( input.GetValueOrDefault( "m_nMapType" ) is not (null or "PF_MAP_TYPE_DIRECT") ) return false;
		switch ( input.GetValueOrDefault( "m_nType" ) )
		{
			case "PF_TYPE_LITERAL":
				min = max = Number( input, "m_flLiteralValue", 0 );
				return true;
			case "PF_TYPE_RANDOM_UNIFORM" when input.GetValueOrDefault( "m_nRandomMode" ) is null or "PF_RANDOM_MODE_CONSTANT":
				min = Number( input, "m_flRandomMin", 0 );
				max = Number( input, "m_flRandomMax", 1 );
				if ( input.GetValueOrDefault( "m_bHasRandomSignFlip" ) is true )
				{
					// A signed draw from [0, max] is uniform across [-max, max].
					if ( min != 0 || max < 0 ) return false;
					min = -max;
				}
				return true;
			default:
				return false;
		}
	}

	static string SpriteTexture( Dictionary<string, object> renderer )
	{
		if ( !renderer.TryGetValue( "m_vecTexturesInput", out var layers ) )
			return renderer.GetValueOrDefault( "m_hTexture" ) as string;

		if ( layers is not object[] { Length: 1 } inputs || inputs[0] is not Dictionary<string, object> layer
			|| layer.Keys.Any( key => key is not ("m_hTexture" or "m_nTextureBlendMode") )
			|| layer.GetValueOrDefault( "m_nTextureBlendMode" ) is not (null or "SPRITECARD_TEXTURE_BLEND_REPLACE") ) return null;

		return layer.GetValueOrDefault( "m_hTexture" ) as string;
	}

	static object[] Operators( Dictionary<string, object> root, string field ) => root.GetValueOrDefault( field ) as object[] ?? [];
	static float Number( Dictionary<string, object> root, string field, float fallback ) => Convert.ToSingle( root.GetValueOrDefault( field ) ?? fallback );
}
