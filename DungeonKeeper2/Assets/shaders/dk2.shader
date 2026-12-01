
HEADER
{
	Description = "Dungeon Keeper 2 surface";
}

FEATURES
{
	#include "common/features.hlsl"

	Feature( F_FULLBRIGHT, 0..1, "Fullbright" );
	Feature( F_ADDITIVE, 0..1, "Additive" );
	Feature( F_BLEND, 0..1, "Translucent" );
}

MODES
{
	Forward();
	Depth();
}

COMMON
{
	#include "common/shared.hlsl"

	#define CUSTOM_MATERIAL_INPUTS
}

struct VertexInput
{
	#include "common/vertexinput.hlsl"
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
};

VS
{
	#include "common/vertex.hlsl"

	PixelInput MainVs( VertexInput v )
	{
		PixelInput i = ProcessVertex( v );
		return FinalizeVertex( i );
	}
}

PS
{
	#include "common/pixel.hlsl"

	SamplerState g_sSampler0 < Filter( Anisotropic ); AddressU( WRAP ); AddressV( WRAP ); >;
	CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1.00, 1.00, 1.00, 1.00 ) );
	Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

	CreateInputTexture2D( Normal, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1.0, 1.0 ) );
	Texture2D g_tNormal < Channel( RG, Box( Normal ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

	StaticCombo( S_FULLBRIGHT, F_FULLBRIGHT, Sys( ALL ) );
	StaticCombo( S_ADDITIVE, F_ADDITIVE, Sys( ALL ) );
	StaticCombo( S_BLEND, F_BLEND, Sys( ALL ) );

	// Opacity of translucent surfaces, on top of the texture's own alpha.
	float g_flOpacity < Attribute( "Opacity" ); Default( 1 ); >;

	#if S_ADDITIVE
		BoolAttribute( translucent, true );
		RenderState( BlendEnable, true );
		RenderState( SrcBlend, ONE );
		RenderState( DstBlend, ONE );
		RenderState( BlendOp, ADD );
		RenderState( DepthWriteEnable, false );
	#elif S_BLEND
		BoolAttribute( translucent, true );
		RenderState( BlendEnable, true );
		RenderState( SrcBlend, SRC_ALPHA );
		RenderState( DstBlend, INV_SRC_ALPHA );
		RenderState( DepthWriteEnable, false );
	#endif

	// Keep the pixel shader in depth and shadow passes so masked textures clip there too.
	BoolAttribute( alphatest, true );

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		Material m = Material::From( i );

		float4 color = Tex2DS( g_tColor, g_sSampler0, i.vTextureCoords.xy );

		#if S_ADDITIVE
			// Additive textures are drawn on black, their alpha says nothing about coverage.
			color.rgb *= color.a;
		#elif S_BLEND
			clip( color.a - 0.02 );
		#else
			clip( color.a - 0.5 );
		#endif

		m.Albedo = color.rgb;

		// Normal map (RG channels, standard tangent space)
		float4 ntex = Tex2DS( g_tNormal, g_sSampler0, i.vTextureCoords.xy );
		float3 normalTs = float3( ntex.rg * 2.0 - 1.0, 0 );
		normalTs.z = sqrt( saturate( 1.0 - dot( normalTs.xy, normalTs.xy ) ) );
		m.Normal = TransformNormal( normalTs, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );

		m.TextureCoords = i.vTextureCoords.xy;
		m.Roughness = S_FULLBRIGHT ? 0.35 : 0.82;
		m.Metalness = 0;
		m.AmbientOcclusion = 1;
		m.TintMask = 1;
		m.Opacity = S_BLEND ? color.a * g_flOpacity : 1;
		m.Emission = 0;
		m.Transmission = 0;

		if ( S_FULLBRIGHT || S_ADDITIVE )
		{
			m.Emission = color.rgb * (S_FULLBRIGHT ? 0.7 : 0.5);
			m.Albedo = color.rgb * (S_FULLBRIGHT ? 0.5 : 0.6);
		}

		return ShadingModelStandard::Shade( i, m );
}
