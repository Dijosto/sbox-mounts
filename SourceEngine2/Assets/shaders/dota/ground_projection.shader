import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), Translucent, TwoSided, NoDepthTest, NoDepthWrite,
	Blend( BlendMode.Alpha ), ShaderFlag( "translucent" ), ShaderFlag( "DoNotCastShadows" )]
public struct GroundProjection : ISurface
{
	[Srgb] Texture2D Color;
	[Feature, Range( 0, 2 )] int Falloff;
	[Attribute( "FalloffCenter" )] float FalloffCenter;
	float FalloffRange;
	float FalloffFinal;
	[Feature] bool Sloped;
	float SolidRange;
	float AlphaRange;
	[Feature, Blend( BlendMode.Additive )] bool AdditiveBlending;
	[Feature, ParameterKey( "Mod_2X" ), Blend( BlendMode.Mod2x )] bool Mod2x;
	[Attribute( "ProjectionCenter" )] float3 Center;
	[Attribute( "ProjectionSize" )] float3 Size;
	[Attribute( "ProjectionAxis" )] float3 Axis = float3( 1, 0, 0 );
	[Attribute( "FlipHorizontal" )] bool FlipHorizontal;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o ) {}

	public float3 ShadeLayers<L : ILayerLighting>( SurfaceInput i, L lighting, inout SurfaceOutput o )
	{
		if ( i.FrontFace || any( Size <= 0 ) ) discard;
		float3 receiver = lighting.ScenePosition( i.ScreenPosition.xy ) - Center;
		float3 local = float3( dot( receiver, Axis ), dot( receiver, float3( -Axis.y, Axis.x, 0 ) ), receiver.z ) / Size;
		if ( any( abs( local ) > 0.5 ) ) discard;
		float2 uv = 0.5 + local.xy * float2( FlipHorizontal ? -1 : 1, -1 );
		float3 receiverDx = lighting.ScenePosition( i.ScreenPosition.xy + float2( 1, 0 ) ) - Center - receiver;
		float3 receiverDy = lighting.ScenePosition( i.ScreenPosition.xy + float2( 0, 1 ) ) - Center - receiver;
		float2x3 basis = float2x3( Axis * (FlipHorizontal ? -1 : 1) / Size.x, float3( Axis.y, -Axis.x, 0 ) / Size.y );
		float4 color = i.SampleGrad( Color, uv, mul( basis, receiverDx ), mul( basis, receiverDy ) );
		if ( Falloff != 0 )
		{
			float delta = FalloffCenter - color.a;
			if ( Falloff == 1 ) delta = abs( delta );
			if ( delta > FalloffRange ) discard;
			if ( delta > 0 ) color.a *= lerp( 1, FalloffFinal, delta / FalloffRange );
		}
		color *= i.VertexTint;
		if ( Sloped )
		{
			float3 normal = cross( receiverDy, receiverDx );
			float up = normal.z * rsqrt( max( dot( normal, normal ), 1e-20 ) );
			color.a *= SolidRange == AlphaRange ? float( up > AlphaRange ) : saturate( (up - AlphaRange) / (SolidRange - AlphaRange) );
		}
		o.Opacity = color.a;
		return Mod2x ? lerp( 0.5, color.rgb, color.a ) : color.rgb;
	}
};
