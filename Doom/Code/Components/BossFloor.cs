namespace Doom;

public sealed class BossFloor : Component
{
	internal const int LowerTag = 666;
	internal const int RaiseTag = 667;
	[Property] public SectorAction LowerTagAction { get; set; } = SectorAction.FloorLowerToLowest;
	[Property] public string DestinationMap { get; set; }
	[Property] public string EndPicture { get; set; }
	[Property] public bool ScrollEnding { get; set; }
	[Property] public SoundEvent TitleSound { get; set; }
	private readonly HashSet<int> activated = [];

	internal async void BossDied( int deathTics, int tag )
	{
		if ( !Networking.IsHost || activated.Contains( tag ) ) return;
		await Task.DelaySeconds( deathTics / 35f );
		if ( !IsValid || activated.Contains( tag ) ) return;
		if ( GetComponentsInChildren<FloorBoss>().Any( b => b.BossFloor == this && b.FloorTag == tag && b.Health > 0 ) ) return;
		if ( !Scene.GetAllComponents<PlayerController>().Any( p => p.GetComponents<IDamageable>().Any( h => h.Health > 0 ) ) ) return;

		activated.Add( tag );
		if ( DestinationMap is not null || EndPicture is not null )
		{
			EpisodeEnding.Exit( this, DestinationMap, EndPicture, ScrollEnding, TitleSound );
			return;
		}
		foreach ( var sector in GetComponentsInChildren<MovableSector>() )
			if ( sector.Tag == tag ) sector.Start( tag == RaiseTag ? SectorAction.FloorRaiseToTexture : LowerTagAction );
	}
}
