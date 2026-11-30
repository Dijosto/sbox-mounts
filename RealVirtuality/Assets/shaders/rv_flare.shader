HEADER
{
	Description = "Real Virtuality additive screen-space sun corona and lens flare quad";
}

FEATURES
{
}

MODES
{
	Default();
	Forward();
}

COMMON
{
	#include "common/shared.hlsl"
}

struct VertexInput
{
	float3 vPositionOs : POSITION < Semantic( PosXyz ); >;
	float4 vColor : COLOR0 < Semantic( Color ); >;
	float2 vTexCoord : TEXCOORD0 < Semantic( LowPrecisionUv ); >;
};

struct PixelInput
{
	float4 vPositionPs : SV_Position;
	float4 vColor : TEXCOORD0;
	float2 vTexCoord : TEXCOORD1;
};

VS
{
	PixelInput MainVs( VertexInput i )
	{
		PixelInput o;
		// Graphics.DrawQuad submits quad corners in screen pixel coordinates (0..ViewportSize).
		float2 ndc = (i.vPositionOs.xy - g_vViewportOffset) * g_vInvViewportSize;
		o.vPositionPs = float4( ndc.x * 2.0 - 1.0, 1.0 - ndc.y * 2.0, 0.0, 1.0 );
		o.vColor = i.vColor;
		o.vTexCoord = i.vTexCoord;
		return o;
	}
}

PS
{
	RenderState( CullMode, NONE );
	RenderState( DepthEnable, false );
	RenderState( DepthWriteEnable, false );
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, ONE );

	SamplerState FlareSampler < Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;
	CreateInputTexture2D( Color, Srgb, 8, "", "", "Flare", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
	float g_flProcedural < Default( 0 ); >;

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 centered = i.vTexCoord * 2.0 - 1.0;
		float r = length( centered );
		// Soft radial window guarantees zero hard quad edges even if a source texture has non-zero borders.
		float edge = smoothstep( 1.0, 0.65, r );

		float3 rgb;
		if ( g_flProcedural > 1.5 )
		{
			// Procedural optical ghost ring fallback.
			float ring = smoothstep( 0.85, 0.55, r ) * (0.35 + 0.65 * smoothstep( 0.35, 0.72, r ));
			rgb = i.vColor.rgb * (ring * edge * i.vColor.a);
		}
		else if ( g_flProcedural > 0.5 )
		{
			// Procedural solar corona + subtle 6-ray diffraction starburst fallback.
			float core = exp( -r * 4.5 ) + 0.25 * exp( -r * 1.8 );
			float angle = atan2( centered.y, centered.x );
			float rays = pow( abs( cos( angle * 3.0 ) ), 10.0 ) * exp( -r * 2.6 ) * 0.45;
			rgb = i.vColor.rgb * ((core + rays) * edge * i.vColor.a);
		}
		else
		{
			float4 tex = g_tColor.Sample( FlareSampler, i.vTexCoord );
			rgb = tex.rgb * tex.a * edge * i.vColor.rgb * i.vColor.a;
		}

		return float4( max( rgb, 0.0 ), 1.0 );
	}
}
