HEADER
{
	Description = "Unreal Engine 2 framebuffer blending";
}

MODES
{
	Forward();
	Depth( S_MODE_DEPTH );
}

FEATURES
{
	#include "vr_common_features.fxc"
	Feature( F_UE2_BLEND, 0..7( 0="Overwrite", 1="Modulate", 2="Alpha", 3="Alpha Modulate", 4="Translucent", 5="Darken", 6="Brighten", 7="Invisible" ), "Blending" );
	Feature( F_TRANSLUCENT, 0..1, "Blending" );
	Feature( F_UE2_COMBINER, 0..7( 0="Off", 1="Two layers", 2="Separate mask", 3="Texture stages", 4="Single layer", 5="Moving layer", 6="Detail", 7="Masked overlay" ), "Material Inputs" );
	Feature( F_UE2_UV_MOTION, 0..2( 0="Off", 1="Rotate", 2="Oscillate" ), "Material Inputs" );
	Feature( F_UE2_OPACITY, 0..1, "Material Inputs" );
	Feature( F_UE2_ILLUMINATION, 0..3( 0="Lit", 1="Unlit", 2="Diffuse alpha", 3="Separate mask" ), "Material Inputs" );
	Feature( F_UE2_ANIMATED, 0..1, "Material Inputs" );
	Feature( F_UE2_ADDRESS, 0..3( 0="Wrap", 1="Clamp U", 2="Clamp V", 3="Clamp UV" ), "Material Inputs" );
	Feature( F_UE2_WRITE_DEPTH, 0..1, "Depth" );
}

COMMON
{
	StaticCombo( S_UE2_COMBINER, F_UE2_COMBINER, Sys( ALL ) );
	StaticCombo( S_UE2_OPACITY, F_UE2_OPACITY, Sys( ALL ) );
	#define MATERIAL_CONTROLLED_BACKFACES 1
	#define ENABLE_NORMAL_MAPS
	#define S_SPECULAR 1
	#define S_SPECULAR_CUBE_MAP 1
	StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
	#define S_ALPHA_TEST 0
	#define S_UV2_DEFAULT_FOR_AO 0
	#include "system.fxc"
	#include "vr_common.fxc"
}

struct VS_INPUT {
	#include "vr_shared_standard_vs_input.fxc"
	float4 vMeshColor : COLOR0 < Semantic( Color ); >;
};
struct PS_INPUT {
	float2 vIlluminationUV : TEXCOORD19;
	#include "vr_shared_standard_ps_input.fxc"
	float4 vCombinerColor : TEXCOORD14;
	#if S_UE2_COMBINER == 5 || S_UE2_COMBINER == 7
		float2 vSecondLayerUV : TEXCOORD16;
	#endif
	#if S_UE2_OPACITY
		float2 vOpacityUV : TEXCOORD15;
	#endif
};

VS
{
	#include "vr_shared_standard_vs_code.fxc"

	#include "ue2/opacity.fxc"

	#include "ue2/uv_motion.fxc"

	#if S_UE2_COMBINER == 5 || S_UE2_COMBINER == 7
		bool g_bMoveSecondLayer < Default( 0 ); >;
		#if S_UE2_UV_MOTION == 1
			bool g_bSecondRotation < Default( 0 ); >;
			float4 g_vSecondRotation < Default4( 0, 0, 0, 0 ); >;
			float2 g_vSecondPivot < Default2( 0, 0 ); >;
			float4 g_vSecondInput < Default4( 1, 1, 0, 0 ); >;
			float2 g_vSecondScroll < Default2( 0, 0 ); >;
		#endif
	#endif

	float4 g_vOuterRotation < Default4( 0, 0, 0, 0 ); >;
	float2 g_vOuterPivot < Default2( 0, 0 ); >;

	PS_INPUT MainVs( VS_INPUT i )
	{
		float2 opacityUV;
		float2 uv = i.vTexCoord;
		if ( any( g_vOuterRotation.xyz != 0 ) )
			uv = RotateUV( uv, g_vOuterRotation, g_vOuterPivot );
		MaterialUVs( uv, i.vTexCoord, opacityUV );
		#if S_UE2_COMBINER == 5 || S_UE2_COMBINER == 7
			float2 secondUV = g_bMoveSecondLayer ? i.vTexCoord : uv;
			if ( g_bMoveSecondLayer ) i.vTexCoord = uv;
			#if S_UE2_UV_MOTION == 1
				if ( g_bSecondRotation )
					secondUV = RotateUV( uv * g_vSecondInput.xy + g_vSecondInput.zw + g_flTime * g_vSecondScroll, g_vSecondRotation, g_vSecondPivot );
			#endif
		#endif
		#if S_UE2_UV_MOTION
			float2 lightUV = i.vTexCoord;
			if ( g_bMoveIllumination ) i.vTexCoord = uv;
		#endif
		PS_INPUT o = VS_SharedStandardProcessing( i );
		o.vIlluminationUV = o.vTextureCoords.xy;
		#if S_UE2_UV_MOTION
			if ( g_bMoveIllumination ) o.vIlluminationUV = lightUV;
		#endif
		o.vCombinerColor = i.vMeshColor;
		#if S_UE2_COMBINER == 5 || S_UE2_COMBINER == 7
			o.vSecondLayerUV = secondUV;
		#endif
		#if S_UE2_OPACITY
			o.vOpacityUV = OpacityUV( opacityUV );
		#endif
		return VS_CommonProcessing_Post( o );
	}
}

PS
{
	#include "ue2/blendstate.fxc"

	#define COLOR_SAMPLER_DEFINED
	Texture2D g_tColor < Channel( RGBA, Box( TextureColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
	StaticCombo( S_UE2_ADDRESS, F_UE2_ADDRESS, Sys( ALL ) );
	#include "common_samplers.fxc"
	#if S_UE2_ADDRESS
		#if S_UE2_ADDRESS == 1
			SamplerState g_sBitmap < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( CLAMP ); AddressV( WRAP ); >;
		#elif S_UE2_ADDRESS == 2
			SamplerState g_sBitmap < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( WRAP ); AddressV( CLAMP ); >;
		#else
			SamplerState g_sBitmap < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( CLAMP ); AddressV( CLAMP ); >;
		#endif
	#endif
	#include "vr_shared_standard_ps_code.fxc"

	StaticCombo( S_UE2_ILLUMINATION, F_UE2_ILLUMINATION, Sys( ALL ) );
	#if S_UE2_ILLUMINATION
		#include "ue2/illumination.fxc"
	#endif
	#if S_UE2_COMBINER == 2 || S_UE2_COMBINER == 7
		#include "ue2/layer_mask.fxc"
	#endif
	#if S_UE2_COMBINER == 6
		#include "ue2/detail.fxc"
	#elif S_UE2_COMBINER
		#include "ue2/combine_stage.fxc"
		#include "ue2/combiner.fxc"
	#endif
	StaticCombo( S_UE2_ANIMATED, F_UE2_ANIMATED, Sys( ALL ) );
	#if S_UE2_ANIMATED
		#include "ue2/frames.fxc"
		#if !S_UE2_ADDRESS
			#define g_sBitmap g_sAniso
		#endif
	#endif
	#if S_UE2_ILLUMINATION == 3
		CreateInputTexture2D( IlluminationMask, Linear, 8, "", "_illumination", "Self-illumination", Default4( 1, 1, 1, 1 ) );
		Texture2D g_tIlluminationMask < Channel( RGBA, Box( IlluminationMask ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	#endif
	#include "ue2/opacity.fxc"
	bool g_bVertexOpacity < Default( 0 ); >;
	float g_flAlphaRef < Default( -1.0 ); >;

	PS_OUTPUT MainPs( PS_INPUT i )
	{
		#if S_UE2_COMBINER == 6
			float4 combined = ApplyDetail( Tex2DS( g_tColor, g_sAniso, i.vTextureCoords.xy ), i.vTextureCoords.xy );
		#elif S_UE2_COMBINER
			#if S_UE2_COMBINER == 5 || S_UE2_COMBINER == 7
				float2 secondUV = i.vSecondLayerUV;
			#else
				float2 secondUV = i.vTextureCoords.xy;
			#endif
			float4 combined = CombineLayers( i.vTextureCoords.xy, secondUV, i.vCombinerColor );
		#elif S_UE2_ANIMATED
			float4 combined = SampleFrame( g_sBitmap, i.vTextureCoords.xy );
		#elif S_UE2_ADDRESS
			float4 combined = Tex2DS( g_tColor, g_sBitmap, i.vTextureCoords.xy );
		#else
			float4 combined = Tex2DS( g_tColor, g_sAniso, i.vTextureCoords.xy );
		#endif
		FinalCombinerInput_t surface = PS_CommonProcessing( i );
		#if S_TRANSLUCENT
			surface.flOpacity *= g_flOpacityScale;
		#endif
		surface = CalculateDiffuseAndSpecularFromAlbedoAndMetalness( surface, combined.rgb * i.vVertexColor.rgb, 0 );
		#if S_UE2_OPACITY
			surface.flOpacity *= SampleOpacity( i.vOpacityUV );
		#else
			surface.flOpacity *= g_bVertexOpacity ? i.vCombinerColor.a : combined.a;
		#endif
		#if S_UE2_ILLUMINATION
			#if S_UE2_ILLUMINATION == 3
				float glow = Tex2DS( g_tIlluminationMask, g_sAniso, i.vTextureCoords.xy ).a;
			#elif S_UE2_ILLUMINATION == 2
				float glow = combined.a;
			#else
				float glow = 1.0;
			#endif
			surface.vEmissive = IlluminationColorAt( i.vIlluminationUV, combined.rgb ) * glow;
			surface.vDiffuseColor *= 1.0 - glow;
			surface.vSpecularColor *= 1.0 - glow;
		#endif
		if ( surface.flOpacity <= g_flAlphaRef ) discard;
		return PS_FinalCombiner( surface );
	}
}
