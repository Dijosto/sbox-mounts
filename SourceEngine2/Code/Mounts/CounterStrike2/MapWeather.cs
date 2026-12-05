using Sandbox;
using System.Linq;

namespace CounterStrike2;

internal sealed class MapWeather : Component
{
	Vector2 wetness;

	public static bool Create( GameObject go, MapLoader.ObjectEntry data )
	{
		var weather = go.Components.Create<MapWeather>( false );
		weather.wetness = new( data.GetValue( "envwetnesscoverage", 1f ), data.GetValue( "envwetnessdryingamount", 0f ) );
		weather.Enabled = true;
		return true;
	}

	protected override void OnEnabled() => Apply( this );

	protected override void OnDisabled() => Apply( Scene.GetAllComponents<MapWeather>().FirstOrDefault( x => x != this && x.Active ) );

	void Apply( MapWeather weather ) => Scene.RenderAttributes.Set( "CS2MapWetness", weather?.wetness ?? new Vector2( 1, 0 ) );
}
