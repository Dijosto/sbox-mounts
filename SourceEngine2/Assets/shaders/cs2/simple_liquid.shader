import sbox.surface.v1;
#include "color_adjustment.slangh"
#include "surface_layers.slangh"
#include "refraction.slangh"

public struct BottleVertex
{
	float2 Uv;
	float Height;
	float Orientation;
	float BackRadius;
	float3 LiquidTint;
}

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" )]
public struct SimpleLiquid : ISurface
{
	typealias Varyings = BottleVertex;
	[Srgb] Texture2D ColorA;
	Texture2D NormalA;
	[Srgb( false )] Texture2D LiquidMask;
	[Feature] bool NoLiquid;
	[Feature] bool UseTestValues;
	float3 TestGravityDir = float3( 0, 0, -1 );
	float2 TexCoordScale = 1;
	float2 TexCoordCenter = 0.5;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	float TexCoordRotation;

	float3 LiquidCenterOffset;
	float LiquidLevelHeight;
	float LiquidLevelHeightDelta = 0.3;
	float3 LiquidLevelDownwardsMinMidMax = float3( -20, 0, 20 );
	float3 LiquidLevelSidewardsMinMidMax = float3( -20, 0, 20 );
	float3 LiquidLevelUpwardsMinMidMax = float3( -20, 0, 20 );
	float LiquidSharpness = 30;
	float LiquidBackOffset = 6;
	float LiquidBackFade;
	float LiquidBackCylinderOrSphere;
	float SurfaceTension = 0.5;
	float WaterLineStrength = 0.5;
	float LiquidColorHueShift;
	[Color] float3 LiquidColor = float3( 0.6, 0.4, 0.1 );
	float LiquidBrightness = 1;
	float LiquidRoughness = 0.3;
	float BrightenEmptyArea = 3;
	float MaskMinimum;
	float MaskMaximum = 1;
	float FresnelGlassThickness = 0.4;
	float GlassRefraction = 1.03;
	float LiquidRefraction = 0.75;
	float CubeRefractTransparency = 0.5;
	float CubeRefractLiquidTransparency = 0.5;
	float CubeRefractBrightness = 1;
	float RefractRoughnessMultiplier = 1;

	float3 LiquidUp()
	{
		return UseTestValues ? -normalize( TestGravityDir ) : float3( 0, 0, 1 );
	}

	public void Vertex( inout WorldVertexInput v, inout Varyings b )
	{
		b.Uv = RotateTextureUv( v.Uv * TexCoordScale - TexCoordCenter, TexCoordRotation )
			+ TexCoordCenter + TexCoordOffset + v.Time * TexCoordScrollSpeed;
		if ( !NoLiquid )
			b.LiquidTint = AdjustHueSaturation( SrgbGammaToLinear( LiquidColor ), LiquidColorHueShift, 1 ) * LiquidBrightness;
		float3 up = LiquidUp();
		float3 bitangent = cross( v.ObjectNormal, v.ObjectTangent.xyz ) * v.ObjectTangent.w;
		float3 bottleUp = v.TangentU * v.ObjectTangent.z + v.TangentV * bitangent.z + v.Normal * v.ObjectNormal.z;
		b.Orientation = dot( bottleUp, up );
		float3 local = v.ObjectPosition - LiquidCenterOffset;
		float3 center = v.TangentU * dot( LiquidCenterOffset, v.ObjectTangent.xyz )
			+ v.TangentV * dot( LiquidCenterOffset, bitangent ) + v.Normal * dot( LiquidCenterOffset, v.ObjectNormal );
		b.Height = dot( v.Position - v.ObjectOrigin - center, up );
		b.BackRadius = length( float3( local.xy, local.z * LiquidBackCylinderOrSphere ) );
	}

	float Fill( SurfaceInput<Varyings> i, float mask, float grazing, float3 normal, inout float roughness, out float waterline )
	{
		float tilt = i.Varyings.Orientation;
		float3 levels = lerp( LiquidLevelDownwardsMinMidMax, LiquidLevelSidewardsMinMidMax, saturate( tilt + 1 ) );
		levels = lerp( levels, LiquidLevelUpwardsMinMidMax, saturate( tilt ) );
		float fill = LiquidLevelHeight * lerp( 1 - LiquidLevelHeightDelta, 1, i.VertexTint.r );
		float height = lerp( lerp( levels.x, levels.y, saturate( 2 * fill ) ), levels.z, saturate( 2 * fill - 1 ) );
		float3 up = LiquidUp();
		float viewUp = dot( i.View, up );
		float meniscus = (grazing * lerp( 0.25, 1, length( normal * up ) ) + 0.8 * pow( grazing, 5 )) * SurfaceTension;
		float tiltOffset = min( 0.3, saturate( 1 - abs( up.z ) ) ) * (grazing - 0.2) * 1.5;
		float distance = i.Varyings.Height - height - meniscus + 0.05 * abs( viewUp ) - tiltOffset;
		float sharpness = LiquidSharpness * mask * lerp( 1, 0.2, pow( roughness, 1.5 ) );
		float face = (1 - grazing) * (1 - grazing);
		waterline = (1 - saturate( abs( distance - 0.05 ) * face * sharpness )) * face * WaterLineStrength;
		float front = 1 - saturate( distance * sharpness * 0.25 );
		float depth = 1.5 * LiquidBackOffset * pow( saturate( viewUp ), 2 ) * (1 - grazing) * i.Varyings.BackRadius;
		float back = 1 - saturate( (distance - depth) * sharpness * 0.125 );
		// Only the visible liquid surface and the meniscus change the glass roughness.
		float surface = saturate( (back - front) * 2 );
		float rim = (1 - saturate( abs( distance - 0.09 ) * face * sharpness )) * face * WaterLineStrength;
		roughness = lerp( lerp( roughness, saturate( LiquidRoughness ), surface ), 0.75, rim * 2 );
		back *= 1 - saturate( distance / max( depth, 1e-5 ) ) * LiquidBackFade * 0.5;
		return mask * saturate( waterline + front + back );
	}

	float3 MaterialLayers( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( ColorA, i.Varyings.Uv );
		float3 packed = i.Sample( NormalA, i.Varyings.Uv ).rgb;
		float mask = saturate( (i.Sample( LiquidMask, i.Varyings.Uv ).r - MaskMinimum) / (MaskMaximum + 0.001) );
		o.Normal = i.NormalFromHemiOctahedron( packed.rg );
		float grazing = 1 - saturate( dot( i.View, o.Normal ) );
		float edge = saturate( 2 * (grazing - FresnelGlassThickness) );
		float waterline = 0;
		o.Roughness = packed.b;
		float fill = NoLiquid ? 0 : Fill( i, mask, grazing, o.Normal, o.Roughness, waterline );
		float3 tint = i.Varyings.LiquidTint * (1 - saturate( waterline ));
		o.Albedo = color.rgb * lerp( 1, 0.2, edge * mask ) * lerp( 1, tint, fill );
		o.Albedo *= 1 + BrightenEmptyArea * (mask - fill);
		o.Metalness = color.a;
		return float3( mask, fill, packed.b );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		MaterialLayers( i, o );
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		float3 layers = MaterialLayers( i, o );
		o = lighting.ApplyDecals( o );
		SurfaceLight lit = lighting.LightMaterial( o );
		float eta = lerp( GlassRefraction, LiquidRefraction, layers.y );
		float3 probeNormal = RefractionProbeNormal( i.View, o.Normal, eta );
		float3 environment = lighting.Environment( probeNormal, saturate( layers.z * RefractRoughnessMultiplier ) );
		float transmission = layers.x * lerp( CubeRefractTransparency, CubeRefractLiquidTransparency, layers.y );
		float grazing = 1 - saturate( dot( i.View, o.Normal ) );
		float3 tint = lerp( o.Albedo * lerp( 1.25, 0.75, grazing ), 1, saturate( transmission - 1 ) );
		float3 refracted = environment * tint * CubeRefractBrightness;
		lit.DiffuseColor = lerp( lit.DiffuseColor, refracted, saturate( transmission ) );
		o.Emission += refracted * saturate( transmission );
		float3 color = lit.Color( o );
		if ( lighting.FogEnabled() ) color = lighting.VolumetricFog( lighting.Fog( color ) );
		return float4( color, 1 );
	}
}
