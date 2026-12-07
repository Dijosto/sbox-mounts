using Sandbox;
using SourceEngine2;
using System.Linq;

namespace CounterStrike2;

[Hide]
public sealed class MapSpawnOutputs : Component
{
	MapLoader.EntityOutput[] outputs;

	internal static bool Create( GameObject go, MapLoader.ObjectEntry data )
	{
		var outputs = data.GetOutputs( "OnMapSpawn" ).ToArray();
		if ( outputs.Length == 0 ) return false;
		go.AddComponent<MapSpawnOutputs>().outputs = outputs;
		return true;
	}

	protected override void OnStart() => MapOutputs.Fire( this, outputs );
}
