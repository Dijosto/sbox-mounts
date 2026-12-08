import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), Translucent, TwoSided, NoDepthTest, NoDepthWrite, Blend( BlendMode.Premultiplied ),
	ShaderFlag( "translucent" ), ShaderFlag( "DoNotCastShadows" ), ShaderFlag( "bWantsFBCopyTexture" )]
public struct LiquidProjector : ISurface
{
	[Srgb] Texture2D Color;
	Texture2D Normal;
	[Engine( EngineResource.FrameBufferCopy )] Texture2D Background;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState ScreenSampler;
	[Attribute( "ProjectionCenter" )] float3 Center;
	[Attribute( "ProjectionSize" )] float3 Size = 1;
	[Attribute( "ProjectionAxis" )] float3 Axis = float3( 1, 0, 0 );

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o ) {}

	float3 Decode( float2 rg, float side )
	{
		float2 xy = float2( rg.x + rg.y - 256.0 / 255.0, rg.y - rg.x );
		return normalize( float3( xy, (1 - abs( xy.x ) - abs( xy.y )) * side ) );
	}

	public float3 ShadeLayers<L : ILayerLighting>( SurfaceInput i, L lighting, inout SurfaceOutput o )
	{
		// Shade the far side of the box once, including when the camera is inside.
		if ( i.FrontFace ) discard;
		float3 p = lighting.ScenePosition( i.ScreenPosition.xy );
		float3x3 basis = float3x3( Axis, float3( Axis.y, -Axis.x, 0 ), float3( 0, 0, 1 ) );
		float3 uv = 0.5 + mul( basis, p - Center ) / Size;
		float3 edge = min( uv, 1 - uv );
		float coverage = saturate( 8 * min( edge.x, min( edge.y, edge.z ) ) );
		if ( coverage <= 0 ) discard;

		float2 pixel = i.ScreenPosition.xy;
		float3 left = p - lighting.ScenePosition( pixel - float2( 3, 0 ) );
		float3 right = lighting.ScenePosition( pixel + float2( 3, 0 ) ) - p;
		float3 above = p - lighting.ScenePosition( pixel - float2( 0, 3 ) );
		float3 below = lighting.ScenePosition( pixel + float2( 0, 3 ) ) - p;
		// Inverse squared distances favor neighbours on the same receiver at depth discontinuities.
		float4 w = rcp( max( float4( dot( left, left ), dot( right, right ), dot( above, above ), dot( below, below ) ), 1e-8 ) );
		float2 wx = w.xy / (w.x + w.y), wy = w.zw / (w.z + w.w);
		float3 n = normalize( wy.x * (wx.x * normalize( cross( above, left ) ) + wx.y * normalize( cross( above, right ) ))
			+ wy.y * (wx.x * normalize( cross( below, left ) ) + wx.y * normalize( cross( below, right ) )) );
		float3 local = mul( basis, n );
		float3 weight = local * local;
		float3 dx = 0.5 * mul( basis, wx.x * left + wx.y * right ) / Size;
		float3 dy = 0.5 * mul( basis, wy.x * above + wy.y * below ) / Size;
		float4 color = weight.x * i.SampleGrad( Color, uv.zy, dx.zy, dy.zy )
			+ weight.y * i.SampleGrad( Color, uv.xz, dx.xz, dy.xz ) + weight.z * i.SampleGrad( Color, uv.xy, dx.xy, dy.xy );
		float alpha = coverage * color.a * i.VertexTint.a;
		clip( alpha - 1.0 / 255.0 );

		float3 nx = i.SampleGrad( Normal, uv.zy, dx.zy, dy.zy ).rgb;
		float3 ny = i.SampleGrad( Normal, uv.xz, dx.xz, dy.xz ).rgb;
		float3 nz = i.SampleGrad( Normal, uv.xy, dx.xy, dy.xy ).rgb;
		float3 mapped = weight.x * Decode( nx.rg, sign( local.x ) ).zyx
			+ weight.y * Decode( ny.rg, sign( local.y ) ).xzy + weight.z * Decode( nz.rg, sign( local.z ) );
		o.Normal = normalize( mul( mapped, basis ) );
		o.Roughness = dot( weight, float3( nx.b, ny.b, nz.b ) );
		LightLayer liquid = {};
		liquid.Normal = o.Normal;
		liquid.DiffuseNormal = n;
		liquid.Roughness = o.Roughness.xx;
		liquid.SpecularColor = 0.04;
		liquid.Offset = p + o.Normal - i.Position;
		LayerLight light = lighting.Light( liquid );

		float3 transmission = lerp( 1.0, color.rgb * i.VertexTint.rgb, alpha );
		float common = min( transmission.x, min( transmission.y, transmission.z ) );
		o.Opacity = 1 - common;
		float3 result = alpha * (light.Specular + light.IndirectSpecular);
		if ( any( transmission > common ) )
			result += Background.SampleLevel( ScreenSampler, i.ScreenUv * i.FrameBufferUvScale, 0 ).rgb * (transmission - common);
		return result;
	}
}
