float g_flAirfieldLamp < Default( 0 ); >;
float g_flNightWindowGlow < Default( 0 ); >;
float g_flRvNightFactor < Attribute( "RvNightFactor" ); Default( 0 ); >;

float RvLampEmissionScale()
{
	if ( g_flAirfieldLamp == 0 ) return 1;
	float twilight = g_DirectionalLightEnabled ? smoothstep( 0, 0.104528, g_DirectionalLightDirection.z ) : 1.0;
	return max( g_flRvNightFactor, twilight );
}

float3 RvNightWindowGlow( float3 buildingOriginWs, float3 worldPos )
{
	if ( g_flNightWindowGlow <= 0.5 || g_flRvNightFactor <= 0.01 )
		return 0;

	float3 key = float3( floor( buildingOriginWs.xy / 64.0 ), floor( worldPos.z / 140.0 ) );
	float h = frac( sin( dot( key, float3( 12.9898, 78.233, 37.719 ) ) ) * 43758.5453 );
	if ( h > 0.42 )
		return 0;

	float warmth = frac( h * 17.3 );
	float3 tint = lerp( float3( 1.0, 0.68, 0.30 ), float3( 1.0, 0.84, 0.54 ), warmth );
	return tint * (0.85 * g_flRvNightFactor);
}
