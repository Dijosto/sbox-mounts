import sbox.surface.v1;
#include "sbox/instancing.slangh"
#include "sbox/vertex_decompress.slangh"
#include "sbox/utils/normal_transform.slangh"
#include "../cs2/surface_layers.slangh"

public struct PieceVertex
{
	public float3 Position : POSITION;
	public float4 Normal : NORMAL;
	public float4 Tangent : TANGENT;
	public float2 Uv : TEXCOORD0;
	public float2 PieceUv : TEXCOORD1;
}

public struct PieceUvs { public float2 Primary; }

[ShaderFlag( "AnimatesVertices" ), ShaderFlag( "NeedsLightProbe" ), ShaderFlagOf( "NoZPrepass", "DisableZPrepass" )]
public struct KeyframeAnimation : ISurface
{
	typealias VertexInput = PieceVertex;
	typealias Varyings = PieceUvs;
	[Attribute( "PositionKeyFrames" )] Texture2D PositionKeys;
	[Attribute( "RotationKeyFrames" )] Texture2D RotationKeys;
	[Attribute( "KeyFrameInvHeight" )] float InvHeight;
	[Attribute( "KeyFrame" )] float Frame;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState KeySampler;

	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	Texture2D TintMask;
	Texture2D Detail;
	Texture2D NormalDetail;
	Texture2D DetailMask;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool DisableZPrepass;
	[Feature] bool MetalnessTexture;
	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[Feature, ParameterKey( "DetailTexture" ), Range( 0, 4 )] int DetailMode;
	float Metalness;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	float2 DetailTexCoordScale = 1;
	float2 DetailTexCoordOffset;
	float DetailTexCoordRotation;
	float DetailBlendToFull;
	float DetailBlendFactor = 1;
	float DetailNormalStrength = 1;
	float ModelTintAmount = 1;
	[Color] float3 ColorTint = 1;
	float FadeExponent = 1;
	float AlphaTestReference = 0.5;
	float AmbientOcclusionDirectDiffuse;
	float AmbientOcclusionDirectSpecular;

	float3 Animate( float3 position, float column )
	{
		if ( InvHeight <= 0 ) return position;
		float3 pivot = PositionKeys.SampleLevel( KeySampler, float2( column, 0.5 * InvHeight ), 0 ).zxy;
		float displacementRow = max( 1.0, Frame );
		float3 displacement = PositionKeys.SampleLevel( KeySampler, float2( column, ( displacementRow + 0.5 ) * InvHeight ), 0 ).zxy;
		float4 a = RotationKeys.SampleLevel( KeySampler, float2( column, ( floor( Frame ) + 0.5 ) * InvHeight ), 0 ).zxyw;
		float4 b = RotationKeys.SampleLevel( KeySampler, float2( column, ( ceil( Frame ) + 0.5 ) * InvHeight ), 0 ).zxyw;
		float4 q = normalize( lerp( a, dot( a, b ) > 0 ? b : -b, frac( Frame ) ) );
		float3 local = position - pivot;
		return position + 2 * cross( q.xyz, cross( q.xyz, local ) + q.w * local ) + displacement * saturate( Frame );
	}

	public SurfaceVertex BuildVertex( VertexInput v, VertexStageInput stage, out Varyings values )
	{
		SurfaceVertex o = {};
		o.Position = mul( stage.ObjectToWorld, float4( Animate( v.Position, v.PieceUv.x ), 1 ) );
		float3 normal;
		float4 tangent;
		DecompressNormalTangent( v.Normal, v.Tangent, normal, tangent );
		float3x3 transform = (float3x3)stage.ObjectToWorld;
		float mirror;
		o.Normal = TransformNormalInverseTranspose( normal, transform, mirror );
		float3 worldTangent = mul( transform, tangent.xyz );
		o.TangentU = normalize( worldTangent - o.Normal * dot( worldTangent, o.Normal ) );
		o.TangentV = cross( o.Normal, o.TangentU ) * tangent.w * mirror;
		o.VertexTint = GetExtraPerInstanceShaderData( stage.Instance ).vTint;
		o.Uv = v.Uv;
		values.Primary = v.Uv * TexCoordScale + TexCoordOffset + TexCoordScrollSpeed * stage.Time;
		return o;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 uv = i.Varyings.Primary;
		float4 color = i.Sample( Color, uv );
		float3 tint = SrgbGammaToLinear( ColorTint ) * lerp( 1, i.VertexTint.rgb, ModelTintAmount );
		o.Albedo = color.rgb * lerp( 1, tint, UseTintMask ? i.Sample( TintMask, uv ).r : 1 );
		float3 packed = i.Sample( Normal, uv ).rgb;
		o.Normal = i.NormalFromHemiOctahedron( packed.rg );
		o.Roughness = packed.b;
		o.Metalness = MetalnessTexture ? color.a : Metalness;
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, uv ).r;
		o.AmbientOcclusionDirectDiffuse = AmbientOcclusionDirectDiffuse;
		o.AmbientOcclusionDirectSpecular = AmbientOcclusionDirectSpecular;
		if ( DetailMode != 0 )
		{
			float2 detailUv = DetailTextureUv( i.Uv, DetailTexCoordScale, DetailTexCoordRotation, DetailTexCoordOffset );
			float weight = max( i.Sample( DetailMask, uv ).r, DetailBlendToFull ) * DetailBlendFactor;
			if ( DetailMode == 1 ) o.Albedo *= lerp( 1, i.Sample( Detail, detailUv ).rgb * 1.9922, weight );
			if ( DetailMode == 2 || DetailMode == 4 ) o.Albedo = OverlayDetail( o.Albedo, i.Sample( Detail, detailUv ).rgb, weight );
			if ( DetailMode >= 3 ) o.Normal = BlendDetailNormal( o.Normal, i.Normal, i.NormalFromHemiOctahedron( i.Sample( NormalDetail, detailUv ).rg ), weight * DetailNormalStrength );
		}
		o.Opacity = pow( i.VertexTint.a, FadeExponent ) * ( AlphaTest ? color.a : 1 );
		o.AlphaTestReference = AlphaTestReference;
		o.OpacityUvScale = TexCoordScale;
	}
}
