namespace Diesel;

partial class PaydayCharacter
{
	// Existing mounted characters can survive a code hotload that introduces new
	// animation plans. Native clips and graphs are then built lazily for that rig.
	internal void ConfigureAnimations( BundleDatabase db, IReadOnlyDictionary<string, NpcAnimationPlan> plans )
	{
		foreach ( var (name, plan) in plans )
			if ( !Clips.ContainsKey( name ) )
				Clips[name] = new AnimationFile( db.Find( "animation", plan.Source )
					?? throw new InvalidDataException( $"Missing NPC animation: {plan.Source}" ) );
		AnimationPlans = plans;
	}
}
