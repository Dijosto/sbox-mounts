using Sandbox.Animation;

namespace CounterStrike2;

public sealed partial class CounterStrikeMount
{
	protected override GraphBuilder.Node BuildAnimationNode( AnimationNode node ) => node.ClassName switch
	{
		"CNmSnapWeaponNode::CDefinition" => SnapWeapon( node ),
		"CNmAimCSNode::CDefinition" => Aim( node ),
		_ => base.BuildAnimationNode( node )
	};

	static GraphBuilder.Node Aim( AnimationNode node )
	{
		var graph = node.Builder;
		var pitch = node.Input( "m_nVerticalAngleNodeIdx" );
		var yaw = node.Input( "m_nHorizontalAngleNodeIdx" );
		var action = node.Input( "m_nWeaponActionNodeIdx" );
		var category = node.Input( "m_nWeaponCategoryNodeIdx" );
		var type = node.Input( "m_nWeaponTypeNodeIdx" );
		var drop = node.Input( "m_nWeaponDropNodeIdx" );

		var handsBusy = graph.IdCompare( action, ["action_reload", "action_deploy"] );
		var manipulating = graph.Ease( graph.Switch( handsBusy, 0f, 1f ), new() { Time = node.GetFloat( "m_flActionBlendTimeSeconds" ) } );
		var objectives = graph.Or( node.Input( "m_nIsDefusingNodeIdx" ), graph.And( graph.IdCompare( type, "weapon_c4" ), graph.IdCompare( action, "action_plant" ) ) );
		var aiming = graph.Ease( graph.Switch( objectives, 0f, 1f ), new() { Time = node.GetFloat( "m_flPlantingBlendTimeSeconds" ) } );
		var grip = graph.Multiply( aiming, graph.Remap( graph.Clamp( drop, 0, 1 ), new( 0, 1 ), new( 1, 0 ) ) );

		var pose = node.Input( "m_nChildNodeIdx" );
		var torso = graph.LookAt( pose, pitch, yaw, new()
		{
			ReferenceBone = "root_motion",
			Bones = [new( "spine_3", 1 ), new( "spine_2", 0.7f ), new( "spine_1", 0.4f )],
			Weight = aiming
		} );
		var aimedWeapon = graph.LookAt( torso, pitch, yaw, new()
		{
			ReferenceBone = "root_motion", Bones = [new( "wpnPivot", 1 )], Weight = grip
		} );

		var twoHanded = graph.IdCompare( category, ["weapon_category_rifle", "weapon_category_shotgun", "weapon_category_smg", "weapon_category_sniper", "weapon_category_machinegun"] );
		var support = graph.Ease( graph.Switch( twoHanded, 1f, 0f ), new() { Time = node.GetFloat( "m_flTransitionBlendTimeSeconds" ) } );
		var handWeight = graph.Multiply( grip, manipulating );
		var blendTime = node.GetFloat( "m_flHandIKBlendInTimeSeconds" );
		var right = graph.TwoBoneIK( aimedWeapon, "hand_R", graph.BoneTarget( "wpnHand_R" ), new() { Weight = handWeight, BlendTime = blendTime, WorldSpace = false } );
		return graph.TwoBoneIK( right, "hand_L", graph.BoneTarget( "wpnHand_L" ), new() { Weight = graph.Multiply( handWeight, support ), BlendTime = blendTime, WorldSpace = false } );
	}
	static GraphBuilder.Node SnapWeapon( AnimationNode node )
	{
		var graph = node.Builder;
		var pose = node.Input( "m_nChildNodeIdx" );
		var flash = node.Input( "m_nFlashedAmountNodeIdx" );
		var weight = flash is null ? null : graph.Remap( graph.Clamp( flash, 0, 1 ), new( 0, 1 ), new( 1, 0 ) );
		return graph.AlignBone( pose, "wpn", "wpnHand_R", "attachHand_R", weight );
	}
}
