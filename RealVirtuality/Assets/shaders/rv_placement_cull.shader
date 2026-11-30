HEADER
{
	Description = "Cull placements and group visible instances by mesh LOD";
}
MODES
{
	Default();
}
FEATURES
{
}
COMMON
{
	#include "system.fxc"
	#include "common.fxc"
	#include "transform_buffer.fxc"
}
CS
{
	StructuredBuffer<TransformBufferData_t> Placements < Attribute( "RvPlacements" ); >;
	AppendStructuredBuffer<TransformBufferData_t> Visible0 < Attribute( "RvVisible0" ); >;
	AppendStructuredBuffer<TransformBufferData_t> Visible1 < Attribute( "RvVisible1" ); >;
	AppendStructuredBuffer<TransformBufferData_t> Visible2 < Attribute( "RvVisible2" ); >;
	AppendStructuredBuffer<TransformBufferData_t> Visible3 < Attribute( "RvVisible3" ); >;
	AppendStructuredBuffer<TransformBufferData_t> Visible4 < Attribute( "RvVisible4" ); >;
	AppendStructuredBuffer<TransformBufferData_t> Visible5 < Attribute( "RvVisible5" ); >;
	AppendStructuredBuffer<TransformBufferData_t> Visible6 < Attribute( "RvVisible6" ); >;
	AppendStructuredBuffer<TransformBufferData_t> Visible7 < Attribute( "RvVisible7" ); >;
	int PlacementCount < Attribute( "RvPlacementCount" ); >;
	float WindMargin < Attribute( "RvWindMargin" ); >;
	float DistantShadow < Attribute( "RvDistantShadow" ); >;
	float3 Center < Attribute( "RvPlacementCenter" ); >;
	float3 Extent < Attribute( "RvPlacementExtent" ); >;
	float4 Eye < Attribute( "RvLodEye" ); >;
	float4 RangeEye < Attribute( "RvRangeEye" ); >;
	float4 Switches0 < Attribute( "RvSwitches0" ); >;
	float4 Switches1 < Attribute( "RvSwitches1" ); >;
	int LevelCount < Attribute( "RvLevelCount" ); >;
	float FadeStart < Attribute( "RvFadeStart" ); >;
	float4 LeftPlane < Attribute( "RvLeftPlane" ); >;
	float4 RightPlane < Attribute( "RvRightPlane" ); >;
	float4 BottomPlane < Attribute( "RvBottomPlane" ); >;
	float4 TopPlane < Attribute( "RvTopPlane" ); >;
	float4 NearPlane < Attribute( "RvNearPlane" ); >;
	float4 FarPlane < Attribute( "RvFarPlane" ); >;

	bool Outside( float4 plane, float3 center, float3 extent )
	{
		return dot( plane.xyz, center ) + plane.w + dot( abs( plane.xyz ), extent ) <= 0;
	}

	float SwitchDistance( int i ) { return i < 4 ? Switches0[i] : Switches1[i - 4]; }
	void Emit( int level, TransformBufferData_t placement )
	{
		switch ( level )
		{
			case 0: Visible0.Append( placement ); break;
			case 1: Visible1.Append( placement ); break;
			case 2: Visible2.Append( placement ); break;
			case 3: Visible3.Append( placement ); break;
			case 4: Visible4.Append( placement ); break;
			case 5: Visible5.Append( placement ); break;
			case 6: Visible6.Append( placement ); break;
			case 7: Visible7.Append( placement ); break;
		}
	}

	[numthreads( 64, 1, 1 )]
	void MainCs( uint3 id : SV_DispatchThreadID )
	{
		if ( id.x >= (uint)PlacementCount ) return;
		TransformBufferData_t placement = Placements[id.x];
		float3 origin = mul( placement.transform, float4( 0, 0, 0, 1 ) );
		float3 center = mul( placement.transform, float4( Center, 1 ) );
		float3 extent = mul( abs( (float3x3)placement.transform ), Extent );
		// Vegetation fades at its planting origin. A large prop can still reach into view.
		float3 delta = FadeStart < 1 ? origin - RangeEye.xyz : max( abs( center - RangeEye.xyz ) - extent, 0 );
		if ( RangeEye.w < 0 ) delta.z = 0;
		if ( dot( delta, delta ) >= RangeEye.w * RangeEye.w ) return;

		float scale = max( length( mul( placement.transform, float4( 0, 0, 1, 0 ) ) ), 0.0001 );
		extent += WindMargin * scale;
		if ( Outside( LeftPlane, center, extent ) || Outside( RightPlane, center, extent )
			|| Outside( TopPlane, center, extent ) || Outside( BottomPlane, center, extent )
			|| Outside( NearPlane, center, extent ) || Outside( FarPlane, center, extent ) ) return;
		int level = LevelCount - 1;
		if ( DistantShadow >= 0 && distance( origin.xy, RangeEye.xy ) >= DistantShadow )
		{
			Emit( level, placement );
			return;
		}
		float metric = (Eye.w < 0 ? -Eye.w : distance( origin, Eye.xyz ) * Eye.w) / scale;
		while ( level > 0 && (FadeStart < 1 ? metric < SwitchDistance( level ) : metric <= SwitchDistance( level )) )
			level--;
		Emit( level, placement );
		if ( FadeStart < 1 && level + 1 < LevelCount && metric > SwitchDistance( level + 1 ) * FadeStart )
			Emit( level + 1, placement );
	}
}
