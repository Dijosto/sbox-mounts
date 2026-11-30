namespace RealVirtuality;

/// <summary>
/// A child resource of a rigged model: its skeleton, or one RTM bound to that skeleton as a clip.
/// </summary>
internal sealed class MotionLoader( CharacterMoves.Motion motion = null ) : ResourceLoader<RvGameMount>
{
	protected override object Load()
	{
		var rig = ((ModelLoader)Parent).GetMotionRig();
		if ( rig is null || motion is null )
			return rig?.Skeleton;

		return rig.Build( Path, new RvMotion( Host.Read( motion.Path ) ), motion.Speed );
	}
}
