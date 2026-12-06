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
		if ( Operators( root, "m_Children" ).Length != 0 || Operators( root, "m_ForceGenerators" ).Length != 0
			|| Operators( root, "m_Constraints" ).Length != 0 || Operators( root, "m_PreEmissionOperators" ).Length != 0 ) return null;

		ParticleFloat alpha = 1;
		ParticleFloat diameter = 2 * Number( root, "m_flConstantRadius", 1 );
		foreach ( var op in Operators( root, "m_Initializers" ) )
		{
			if ( op is not Dictionary<string, object> entry ) return null;
			switch ( entry.GetValueOrDefault( "_class" ) )
			{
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
		var builder = new PrefabBuilder().WithName( path );
		using ( builder.Scope() )
		{
			var go = new GameObject( true, path[(path.LastIndexOf( '/' ) + 1)..] );
			var effect = go.AddComponent<ParticleEffect>();
			effect.MaxParticles = (int)Number( root, "m_nMaxParticles", 1000 );
			effect.Lifetime = decay ? Number( root, "m_flConstantLifespan", 1 ) : float.MaxValue;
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
		}
		return builder.Create();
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
