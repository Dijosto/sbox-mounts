namespace Cyberpunk2077;

/// <summary>
/// Rolls the forearms' wrist joints with the hands, which the game's deformation rig does at runtime and the clips
/// don't: each l/r_Wrist_n_JNT takes the share of its hand's roll about the forearm that matches how far down the
/// forearm it sits. Left at rest, the whole roll lands at the wrist and pinches it thin.
/// </summary>
/// <remarks>
/// The wrist joints hang from the forearm, beside the hand, on the line from the elbow to the hand. Poses are local to
/// each bone's parent, in game space.
/// </remarks>
internal sealed class ForearmTwist
{
	readonly record struct Joint( int Bone, int Hand, Vector3 Axis, float Share, Rotation HandRest );

	static readonly (string Prefix, string Hand)[] Sides = [("l_Wrist_", "LeftHand"), ("r_Wrist_", "RightHand")];

	readonly Joint[] _joints;

	public ForearmTwist( AnimRig rig )
	{
		var joints = new List<Joint>();
		foreach ( var (prefix, handName) in Sides )
		{
			var hand = rig.IndexOf( handName );
			if ( hand < 0 ) continue;

			var reach = rig.Reference[hand].Position;
			if ( reach.LengthSquared <= 0 ) continue;

			for ( var bone = 0; bone < rig.Count; bone++ )
			{
				if ( rig.Parents[bone] != rig.Parents[hand] || !rig.BoneNames[bone].StartsWith( prefix, StringComparison.Ordinal ) ) continue;

				var share = Math.Clamp( Vector3.Dot( rig.Reference[bone].Position, reach ) / reach.LengthSquared, 0, 1 );
				joints.Add( new Joint( bone, hand, reach.Normal, share, rig.Reference[hand].Rotation ) );
			}
		}

		_joints = [.. joints];
	}

	public void Apply( Transform[] pose )
	{
		foreach ( var joint in _joints )
		{
			// The hand's turn from rest, in the forearm's space, split into a swing and a roll about the forearm
			var turn = pose[joint.Hand].Rotation * joint.HandRest.Inverse;
			var along = Vector3.Dot( new Vector3( turn.x, turn.y, turn.z ), joint.Axis );
			var roll = 2 * MathF.Atan2( along, turn.w );
			if ( roll > MathF.PI ) roll -= 2 * MathF.PI;
			else if ( roll < -MathF.PI ) roll += 2 * MathF.PI;

			var share = Rotation.FromAxis( joint.Axis, (roll * joint.Share).RadianToDegree() );
			pose[joint.Bone] = pose[joint.Bone].WithRotation( share * pose[joint.Bone].Rotation );
		}
	}
}
